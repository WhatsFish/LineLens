using System.Diagnostics;
using System.Globalization;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace LineLens;

// Only an HTTP 429 before any output can produce this retryable exception.
internal sealed class ModelLimit(string reason, double? retryAfter) : StudyException(reason + "，请稍后重试。")
{
    public double? RetryAfter { get; } = retryAfter;
    public string Reason { get; } = reason;

    public static async Task<StudyException> ReadAsync(HttpResponseMessage response, CancellationToken token)
    {
        var buffer = new byte[8192];
        using var stream = await response.Content.ReadAsStreamAsync(token);
        int count = await stream.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, cancellationToken: token);
        // Read provider hints for classification only. Never surface the raw body.
        var detail = Encoding.UTF8.GetString(buffer, 0, count);
        try
        {
            using var json = JsonDocument.Parse(detail);
            var root = json.RootElement;
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("error", out var error)) root = error;
            if (root.ValueKind == JsonValueKind.Object)
                detail = string.Join(' ', new[] { "type", "code", "message" }.Select(field =>
                    root.TryGetProperty(field, out var value) ? value.ToString() : ""));
        }
        catch (JsonException) { /* Some gateways return plain text or an empty 429. */ }
        bool Mentions(params string[] terms) => terms.Any(term => detail.Contains(term, StringComparison.OrdinalIgnoreCase));
        if (Mentions("insufficient_quota", "exceeded_current_quota", "insufficient balance", "insufficient_balance",
            "exceeded your current quota", "余额不足", "额度不足", "billing_hard_limit"))
            return new StudyException("服务商提示额度不足，请检查余额和用量上限。");
        if (Mentions("tpd", "rpd", "per day", "每日上限"))
            return new StudyException("模型当日用量已达上限，请检查服务商用量限制。");
        string reason = Mentions("concurrent", "concurrency", "并发") ? "模型并发请求已达上限"
            : Mentions("tpm", "tokens per minute", "tokens/min") ? "模型每分钟 Token 用量已达上限"
            : Mentions("rpm", "requests per minute", "requests/min") ? "模型每分钟请求已达上限"
            : "模型服务暂时限制请求（429）";
        var header = response.Headers.RetryAfter;
        double? seconds = header?.Delta?.TotalSeconds ?? (header?.Date - DateTimeOffset.UtcNow)?.TotalSeconds;
        if (seconds == null && response.Headers.TryGetValues("Retry-After", out var values) &&
            double.TryParse(values.FirstOrDefault(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double value)
            && double.IsFinite(value)) seconds = value;
        return new ModelLimit(reason, seconds);
    }
}

internal sealed class KimiWindow
{
    private readonly List<long> starts = [];
    private long limitedUntil;

    public void Throttle(long now) => limitedUntil = now + 300_000;

    public long NextStart(long now, bool background)
    {
        starts.RemoveAll(start => start + 60_000 <= now);
        int budget = background ? 2 : 3;
        if (now < limitedUntil && starts.Count >= budget)
            return Math.Min(limitedUntil, starts[^budget] + 60_000);
        return now;
    }

    public void RecordStart(long now)
    {
        starts.Add(now);
        if (starts.Count > 3) starts.RemoveAt(0);
    }
}

internal static class StudyScheduler
{
    // Use one high-resolution monotonic clock for deadlines and rolling windows.
    private static readonly Stopwatch Clock = Stopwatch.StartNew();

