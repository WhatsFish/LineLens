using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LineLens;

internal static class MaiMemoSpelling
{
    public static string[] Candidates(string term)
    {
        var text = string.Join(' ', term.Replace('’', '\'').Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .Trim("!?！？，,;:…“”\"".ToCharArray());
        if (!text.Any(char.IsLetter)) return [];
        // Only equivalent dictionary forms; dropping arbitrary words changes idioms.
        string[] forms = text switch
        {
            "the proverbial" => ["proverbial"],
            "be a cakewalk" => ["a cakewalk", "cakewalk"],
            "cast aspersions" => ["cast aspersions on"],
            "clock's ticking" => ["the clock is ticking", "the clock's ticking"],
            "creature of habit" => ["a creature of habit"],
            "flight of fancy" => ["a flight of fancy"],
            "word to the wise" => ["a word to the wise"],
            "rightsizing" => ["right-sizing"],
            "right-sizing" => ["rightsizing"],
            "start off with" => ["start with"],
            "pull another rabbit out of the hat" => ["pull a rabbit out of the hat", "pull a rabbit out of a hat"],
            "practicing attorneys" => ["practicing attorney"],
            "practising attorneys" => ["practising attorney"],
            _ when Regex.IsMatch(text, @"^[a-z]{3,}\.$") => [text[..^1]],
            _ when Regex.IsMatch(text, @"^(defer to|rely on|depend on|listen to|look up to|count on|put up with) (me|you|him|her|us|them|someone|somebody)$")
                => [text[..text.LastIndexOf(' ')]],
            _ when Regex.IsMatch(text, "^to (my|your|his|her|its|our|their) detriment$") => ["to one's detriment"],
            _ when Regex.IsMatch(text, "^out of (my|your|his|her|our|their) own pocket$") => ["out of one's own pocket"],
            _ when Regex.IsMatch(text, "^rub (my|your|his|her|our|their) noses? in it$") =>
                ["rub someone's nose in it", "rub sb.'s nose in it"],
            _ => []
        };
        return text == term ? forms : [text, .. forms];
    }
}

internal sealed class MaiMemoExpired() : StudyException("墨墨授权已失效，请用新的个人令牌重新连接。");
internal sealed class MaiMemoTransient(string message) : StudyException(message);

internal sealed class MaiMemoApi(HttpClient client, string token)
{
    internal sealed record Word(string Id, string Spelling);

