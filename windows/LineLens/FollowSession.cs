using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace LineLens;

internal sealed class ExtractionPreference
{
    private readonly string? path;
    public bool Enabled { get; private set; } = true;
    public string? Error { get; private set; }

    public ExtractionPreference(string? folder)
    {
        if (folder == null) return;
        path = Path.Combine(folder, "extraction.json");
        try { Enabled = JsonSerializer.Deserialize<bool>(File.ReadAllBytes(path)); }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Enabled = false;
            Error = "无法读取 AI 提取偏好，已切换为本地跟看。";
        }
    }

    public void Choose(bool enabled)
    {
        Enabled = enabled;
        Error = null;
        if (path == null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + "." + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(enabled));
                File.Move(temp, path, true);
            }
            finally { File.Delete(temp); }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Error = "无法保存 AI 提取偏好，仅本次运行有效。";
        }
    }
}

internal sealed class FollowSession(Func<VideoWindow, CancellationToken, Task<string>>? read = null, string? dataFolder = null)
{
    private CancellationTokenSource? monitor;
    private int manualFrame;
    public CaptionHistory History { get; } = new();
    public LearningSession Learning { get; } = new();
    public ExtractionPreference Extraction { get; } = new(dataFolder);
    public bool UseSystemOcr { get; set; }
    public VideoWindow? Target { get; private set; }
    public bool Live => monitor != null;
    public string Status { get; private set; } = "";
    public Task Completion { get; private set; } = Task.CompletedTask;
    public event Action? Changed;

    public async Task<string> ReadOnceAsync(VideoWindow target, CancellationToken token)
    {
        if (read != null) return await read(target, token);
        using var capture = new WindowCapture(target, UseSystemOcr);
        return await capture.ReadCaptionAsync(token);
    }

    public void Start(VideoWindow target, ModelSettings? model = null)
    {
        Learning.Reset(read == null ? target.Validate : null);
        Stop();
        History.Clear();
        Target = target;
        monitor = new CancellationTokenSource();
        Status = "正在识别字幕…";
        // Sample the preference and model only at the start of a new, empty session.
        if (Extraction.Enabled && model is { AllowText: true }) Learning.Enable(model, null);
        Completion = PollAsync(target, monitor, Completion);
        Changed?.Invoke();
    }

    public void Stop(string? reason = null)
    {
        if (monitor == null) return;
        var previous = monitor;
        monitor = null;
        previous.Cancel();
        History.Record("", DateTimeOffset.Now);
        Status = reason ?? "已停止跟看";
        if (reason == null) Learning.Finish();
        else Learning.Disable(interrupted: true);
        Changed?.Invoke();
    }

    public Caption? RecordStudy(VideoWindow target, string text)
    {
        if (!Live || Target != target || Learning.Paused || !text.Any(char.IsLetterOrDigit)) return null;
        manualFrame++;
        Record(text, "跟看中", available: true);
        return History.Current;
    }

    private void Record(string text, string status, bool available)
    {
        var previous = History.Current;
        int count = History.Lines.Count;
        var tail = History.Lines.LastOrDefault();
        var before = tail?.Text;
        History.Record(text, DateTimeOffset.Now, revised => Learning.Observe(revised, fullyObserved: false));
        if (available)
        {
            if (tail != null && (tail == History.Current || tail.Text != before))
                Learning.Observe(tail, fullyObserved: tail.Text == text.Trim());
            for (int i = count; i < History.Lines.Count; i++) Learning.Observe(History.Lines[i]);
            if (History.Current == null) Learning.Observe(null);
        }
        else
        {
            History.BreakStream();
            Learning.Pause();
        }
        if (previous == History.Current && before == tail?.Text && Status == status) return;
        Status = status;
        Changed?.Invoke();
    }

    private async Task PollAsync(VideoWindow target, CancellationTokenSource owner, Task draining)
    {
        var token = owner.Token;
        try
        {
            // Wait for a cancelled capture to release its frame even on a rapid restart.
            await Task.Yield();
            await draining;
            using var capture = new WindowCapture(target, UseSystemOcr);
            int failures = 0;
            while (!token.IsCancellationRequested)
            {
                int startedAt = manualFrame;
                string text = "", status;
                bool available = false;
                try
                {
                    text = read == null ? await capture.ReadCaptionAsync(token) : await read(target, token);
                    available = true;
                    failures = 0;
                    status = text.Length == 0 ? "等待英文字幕…" : "跟看中";
                }
                catch (TargetUnavailableException ex)
                {
                    if (owner != monitor) return;
                    if (ex.Closed) { Stop("视频窗口已关闭"); return; }
                    status = ex.Message;
                }
                catch (Exception ex) when (ex is COMException or Win32Exception or InvalidOperationException
                    or NotSupportedException or UnauthorizedAccessException or ArgumentException or TimeoutException
                    or OperationCanceledException)
                {
                    if (owner != monitor) return;
                    if (++failures >= 3 || ex is NotSupportedException or UnauthorizedAccessException)
                    {
                        Stop($"跟看已停止：{ex.Message}");
                        return;
                    }
                    status = "暂时无法取帧，正在重试…";
                }
                token.ThrowIfCancellationRequested();
                // Do not roll back a newer manual observation with an older in-flight poll.
                if (!available || startedAt == manualFrame) Record(text, status, available);
                await Task.Delay(available ? 430 : 1000, token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally { owner.Dispose(); }
    }
}
