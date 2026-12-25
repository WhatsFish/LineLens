using System.ComponentModel;
using System.Runtime.InteropServices;

namespace LineLens;

internal sealed class FollowSession(Func<VideoWindow, CancellationToken, Task<string>>? read = null)
{
    private CancellationTokenSource? monitor;
    public CaptionHistory History { get; } = new();
    public LearningSession Learning { get; } = new();
    public VideoWindow? Target { get; private set; }
    public bool Live => monitor != null;
    public string Status { get; private set; } = "";
    public Task Completion { get; private set; } = Task.CompletedTask;
    public event Action? Changed;

    public void Start(VideoWindow target)
    {
        Learning.Reset(read == null ? target.Validate : null);
        Stop();
        History.Clear();
        Target = target;
        monitor = new CancellationTokenSource();
        Status = "正在识别字幕…";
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
        else Learning.Disable();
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
            using var capture = new WindowCapture(target);
            int failures = 0;
            while (!token.IsCancellationRequested)
            {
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
                var previous = History.Current;
                var previousText = previous?.Text;
                var now = DateTimeOffset.Now;
                History.Record(text, now);
                var current = History.Current;
                // A fragment after one blank can revive a longer reading from before consent.
                if (available) Learning.Observe(current?.Text == text.Trim() ? current : null, now);
                else Learning.Pause();
                if (previous != current || previousText != current?.Text || Status != status)
                {
                    Status = status;
                    Changed?.Invoke();
                }
                await Task.Delay(available ? 430 : 1000, token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally { owner.Dispose(); }
    }
}