    private async Task<JsonElement> Post(string path, object body, string step, CancellationToken ct)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, "https://open.maimemo.com/open/api/v1/memo/" + path)
        {
            Content = JsonContent.Create(body)
        };
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        message.Headers.Accept.Add(new("application/json"));
        using var response = await client.SendAsync(message, ct);
        ct.ThrowIfCancellationRequested();
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) throw new MaiMemoExpired();
        if (response.StatusCode == HttpStatusCode.TooManyRequests || (int)response.StatusCode >= 500)
            throw new MaiMemoTransient($"{step}失败（HTTP {(int)response.StatusCode}），请稍后再试。");
        if (response.StatusCode != HttpStatusCode.OK)
            throw new StudyException($"{step}失败（HTTP {(int)response.StatusCode}），请检查墨墨接口权限和学习计划。");
        var root = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        if (root.ValueKind != JsonValueKind.Object) throw new JsonException();
        if (root.TryGetProperty("success", out var success) && success.ValueKind != JsonValueKind.True)
            throw new StudyException($"{step}失败，请检查墨墨接口权限和学习计划。");
        return root.TryGetProperty("data", out var data) ? data : root;
    }

    private static JsonElement Field(JsonElement root, string key, JsonValueKind type) =>
        root.ValueKind == JsonValueKind.Object && root.TryGetProperty(key, out var value) && value.ValueKind == type
            ? value : throw new JsonException();

    public async Task Verify(CancellationToken ct)
    {
        var result = await Post("study/query_study_records", new { as_count = true }, "验证令牌", ct);
        if (!Field(result, "count", JsonValueKind.Number).TryGetInt32(out int count) || count < 0) throw new JsonException();
    }

    public async Task<Dictionary<string, Word>> Match(string[] terms, CancellationToken ct)
    {
        var words = new Dictionary<string, Word>();
        async Task Lookup(IEnumerable<string> keys)
        {
            foreach (var spellings in keys.Chunk(500))
            {
                var result = await Post("vocabulary/query", new { spellings }, "匹配词库", ct);
                foreach (var row in Field(result, "voc", JsonValueKind.Array).EnumerateArray())
                {
                    var id = Field(row, "id", JsonValueKind.String).GetString()!;
                    var spelling = Field(row, "spelling", JsonValueKind.String).GetString()!;
                    var key = spelling.ToLowerInvariant();
                    if (id.Length > 0 && spellings.Contains(key)) words.TryAdd(key, new(id, spelling));
                }
            }
        }
        await Lookup(terms);
        var alternatives = terms.Except(words.Keys).ToDictionary(t => t, MaiMemoSpelling.Candidates);
        await Lookup(alternatives.Values.SelectMany(a => a).Except(terms));
        var matches = words.Where(p => terms.Contains(p.Key)).ToDictionary();
        foreach (var (term, forms) in alternatives)
            if (forms.FirstOrDefault(words.ContainsKey) is string key) matches.Add(term, words[key]);
        return matches;
    }

    public async Task<string[]> Recorded(Word[] words, CancellationToken ct)
    {
        if (words.Length == 0) return [];
        var result = await Post("study/query_study_records", new { voc_ids = words.Select(w => w.Id), limit = 1000 }, "查询学习记录", ct);
        var ids = Field(result, "records", JsonValueKind.Array).EnumerateArray()
            .Select(row => Field(row, "voc_id", JsonValueKind.String).GetString()).ToHashSet();
        return words.Where(w => ids.Contains(w.Id)).Select(w => w.Id).ToArray();
    }

    public async Task<string[]> Add(Word[] words, CancellationToken ct)
    {
        if (words.Length == 0) return [];
        var result = await Post("study/add_words", new { words = words.Select(w => new { id = w.Id }), advance = false }, "添加单词", ct);
        if (!Field(result, "added_count", JsonValueKind.Number).TryGetInt32(out int count) || count < 0 || count > words.Length)
            throw new JsonException();
        // Even a successful count does not identify which terms made it into the plan.
        return await Recorded(words, ct);
    }
}

internal sealed class MaiMemoSync : IDisposable
{
    private sealed record Credential(string Token, bool Automatic, bool Expired = false);
    internal const string PausedMessage = "Windows 无法读取墨墨凭据，同步已暂停。";
    private readonly Notebook book;
    private readonly HttpClient client;
    private readonly string? file;
    private Credential? credential;
    private bool? preference;
    private CancellationTokenSource? accessRetry;
    private bool recoveryStarted;
    private CancellationTokenSource? active;
    private readonly HashSet<string> unmatched = [];
    private HashSet<string> known = [];
    private bool rerun;
    private bool partial;
    private bool reportedCounts;
    private int backoff = 60;
    private DateTimeOffset nextBatch;
    public bool ReadFailed { get; private set; }
    public bool Expired => credential?.Expired == true;
    public bool Connected => credential is { Expired: false };
    public bool Automatic => Connected && PreferAutomatic;
    public bool PreferAutomatic => preference == true;
    public bool PreferenceKnown => preference.HasValue;
    public int PendingCount => book.Terms.Except(book.Imported).Except(unmatched).Count();
    public bool Verifying { get; private set; }
    public bool Busy { get; private set; }
    public string Message { get; private set; } = "";
    public event Action? Changed;
    internal Task Completion { get; private set; } = Task.CompletedTask;

