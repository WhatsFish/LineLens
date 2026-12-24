namespace LineLens;

internal sealed record ReviewItem(StudyPoint Point, Caption Caption, string Source)
{
    public string Note => $"【{Point.Kind}】{Point.Quote} · {Point.Meaning}\n{Source}";
}

// Owned by the follow dispatcher. Only observed, opted-in rows enter the queue.
internal sealed class LearningSession
{
    private readonly List<(Caption Caption, DateTimeOffset Queued)> pending = [];
    private readonly Dictionary<Caption, string> submitted = [];
    private readonly List<ReviewItem> results = [];
    private ModelSettings? service;
    private CancellationTokenSource? worker;
    private Action? validate;
    private bool finishing;

    public bool Enabled => service != null;
    public bool Paused { get; private set; }
    public bool Busy => worker != null;
    public bool Used { get; private set; }
    public bool Incomplete { get; private set; }
    public string? Error { get; private set; }
    public Task Completion { get; private set; } = Task.CompletedTask;
    public event Action? Changed;
    public IReadOnlyList<ReviewItem> Review => results
        .Where(item => item.Caption.Text == item.Source).DistinctBy(item => item.Point.Key).ToArray();

    public void Reset(Action? validateTarget = null)
    {
        validate = validateTarget;
        results.Clear();
        submitted.Clear();
        Used = Paused = Incomplete = false;
        Deactivate();
    }

    public void Enable(ModelSettings settings, Caption? current, DateTimeOffset now)
    {
        if (Enabled || Paused) return;
        service = settings;
        Used = true;
        Observe(current, now);
        Changed?.Invoke();
    }

    public void Disable()
    {
        Incomplete |= pending.Count > 0;
        Deactivate();
    }

    private void Deactivate()
    {
        service = null;
        finishing = false;
        Error = null;
        pending.Clear();
        CancelWorker();
        Changed?.Invoke();
    }

    private void CancelWorker()
    {
        var previous = worker;
        worker = null;
        previous?.Cancel();
    }

    public void Pause()
    {
        if (Paused) return;
        Paused = true;
        if (Busy)
        {
            CancelWorker();
            Error = "提取已中断。视频恢复后可重试。";
        }
        Changed?.Invoke();
    }

    public void Observe(Caption? current, DateTimeOffset now)
    {
        bool refresh = Paused;
        Paused = false;
        if (current != null)
        {
            // The OCR winner can change in place without adding a new history row.
            refresh |= results.RemoveAll(item => item.Caption == current && item.Source != current.Text) != 0;
            if (Enabled && !finishing && submitted.GetValueOrDefault(current) != current.Text &&
                (pending.Count == 0 || pending[^1].Caption != current))
                pending.Add((current, now));
        }
        if (refresh) Changed?.Invoke();
        if (pending.Count >= 8 || pending.Count > 0 && now - pending[0].Queued >= TimeSpan.FromSeconds(15))
            Send();
    }

    public void Finish()
    {
        if (!Enabled) return;
        if (Paused) { Disable(); return; }
        finishing = true;
        Send();
        Changed?.Invoke();
    }

    public void Retry()
    {
        if (Paused || Error == null) return;
        Error = null;
        Send();
    }

    private void Send()
    {
        if (service == null || Busy || Paused || Error != null) return;
        if (pending.Count == 0)
        {
            if (finishing) Disable();
            return;
        }
        worker = new CancellationTokenSource();
        Completion = ProcessAsync(service, worker, Completion);
        Changed?.Invoke();
    }

    private async Task ProcessAsync(ModelSettings settings, CancellationTokenSource owner, Task previous)
    {
        var token = owner.Token;
        try
        {
            await Task.Yield();
            await previous;
            do
            {
                token.ThrowIfCancellationRequested();
                validate?.Invoke();
                var batch = pending.Take(12).Select(row => (row.Caption, Source: row.Caption.Text)).ToArray();
                foreach (var row in batch) submitted[row.Caption] = row.Source;
                var points = await Tutor.ExtractAsync(settings, batch.Select(row => row.Source).ToArray(), token);
                token.ThrowIfCancellationRequested();
                // Retain corrected rows for a later batch, never attach a stale response.
                for (int i = batch.Length - 1; i >= 0; i--)
                    if (batch[i].Caption.Text == batch[i].Source) pending.RemoveAt(i);
                foreach (var point in points)
                {
                    var row = batch[point.Index];
                    if (row.Caption.Text == row.Source) results.Add(new ReviewItem(point, row.Caption, row.Source));
                }
                Changed?.Invoke();
            }
            while (finishing && pending.Count > 0);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (TargetUnavailableException ex)
        {
            if (worker == owner) Error = ex.Message;
        }
        catch (Exception ex) when (ex is StudyException or OperationCanceledException)
        {
            if (worker == owner) Error = ex is StudyException ? ex.Message : "提取超时，请重试。";
        }
        finally
        {
            owner.Dispose();
            if (worker == owner)
            {
                worker = null;
                if (finishing && Error == null) Disable();
                else Changed?.Invoke();
            }
        }
    }
}
