namespace LineLens;

internal sealed record ReviewItem(StudyPoint Point, Caption Caption, string Source)
{
    public string Note => $"【{Point.Kind}】{Point.Quote} · {Point.Meaning}\n{Source}";
}

internal enum ExtractionEnd { None, Completed, Cancelled, Interrupted }

// Owned by the follow dispatcher. Only observed, opted-in rows enter the queue.
internal sealed class LearningSession
{
    private readonly List<(Caption Caption, string Source)> pending = [];
    private readonly Dictionary<Caption, string> submitted = [];
    private readonly List<ReviewItem> results = [];
    private ModelSettings? service;
    private CancellationTokenSource? worker;
    private Action? validate;
    private readonly HashSet<Caption> approved = [];
    private (Caption Caption, string Source)[] retryBatch = [];
    private bool finishing;

    public bool Enabled => service != null;
    public bool Paused { get; private set; }
    public bool Busy => worker != null;
    public bool Used { get; private set; }
    public ExtractionEnd End { get; private set; }
    public int PendingCount => pending.Count;
    public int DiscardedCount { get; private set; }
    public int SkippedCount { get; private set; }
    public bool LastBatchSkipped { get; private set; }
    public string? Error { get; private set; }
    public string? WaitStatus { get; private set; }
    public Task Completion { get; private set; } = Task.CompletedTask;
    public event Action? Changed;
    public IReadOnlyList<ReviewItem> Review => results
        .Where(item => item.Caption.Text == item.Source).DistinctBy(item => item.Point.Key).ToArray();

    public void Reset(Action? validateTarget = null)
    {
        validate = validateTarget;
        results.Clear();
        submitted.Clear();
        Used = Paused = false;
        SkippedCount = 0;
        End = ExtractionEnd.None;
        DiscardedCount = 0;
        Deactivate();
    }

    public void Enable(ModelSettings settings, Caption? current)
    {
        if (Enabled || Paused || !settings.AllowText) return;
        service = settings;
        LastBatchSkipped = false;
        Used = true;
        End = ExtractionEnd.None;
        DiscardedCount = 0;
        Observe(current);
        Changed?.Invoke();
    }

    public void Disable(bool interrupted = false)
    {
        if (!Enabled) return;
        DiscardedCount = pending.Count;
        End = pending.Count == 0 ? ExtractionEnd.Completed :
            interrupted ? ExtractionEnd.Interrupted : ExtractionEnd.Cancelled;
        Deactivate();
    }

    private void Deactivate()
    {
        service = null;
        approved.Clear();
        finishing = false;
        retryBatch = [];
        Error = null;
        ClearHints();
        pending.Clear();
        CancelWorker();
        Changed?.Invoke();
    }

    private void ClearHints()
    {
        foreach (var (caption, _) in pending)
            if (caption.Display.Hint != null) caption.Highlight(null);
    }

    private void CancelWorker()
    {
        var previous = worker;
        worker = null;
        WaitStatus = null;
        previous?.Cancel();
    }

    public void Pause()
    {
        if (Paused) return;
        Paused = true;
        if (Busy)
        {
            CancelWorker();
            ClearHints();
            Error = "提取已中断。视频恢复后可重试。";
        }
        Changed?.Invoke();
    }

    public void Observe(Caption? current, bool fullyObserved = true)
    {
        bool refresh = Paused;
        Paused = false;
        if (current != null)
        {
            // Cosmetic OCR fixes do not warrant a second paid request. Retain only
            // already validated quotes that still match the exact revised text.
            if (submitted.TryGetValue(current, out var prior) && prior != current.Text &&
                CaptionHistory.SameWords(prior, current.Text))
            {
                submitted[current] = current.Text;
                int index = pending.IndexOf((current, prior));
                if (index >= 0 && approved.Contains(current)) pending[index] = (current, current.Text);
                for (int i = 0; i < results.Count; i++)
                    if (results[i].Caption == current && results[i].Source == prior &&
                        results[i].Point.Revalidate(current.Text) is { } point)
                        results[i] = new ReviewItem(point, current, current.Text);
                current.Highlight(null, results.Where(item => item.Caption == current && item.Source == current.Text)
                    .Select(item => item.Point).ToArray());
                refresh = true;
            }
            refresh |= results.RemoveAll(item => item.Caption == current && item.Source != current.Text) != 0;
            // A joined row can carry words from before opt-in. Only extend a row already
            // approved in this consent period, or one seen in full on the new screen.
            if (Enabled && !finishing && (fullyObserved || approved.Contains(current)))
            {
                approved.Add(current);
                if (submitted.GetValueOrDefault(current) != current.Text && !pending.Contains((current, current.Text)))
                {
                    pending.RemoveAll(row => row.Caption == current);
                    pending.Add((current, current.Text));
                    if (Error == null) current.Highlight(StudyPoint.LocalHint(current.Text));
                    else refresh = true;
                }
            }
        }
        if (refresh) Changed?.Invoke();
        Send();
    }