    public MaiMemoSync(Notebook book, string? folder, HttpMessageHandler? handler = null)
    {
        this.book = book;
        file = folder == null ? null : Path.Combine(folder, "maimemo.dat");
        client = new HttpClient(handler ?? new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
            { Timeout = TimeSpan.FromSeconds(18), MaxResponseContentBufferSize = 2 * 1024 * 1024 };
        ReadCredential();
        book.Changed += OnNotebookChanged;
        OnNotebookChanged();
    }

    private void ReadCredential()
    {
        ReadFailed = false;
        Message = "";
        if (file == null) return;
        try
        {
            if (preference == null)
            {
                try
                {
                    preference = JsonSerializer.Deserialize<bool>(ProtectedData.Unprotect(
                        File.ReadAllBytes(file + ".auto"), null, DataProtectionScope.CurrentUser));
                }
                catch (FileNotFoundException) { /* 0.9.0 stored both values in the credential. */ }
            }
            var data = ProtectedData.Unprotect(File.ReadAllBytes(file), null, DataProtectionScope.CurrentUser);
            try
            {
                credential = JsonSerializer.Deserialize<Credential>(data) ?? throw new JsonException();
                if (Expired) Message = new MaiMemoExpired().Message;
                else if (string.IsNullOrWhiteSpace(credential.Token)) throw new JsonException();
                if (preference == null) SavePreference(credential.Automatic);
            }
            finally { CryptographicOperations.ZeroMemory(data); }
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            credential = null;
            preference = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or JsonException)
        {
            credential = null;
            ReadFailed = true;
            Message = PausedMessage;
        }
    }

    public void StartRecovery()
    {
        if (recoveryStarted) return;
        recoveryStarted = true;
        if (ReadFailed && preference != false) Completion = RetryOnceAsync();
    }

    private async Task RetryOnceAsync()
    {
        using var retry = new CancellationTokenSource();
        accessRetry = retry;
        try { await Task.Delay(TimeSpan.FromSeconds(3), retry.Token); }
        catch (OperationCanceledException) when (retry.IsCancellationRequested) { return; }
        finally { if (accessRetry == retry) accessRetry = null; }
        await CheckAccessAsync();
    }

    public Task CheckAccessAsync(bool interactive = false)
    {
        if (!ReadFailed || Busy) return Task.CompletedTask;
        if (interactive) accessRetry?.Cancel();
        ReadCredential();
        if (!ReadFailed) accessRetry?.Cancel();
        Changed?.Invoke();
        return Automatic && PendingCount > 0 ? SyncAsync(false) : Task.CompletedTask;
    }

    public Task OnActivatedAsync() => preference == false ? Task.CompletedTask : CheckAccessAsync();

    private static void WriteProtected(string path, byte[] bytes)
    {
        string temp = path + "." + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllBytes(temp, ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser));
            File.Move(temp, path, true);
        }
        finally { CryptographicOperations.ZeroMemory(bytes); File.Delete(temp); }
    }

    private void SavePreference(bool value)
    {
        if (file != null) WriteProtected(file + ".auto", JsonSerializer.SerializeToUtf8Bytes(value));
        preference = value;
    }

    private void Store(Credential value)
    {
        if (file != null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            // The separate preference is authoritative. A missing copy must not opt a new token in.
            if (preference != value.Automatic) SavePreference(value.Automatic);
            WriteProtected(file, JsonSerializer.SerializeToUtf8Bytes(value with { Automatic = false }));
        }
        preference = value.Automatic;
        credential = value;
        ReadFailed = false;
    }

    public string Status(NotebookEntry item) => !(Connected || ReadFailed || Expired) || !item.Eligible ? "" :
        book.MatchedSpellings.TryGetValue(item.Term, out var spelling) ? "墨墨已收录 · " + spelling :
        book.Imported.Contains(item.Term) ? "已在墨墨学习计划" :
        unmatched.Contains(item.Term) ? "仅本地 · 墨墨词库未匹配" : "已收藏 · 墨墨待确认";

    private void OnNotebookChanged()
    {
        var terms = book.Terms.ToHashSet();
        if (reportedCounts && !known.SetEquals(terms)) Message = Summary();
        Changed?.Invoke();
        if (known.SetEquals(terms)) return;
        known = terms;
        if (!Automatic || !known.Except(book.Imported).Except(unmatched).Any()) return;
        if (Busy) rerun = true;
        else Schedule(2);
    }

    private void Schedule(int seconds)
    {
        active?.Cancel();
        Completion = RunAsync(async ct =>
        {
            await Task.Delay(TimeSpan.FromSeconds(seconds), ct);
            if (Automatic) await Sync(false, ct);
        }, delayed: true);
    }

    public async Task<bool> ConnectAsync(string raw, bool automatic)
    {
        bool saved = false;
        await RunAsync(async ct =>
        {
            await VerifyAndStoreAsync(raw, automatic, ct);
            saved = true;
        }, verifying: true);
        return saved;
    }

    private async Task VerifyAndStoreAsync(string raw, bool automatic, CancellationToken ct)
    {
        string token = raw.Trim();
        if (token.Length == 0 || token.Any(c => c is < '!' or > '~')) throw new StudyException("请粘贴有效的墨墨个人令牌。");
        try { await new MaiMemoApi(client, token).Verify(ct); }
        catch (MaiMemoExpired ex) { throw new StudyException(ex.Message); }
        ct.ThrowIfCancellationRequested();
        if (!Expired && !Connected && !ReadFailed) await book.ReconcileAsync(book.Imported, []);
        ct.ThrowIfCancellationRequested();
        Store(new(token, automatic));
        accessRetry?.Cancel();
        unmatched.Clear();
        Message = "已连接墨墨。";
        rerun = automatic;
    }

    public async Task SetAutomaticAsync(bool value)
    {
        if (Verifying) return;
        if (!value)
        {
            accessRetry?.Cancel();
            active?.Cancel();
        }
        await RunAsync(_ =>
        {
            if (credential != null || ReadFailed) SavePreference(value);
            rerun = Automatic && PendingCount > 0;
            if (Connected) Message = "";
            return Task.CompletedTask;
        });
        if (value && PreferAutomatic) await CheckAccessAsync();
    }

    public Task DisconnectAsync()
    {
        accessRetry?.Cancel();
        active?.Cancel();
        return RunAsync(async _ =>
        {
            if (file != null) File.Delete(file);
            credential = null;
            ReadFailed = false;
            preference = null;
            unmatched.Clear();
            nextBatch = default;
            backoff = 60;
            await book.ReconcileAsync(book.Imported, []);
            if (file != null) File.Delete(file + ".auto");
            Message = "已断开墨墨连接，本地收藏不变。";
        });
    }

    public Task SyncAsync(bool checkOnly) => RunAsync(async ct =>
    {
        if (ReadFailed || Expired) return;
        unmatched.Clear();
        await Sync(checkOnly, ct);
    }, checkOnly: checkOnly);

    private async Task Sync(bool checkOnly, CancellationToken ct)
    {
        if (credential == null || Expired) throw new StudyException("请先连接墨墨。");
        Busy = true;
        Changed?.Invoke();
        var api = new MaiMemoApi(client, credential.Token);
        var terms = book.Terms.Where(t => checkOnly || !book.Imported.Contains(t) && !unmatched.Contains(t)).ToArray();
        if (terms.Length == 0) { Message = ""; return; }
        int failed = 0;
        var attempted = new HashSet<string>();
        foreach (var batch in terms.Chunk(500))
        {
            var wait = nextBatch - DateTimeOffset.UtcNow;
            if (wait > TimeSpan.Zero) await Task.Delay(wait, ct);
            ct.ThrowIfCancellationRequested();
            nextBatch = DateTimeOffset.UtcNow.AddSeconds(7);
            var matches = await api.Match(batch, ct);
            var words = matches.Values.DistinctBy(w => w.Id).ToArray();
            var existing = await api.Recorded(words, ct);
            ct.ThrowIfCancellationRequested();
            unmatched.UnionWith(batch.Except(matches.Keys));
            Task Confirm(string[] checkedTerms, string[] ids) =>
                book.ReconcileAsync(checkedTerms, matches.Where(p => ids.Contains(p.Value.Id)).Select(p => p.Key),
                    matches.ToDictionary(p => p.Key, p => p.Value.Spelling));
            await Confirm(batch, existing);
            ct.ThrowIfCancellationRequested();
            if (checkOnly) continue;
            var pending = book.Terms.Except(book.Imported).ToHashSet();
            var missing = matches.Where(p => pending.Contains(p.Key) && attempted.Add(p.Value.Id)).Select(p => p.Value).ToArray();
            var added = await api.Add(missing, ct);
            ct.ThrowIfCancellationRequested();
            if (added.Length > 0) await Confirm([], added);
            failed += missing.Length - added.Length;
        }
        backoff = 60;
        partial = failed > 0;
        reportedCounts = true;
        Message = Summary();
    }

    private string Summary()
    {
        int total = book.Terms.Count();
        int unknown = book.Terms.Intersect(unmatched).Count();
        int failed = partial ? PendingCount : 0;
        return $"墨墨已确认 {book.Terms.Intersect(book.Imported).Count()}/{total}" +
            (unknown == 0 ? "" : $" · {unknown} 项未匹配") + (failed == 0 ? "" : $" · {failed} 项待确认，请检查学习上限");
    }

    private async Task RunAsync(Func<CancellationToken, Task> action, bool delayed = false, bool checkOnly = false, bool verifying = false)
    {
        if (Busy && active is { IsCancellationRequested: false }) return;
        active?.Cancel();
        using var owner = new CancellationTokenSource();
        active = owner;
        Busy = !delayed;
        Verifying = verifying;
        rerun = false;
        partial = false;
        reportedCounts = false;
        int retry = 0;
        Changed?.Invoke();
        try
        {
            await action(owner.Token);
            if (partial && !checkOnly && Automatic) retry = 1800;
        }
        catch (OperationCanceledException) when (owner.IsCancellationRequested) { }
        catch (MaiMemoExpired ex)
        {
            if (active != owner) return;
            credential = new("", PreferAutomatic, Expired: true);
            Message = ex.Message;
            try { Store(credential); }
            catch (Exception io) when (io is IOException or UnauthorizedAccessException or CryptographicException)
            { Message += " 未能保存失效状态，请检查本地权限。"; }
        }
        catch (Exception ex) when (ex is StudyException or HttpRequestException or OperationCanceledException or JsonException
            or IOException or UnauthorizedAccessException or CryptographicException)
        {
            if (active != owner) return;
            Message = ex switch
            {
                StudyException => ex.Message,
                JsonException => "墨墨返回的数据格式异常，请稍后重试。",
                HttpRequestException or OperationCanceledException => "墨墨连接中断，请稍后重试。",
                _ => "无法保存墨墨连接，请检查本地权限。"
            };
            if (!verifying && !checkOnly && Automatic && ex is MaiMemoTransient or HttpRequestException or OperationCanceledException)
            {
                retry = backoff;
                backoff = Math.Min(1800, backoff * 2);
            }
        }
        finally
        {
            if (active == owner)
            {
                active = null;
                Busy = false;
                Verifying = false;
                Changed?.Invoke();
                if (Automatic && !checkOnly && (retry > 0 || rerun)) Schedule(retry > 0 ? retry : 2);
            }
        }
    }

    public void Dispose()
    {
        accessRetry?.Cancel();
        book.Changed -= OnNotebookChanged;
        var owner = active;
        active = null;
        owner?.Cancel();
        client.Dispose();
    }
}