    private sealed class Account
    {
        public int Users, Foreground;
        public bool Sending;
        public double ResumeAt;
        public long KeepUntil;
        public KimiWindow Window { get; } = new();
        public TaskCompletionSource Changed { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Wake()
        {
            Changed.SetResult();
            Changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }

    private static readonly Dictionary<(string Service, string Address, string Credential), Account> Accounts = [];

    public static async Task<T> RunAsync<T>(ModelSettings settings, bool background, CancellationToken token,
        Action<ModelProgress>? progress, Func<Action, Task<T>> send, bool allowRetry = true)
    {
        // Share limits across models, not credentials. Keep no API key in the scheduler.
        var key = (ModelPreset.Resolve(settings.Provider, settings.PresetId)?.Id ?? settings.Provider.ToString(),
            settings.Address.TrimEnd('/'), Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(settings.Key))));
        Account account;
        lock (Accounts)
        {
            long now = Clock.ElapsedMilliseconds;
            foreach (var (id, state) in Accounts)
                if (state.Users == 0 && state.KeepUntil <= now && state.ResumeAt <= now) Accounts.Remove(id);
            if (!Accounts.TryGetValue(key, out account!)) Accounts.Add(key, account = new());
            account.Users++;
            if (!background) account.Foreground++;
        }
        // Admission holds the Kimi lane, but only an actual POST consumes its rolling budget.
        void StartRequest()
        {
            token.ThrowIfCancellationRequested();
            if (!settings.IsKimi) return;
            lock (Accounts)
            {
                long now = Clock.ElapsedMilliseconds;
                account.Window.RecordStart(now);
                account.KeepUntil = Math.Max(account.KeepUntil, now + 60_000);
            }
        }
        try
        {
            int[] backoff = background ? [3, 9, 27] : [2];
            double retryAt = 0;
            int retries = 0;
            while (true)
            {
                token.ThrowIfCancellationRequested();
                Task? queued = null;
                long wait;
                lock (Accounts)
                {
                    double now = Clock.Elapsed.TotalMilliseconds;
                    double deadline = Math.Max(account.ResumeAt, retryAt);
                    if (background && account.Foreground > 0 || settings.IsKimi && account.Sending)
                        queued = account.Changed.Task;
                    else if (deadline <= now && settings.IsKimi)
                    {
                        deadline = account.Window.NextStart((long)now, background);
                        if (deadline <= now) account.Sending = true;
                    }
                    wait = (long)Math.Ceiling(deadline - now);
                }
                if (queued != null)
                {
                    progress?.Invoke(new(ModelStage.Waiting, background ? "等待精读完成…" : "等待模型空闲…"));
                    await queued.WaitAsync(token);
                    continue;
                }
                if (wait > 0)
                {
                    long seconds = (wait + 999) / 1000;
                    if (wait > 65_000) throw new StudyException($"模型限流，请在约 {seconds} 秒后重试。");
                    progress?.Invoke(new(ModelStage.Waiting, $"模型限流，{seconds} 秒后自动继续"));
                    await Task.Delay((int)Math.Min(1000, wait), token);
                    continue;
                }
                try
                {
                    token.ThrowIfCancellationRequested();
                    return await send(StartRequest);
                }
                catch (ModelLimit limit)
                {
                    double seconds = Math.Max(1, limit.RetryAfter ?? (retries < backoff.Length ? backoff[retries] : 2));
                    if (seconds > 86400) throw;
                    lock (Accounts)
                    {
                        long now = Clock.ElapsedMilliseconds;
                        if (settings.IsKimi)
                        {
                            account.Window.Throttle(now);
                            account.KeepUntil = now + 300_000;
                        }
                        retryAt = Clock.Elapsed.TotalMilliseconds + seconds * 1000;
                        // A background fallback must not impose its full backoff on a manual lookup.
                        double shared = limit.RetryAfter == null ? Math.Min(retryAt, now + 2000) : retryAt;
                        account.ResumeAt = Math.Max(account.ResumeAt, shared);
                    }
                    if (!allowRetry || retries++ >= backoff.Length) throw;
                    progress?.Invoke(new(ModelStage.Waiting, limit.Reason));
                }
                finally
                {
                    if (settings.IsKimi)
                        lock (Accounts) { account.Sending = false; account.Wake(); }
                }
            }
        }
        finally
        {
            lock (Accounts)
            {
                account.Users--;
                if (!background) account.Foreground--;
                account.Wake();
            }
        }
    }
}
