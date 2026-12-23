using LineLens;

internal static class FollowCheck
{
    private static void Require(bool condition, string reason)
    {
        if (!condition) throw new InvalidOperationException(reason);
    }

    public static async Task CheckCoreAsync()
    {
        var history = new CaptionHistory();
        var now = DateTimeOffset.Now;
        foreach (var text in new[] { "We decided to call", "We decided to call it a day.",
            "WE decided to call it a day!", "to call it a day.", "We decxded to call it a day.",
            "We decded to call it a day.", "", "We decided to call it a day." })
            history.Record(text, now);
        Require(history.Lines.Count == 1 && history.Current?.Text == "We decided to call it a day.",
            "Partial, shortened, punctuation or one-glyph frames were duplicated");
        history.Record("", now);
        Require(history.Current == null && history.Lines.Count == 1, "Blank should only clear current");
        history.Record("We decided to call", now.AddSeconds(9));
        Require(history.Lines.Count == 2, "An old partial was treated as the current frame");
        history.Clear();
        history.Record("before the meeting.", now);
        history.Record("Call me before the meeting.", now);
        Require(history.Lines.Count == 1 && history.Current?.Text.StartsWith("Call me") == true, "Missing lead-in");
        foreach (string value in new[] { "12", "120", "121", "12.1" }) history.Record($"The requested total was {value}", now);
        Require(history.Lines.Count == 5, "Distinct amounts merged");
        history.Clear();
        for (int i = 0; i < 15; i++) history.Record($"The answer is {i}.", now.AddSeconds(i));
        var chosen = history.Lines[11];
        Require(history.Context(history.Lines[0]) == "" &&
            history.Context(chosen) == string.Join("\n", Enumerable.Range(3, 8).Select(i => $"The answer is {i}.")),
            "Context must contain only the nearest eight earlier captions");
        history.Clear();
        bool rejected = false;
        try { history.Context(chosen); }
        catch (InvalidOperationException) { rejected = true; }
        Require(rejected, "A previous session's selection survived reset");

        var first = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var recorded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int pending = 0, calls = 0;
        var session = new FollowSession(async (source, _) =>
        {
            Require(Interlocked.Increment(ref pending) == 1, "Overlapping reads");
            calls++;
            if (source.Handle == 1)
            {
                first.SetResult();
                await release.Task;
            }
            Interlocked.Decrement(ref pending);
            return source.Title;
        });
        session.Changed += () =>
        {
            if (session.History.Current != null) recorded.TrySetResult();
        };
        session.Start(new VideoWindow(1, 1, "First session"));
        await first.Task.WaitAsync(TimeSpan.FromSeconds(3));
        session.Stop();
        session.Start(new VideoWindow(2, 2, "Second session"));
        await Task.Delay(35);
        Require(calls == 1 && session.History.Lines.Count == 0, "New session failed to wait for previous frame");
        release.SetResult();
        await recorded.Task.WaitAsync(TimeSpan.FromSeconds(3));
        session.Stop();
        await session.Completion.WaitAsync(TimeSpan.FromSeconds(2));
        Require(!session.Live && session.History.Current == null && session.History.Lines.Single().Text == "Second session"
            && pending == 0 && calls == 2, "Stale result or a capture after stop");
        Console.WriteLine("PASS partial and noisy frames, changed numbers, strict context, delayed restart and cancellation");
    }
}