    public void Finish()
    {
        if (!Enabled) return;
        if (Paused) { Disable(interrupted: true); return; }
        finishing = true;
        Send();
        Changed?.Invoke();
    }

    public void Retry()
    {
        if (Paused || Error == null) return;
        Error = null;
        foreach (var (caption, source) in pending)
            if (caption.Text == source) caption.Highlight(StudyPoint.LocalHint(source));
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
                var manualRetry = retryBatch;
                (Caption Caption, string Source)[] batch = [];
                string[] SelectBatch()
                {
                    if (WaitStatus != null)
                    {
                        WaitStatus = null;
                        Changed?.Invoke();
                    }
                    token.ThrowIfCancellationRequested();
                    pending.RemoveAll(row => !approved.Contains(row.Caption) || row.Caption.Text != row.Source);
                    if (pending.Count == 0) return [];
                    validate?.Invoke();
                    token.ThrowIfCancellationRequested();
                    // Only a user retry pins the failed rows. Automatic retries sample the live queue again.
                    batch = manualRetry.Select(row => (row.Caption, Source: row.Caption.Text))
                        .Where(pending.Contains).ToArray();
                    if (batch.Length == 0)
                        batch = pending.Take(Math.Min(3, pending.Count - 1)).Prepend(pending[^1]).ToArray();
                    retryBatch = batch;
                    foreach (var row in batch) submitted[row.Caption] = row.Source;
                    return batch.Select(row => row.Source).ToArray();
                }
                var result = await Tutor.ExtractPendingAsync(settings, SelectBatch, token, partial =>
                {
                    var newest = batch[0];
                    if (worker != owner || token.IsCancellationRequested || newest.Caption.Text != newest.Source) return;
                    var hint = StudyPoint.StreamHint(partial, newest.Source);
                    if (hint != null && hint != newest.Caption.Display.Hint) newest.Caption.Highlight(hint);
                }, progress: progress =>
                {
                    if (worker != owner || token.IsCancellationRequested) return;
                    if (WaitStatus == progress.WaitStatus) return;
                    WaitStatus = progress.WaitStatus;
                    Changed?.Invoke();
                });
                token.ThrowIfCancellationRequested();
                if (result == null) { retryBatch = []; break; }
                var (points, unmatched) = result.Value;
                int skipped = 0;
                for (int i = 0; i < batch.Length; i++)
                {
                    var row = batch[i];
                    var caption = row.Caption;
                    string source = caption.Text;
                    if (!approved.Contains(caption) || submitted.GetValueOrDefault(caption) != source ||
                        !pending.Contains((caption, source))) continue;
                    var confirmed = points.Where(point => point.Index == i).ToArray();
                    bool missing = unmatched.Contains(i);
                    if (row.Source != source)
                    {
                        if (!CaptionHistory.SameWords(row.Source, source)) continue;
                        var valid = confirmed.Select(point => point.Revalidate(source)).OfType<StudyPoint>().ToArray();
                        missing |= confirmed.Length != 0 && valid.Length == 0;
                        confirmed = valid;
                    }
                    // An ungrounded suggestion is not a failed request. Retire the
                    // row like an empty answer, retaining history and valid peers.
                    if (missing) skipped++;
                    pending.Remove((caption, source));
                    caption.Highlight(null, confirmed);
                    results.AddRange(confirmed.Select(point => new ReviewItem(point, caption, source)));
                }
                retryBatch = [];
                SkippedCount += skipped;
                LastBatchSkipped = skipped > 0;
                Changed?.Invoke();
            }
            while (pending.Count > 0);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (TargetUnavailableException ex)
        {
            if (worker == owner) Error = ex.Message;
        }
        catch (Exception ex) when (ex is StudyException or OperationCanceledException)
        {
            if (worker == owner)
                Error = ex is StudyException ? ex.Message : "提取超时，请重试。";
        }
        finally
        {
            owner.Dispose();
            if (worker == owner)
            {
                worker = null;
                WaitStatus = null;
                if (Error != null) ClearHints();
                if (finishing && Error == null) Disable();
                else Changed?.Invoke();
            }
        }
    }
}
