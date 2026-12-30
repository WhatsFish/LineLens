using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Channels;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LineLens;
using static StudyCheck;

internal static class LearningUiCheck
{
    private const string Summary = """
        [{"index":0,"kind":"短语","quote":"call it a day","meaning":"结束今天的工作，先收工"},
         {"index":1,"kind":"词汇","quote":"reluctant","meaning":"不太情愿的"},
         {"index":2,"kind":"句式","quote":"If only we could","meaning":"要是我们能……就好了，表达愿望"},
         {"index":3,"kind":"短语","quote":"come in handy","meaning":"派上用场"}]
        """;

    private static void Require(bool condition, string reason)
    {
        if (!condition) throw new InvalidOperationException(reason);
    }

    internal static void Toggle(CheckBox button)
    {
        Require(button.IsEnabled && button.IsVisible, "Attempted to toggle unavailable extraction");
        button.IsChecked = button.IsChecked != true;
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    }

    public static async Task DensityAsync(string? directory)
    {
        await using var mock = new MockTutor();
        await mock.StartAsync();
        var model = ModelSettings.Magpie(ModelSettings.DefaultModel, mock.Address, allowText: true);
        var target = new VideoWindow(1, 1, "LineLens · 城市速写工作室  /  Saturday afternoon");
        var session = new FollowSession(async (_, token) => { await Task.Delay(Timeout.Infinite, token); return ""; });
        session.Start(target);
        var panel = new FollowWindow(session, _ => { }, () => model, _ => { })
            { ShowActivated = false, ShowInTaskbar = false, Topmost = false, Opacity = 0, AllowMotion = false };
        var learning = session.Learning;
        (string quote, string meaning, string source)[] examples =
        [
            ("make room for", "给……腾出空间", "Could we make room for one more easel?"),
            ("pick up", "顺路取回", "I'll pick up the frames on my way home."),
            ("run out of", "用完，耗尽", "We might run out of blue paint by noon."),
            ("set aside", "留出，预留", "Let's set aside an hour for the final sketch."),
            ("wrap up", "结束，收尾", "We should wrap up before the light fades."),
            ("bring along", "随身带上", "Can I bring along a friend?"),
            ("take turns", "轮流", "We take turns mixing the paints."),
            ("show up", "到场", "Did the new students show up?"),
            ("start over", "重新开始", "I think I'll start over with a clean page."),
            ("look into", "了解，调查", "We could look into renting a bigger space."),
            ("hold onto", "保留", "Please hold onto your first drawing."),
            ("figure out", "弄明白", "Did you figure out the perspective?"),
            ("drop by", "顺道来访", "Maya might drop by after lunch."),
            ("take a break", "休息一会儿", "Let's take a break before the next pose."),
            ("keep an eye on", "留意，照看", "Could you keep an eye on my brushes?"),
            ("clear up", "放晴", "The sky should clear up soon."),
            ("put away", "收好，放回原处", "We can put away the pencils now.")
        ];
        try
        {
            panel.Show();
            for (int i = 1; i <= 95; i++) session.RecordStudy(target, $"We still need {i} more sheets.");
            mock.Extract = (batch, _) => Task.FromResult("[]");
            Toggle(panel.OptIn);
            await learning.Completion;
            foreach (var (quote, meaning, source) in examples)
            {
                mock.Extract = (_, _) => Task.FromResult(JsonSerializer.Serialize(new[] { new { index = 0, kind = "短语", quote, meaning } }));
                session.RecordStudy(target, source);
                await learning.Completion;
            }
            Require(learning.Review.Count == 17 && session.History.Lines.Count == 112, "Dense synthetic history");
            await Inspect(panel, directory, "Live", panel.OptIn, panel.Expand, panel.ReviewButton, panel.Stop);
            mock.Extract = (_, _) => Task.FromResult(Summary);
            session.RecordStudy(target, "I still need a moment to finish this sketch.");
            await learning.Completion;
            Require(learning.SkippedCount == 1 && learning.Review.Count == 17 && panel.LearningHint.Text.Contains("跳过") &&
                !panel.Retry.IsVisible && !panel.ExtractionNotice.IsVisible && learning.PendingCount == 0,
                "Ungrounded extraction must not create a point or show a retry");
            await Inspect(panel, directory, "Mismatch", panel.OptIn, panel.Expand, panel.ReviewButton);
            mock.Extract = (_, _) => Task.FromResult("not JSON");
            session.RecordStudy(target, "A service problem still needs a retry.");
            await learning.Completion;
            Require(learning.Error != null && panel.Retry.IsVisible, "Format error was silently ignored");
            Click(panel.Stop);
            await Inspect(panel, directory, "Paused", panel.Retry, panel.CancelBatch, panel.Expand, panel.ReviewButton);
            Click(panel.CancelBatch);
            await Inspect(panel, directory, "Summary", panel.CopyReview, panel.Expand, panel.ReviewButton, panel.Stop);
            Require(panel.HistoryLabel.Text.EndsWith("114") && panel.ReviewLabel.Text.EndsWith("17") &&
                panel.PanelSurface.Background is SolidColorBrush { Color.A: 255 } &&
                panel.LearningStatus.Text.Contains("已取消"), "Expected opaque partial summary with 17/114 counts");
            panel.Width = panel.MinWidth;
            await Inspect(panel, directory, "Narrow", panel.CopyReview, panel.Expand, panel.ReviewButton, panel.Stop);
            session.Start(target);
            var time = DateTimeOffset.Now;
            for (int i = 0; i < 1109; i++) session.History.Record($"Inventory item {i}.", time);
            mock.Extract = (batch, _) => Task.FromResult(JsonSerializer.Serialize(batch.Select((source, index) =>
                new { index, kind = "词汇", quote = source.TrimEnd('.'), meaning = "色卡编号" })));
            learning.Enable(model, null);
            for (int i = 0; i < 125; i++) session.RecordStudy(target, $"Swatch {i}.");
            session.Stop();
            await learning.Completion;
            await Inspect(panel, directory, "Completed", panel.CopyReview, panel.Expand, panel.ReviewButton, panel.Stop);
            Require(learning.End == ExtractionEnd.Completed && !panel.LearningBar.IsVisible &&
                panel.ReviewLabel.Text.EndsWith("125") && panel.HistoryLabel.Text.EndsWith("1234") &&
                panel.ActualWidth == 356, "Completed narrow high-count review was truncated or incorrectly labeled");
        }
        finally
        {
            panel.Close();
            await session.Completion;
        }
    }

    private static Task<string> Highlights(string[] batch, CancellationToken token)
    {
        using var response = JsonDocument.Parse(Summary);
        var items = from text in batch
                    from point in response.RootElement.EnumerateArray()
                    let quote = point.GetProperty("quote").GetString()!
                    where text.Contains(quote)
                    select new { quote, index = Array.IndexOf(batch, text), kind = point.GetProperty("kind"),
                        meaning = point.GetProperty("meaning") };
        return Task.FromResult(JsonSerializer.Serialize(items));
    }

    public static async Task RunAsync(string? directory, bool capture = true)
    {
        await using var mock = new MockTutor();
        await mock.StartAsync();
        var store = new SettingsStore(Path.Combine(Path.GetTempPath(), $"LineLens-{Guid.NewGuid():N}.dat"));
        var owner = new MainWindow(store, null, mock.Address) { ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
        var input = Channel.CreateUnbounded<string>();
        var session = new FollowSession((_, token) => input.Reader.ReadAsync(token).AsTask());
        var target = new VideoWindow(1, 1, "LineLens · 工作室里的对话  /  Local sample");
        session.Start(target);
        var model = ModelSettings.Magpie(ModelSettings.DefaultModel, mock.Address, allowText: true);
        Caption? selected = null;
        string copy = "";
        ModelSettings? configured = null;
        var panel = new FollowWindow(session, line => selected = line, () => configured, text => copy = text, owner.Book)
            { ShowActivated = false, Topmost = false, Opacity = 0 };
        var learning = session.Learning;
        async Task Frame(string text, string? expected = null)
        {
            input.Writer.TryWrite(text);
            await Until(() => (session.History.Current?.Text ?? "") == (expected ?? text), "controlled caption");
        }
        async Task CheckBlankConsentAsync(bool reenable)
        {
            mock.Batches.Clear();
            mock.Extract = (_, _) => Task.FromResult("[]");
            session.Start(target);
            panel.SetExpanded(false);
            string earlier = reenable ? "Shx'k qr outside the old theatre." : "Please wait outside the old theatre.";
            const string correction = "She's waiting outside the old theatre.";
            const string later = "The doors open at noon.";
            await Frame(earlier);
            if (reenable)
            {
                Toggle(panel.OptIn);
                Toggle(panel.OptIn);
                Require(!learning.Enabled && panel.OptIn.IsChecked == false, "Second click did not switch extraction off");
            }
            await Frame("");
            Toggle(panel.OptIn);
            await Frame("outside the old theatre.", earlier);
            Require(session.History.Lines.Count == 1, "Expected history to bridge the single blank");
            if (reenable)
            {
                await learning.Completion.WaitAsync(TimeSpan.FromSeconds(3));
                Require(mock.Batches.IsEmpty, "Re-enabling queued a pre-consent reading");
                await Frame(correction);
                Require(session.History.Lines.Count == 1, "Expected an in-place OCR correction");
            }
            await Frame(later);
            Click(panel.Stop);
            await Until(() => !learning.Enabled, "final batch after enabling on a blank");
            string[] expected = reenable ? [correction, later] : [later];
            Require(mock.Batches.SelectMany(batch => batch).SequenceEqual(expected), "Unexpected text across a blank consent boundary");
            if (!reenable)
                Require(panel.Empty.IsVisible && panel.Empty.Text.Contains("暂无") && !panel.LearningBar.IsVisible,
                    "A valid empty response must not look canceled");
        }
        async Task CheckCancelAsync(bool partial)
        {
            mock.Batches.Clear();
            session.Start(target);
            panel.SetExpanded(false);
            await Frame("Let's call it a day.");
            var delayed = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            mock.Extract = (_, token) => partial ? Task.FromResult(Summary) : delayed.Task.WaitAsync(token);
            Toggle(panel.OptIn);
            await Until(() => mock.Batches.Count == 1 && (!partial || !learning.Busy), "initial batch");
            mock.Extract = (_, _) => Task.FromResult("invalid");
            await Frame("Do not resend this line.");
            Click(panel.Stop);
            if (partial) await Until(() => learning.Error != null, "failed last batch");
            Require(panel.CancelBatch.IsVisible && !panel.Stop.IsVisible, "Only explicit cancellation should be available");
            Click(panel.CancelBatch);
            delayed.SetResult(Summary);
            await learning.Completion.WaitAsync(TimeSpan.FromSeconds(3));
            Require(!learning.Enabled && panel.Stop.IsVisible && !panel.CancelBatch.IsVisible && !panel.Retry.IsVisible &&
                mock.Batches.Count == (partial ? 2 : 1), "Canceled batch closed the panel or sent more text");
            if (partial)
                Require(panel.LearningStatus.IsVisible && panel.LearningStatus.Text.Contains("已取消 1 句") &&
                    learning.Review.Count == 1 && panel.CopyReview.IsVisible, "Canceled summary lost its completed portion");
            else
                Require(panel.Empty.IsVisible && panel.Empty.Text.Contains("已取消") && learning.Review.Count == 0,
                    "Canceled summary reported a successful empty response");
            panel.Height = panel.MinHeight;
            await Inspect(panel, directory, partial ? "Partial" : "Canceled", panel.Stop, panel.Expand, panel.ReviewButton);
        }
        async Task CheckRollingConsentAsync()
        {
            mock.Batches.Clear();
            mock.Extract = (_, _) => Task.FromResult("[]");
            session.Start(target);
            const string privateStart = "The private opening stays in the studio";
            await Frame(privateStart);
            await Frame("");
            Toggle(panel.OptIn);
            await Frame("in the studio while we wait", privateStart + " while we wait");
            await Frame("while we wait. >> We decided to call", "We decided to call");
            await Until(() => !learning.Busy && mock.Batches.Count > 0, "fresh speaker after private overlap");
            var current = session.History.Current;
            await Frame("decided to call it a day.", "We decided to call it a day.");
            Click(panel.Stop);
            await Until(() => !learning.Enabled, "rolling consent drain");
            Require(mock.Batches.SelectMany(batch => batch).SequenceEqual(
                ["We decided to call", "We decided to call it a day."]) &&
                current == session.History.Lines[^1], "Unapproved rolling prefix escaped or approved continuation was lost");
            Console.WriteLine("PASS pre-consent overlap stayed local; fresh speaker and approved rolling updates sent exactly once");
        }
        async Task CheckLiveTailAsync()
        {
            session.Start(target);
            const string prefix = "Before the end of the afternoon we had already moved all of the equipment into the studio and found a place for the old piano";
            const string full = prefix + " beside the window where the extra lamp might come in handy.";
            var line = session.RecordStudy(target, prefix);
            await Task.Delay(360);
            var slide = panel.CurrentLine.RenderTransform;
            session.RecordStudy(target, "the old piano beside the window");
            session.RecordStudy(target, "beside the window where the extra lamp might come in handy.");
            Require(line == session.History.Current && line?.Text == full &&
                panel.CurrentLine.RenderTransform == slide, "Growing a caption restarted its animation or changed identity");
            mock.Extract = Highlights;
            Toggle(panel.OptIn);
            await Until(() => learning.Review.Count == 1, "long sentence highlight");
            await Inspect(panel, directory, "Rolling", panel.LiveCard);
            var tail = panel.CurrentLine;
            var rect = tail.ContentEnd.GetCharacterRect(LogicalDirection.Backward);
            Require(tail.Text.StartsWith("… ") && tail.Text.EndsWith("come in handy.") &&
                tail.Inlines.OfType<Run>().Any(r => r.Text == "come in handy" && r.FontWeight == FontWeights.Bold) &&
                rect.Bottom <= tail.ActualHeight + 1 && tail.ActualHeight <= 65 && tail.RenderTransform == slide,
                $"Newest words not visible: {tail.Text}, last glyph {rect}, height {tail.ActualHeight}");
            Click(panel.LiveCard);
            Require(selected?.Text == full && Equals(tail.ToolTip, full), "Truncation changed study source or tooltip");
            Toggle(panel.OptIn);
            panel.AllowMotion = false;
            session.RecordStudy(target, "The next rehearsal begins at noon.");
            panel.UpdateLayout();
            Require(tail.Opacity == 1 && panel.Outgoing.Opacity == 0 && !tail.HasAnimatedProperties &&
                tail.Text == "The next rehearsal begins at noon.", "Reduced motion did not replace the caption immediately");
            panel.AllowMotion = true;
            session.Stop();
            Console.WriteLine("PASS three-line highlighted suffix, rapid growth, no repeat slide, full source and reduced motion");
        }
        async Task CheckScreenCorrectionsAsync()
        {
            const string noisy = "We'll Cáther soon. Please bring-brushes.";
            const string clean = "We'll Gather soon. Please bring brushes.";
            foreach (bool enabledBefore in new[] { false, true })
            {
                mock.Batches.Clear();
                session.Start(target);
                mock.Extract = (_, _) => Task.FromResult("[]");
                if (!enabledBefore) session.RecordStudy(target, noisy);
                Toggle(panel.OptIn);
                if (enabledBefore) session.RecordStudy(target, noisy);
                await learning.Completion;
                await Task.Delay(350);
                var slide = panel.CurrentLine.RenderTransform;
                var current = session.History.Current;
                session.RecordStudy(target, clean);
                await learning.Completion;
                session.RecordStudy(target, noisy);
                session.RecordStudy(target, clean);
                Click(panel.LiveCard);
                Require(selected == current && current?.Text == "Please bring brushes." &&
                    session.History.Context(current) == "We'll Gather soon." && panel.CurrentLine.RenderTransform == slide,
                    "Screen correction lost study context, identity or repeated a transition");
                session.Stop();
                await learning.Completion;
                string[] sent = mock.Batches.SelectMany(batch => batch).ToArray();
                Require(sent.Count(t => t.StartsWith("Please")) == 1 &&
                    (enabledBefore ? sent.Length == 3 && sent.Last() == "We'll Gather soon." : sent.Length == 1),
                    "Repeated cosmetic submission or exposure of an earlier pre-consent correction");
            }
            Console.WriteLine("PASS adjacent revisions: no repeated animation or cosmetic request; pre-consent row stays local");
        }
        try
        {
            panel.Show();
            await Frame("The studio lights are still on.");
            await Frame("Let's call it a day.");
            Require(!panel.IsActive && panel.HistoryList.IsVisible && panel.HistoryList.Items.Count == 1 &&
                panel.HistoryList.Items[0] == session.History.Lines[0], "Default live history duplicates current or steals focus");
            Click(panel.LiveCard);
            Require(selected == session.History.Current, "Live caption is not directly readable");
            await Task.Delay(350);
            await Inspect(panel, directory, "Local", panel.Stop, panel.OptIn, panel.LiveCard, panel.Expand);
            Require(!learning.Used && panel.OptIn.IsChecked == false && !panel.CopyFeedback.IsVisible &&
                panel.LearningHint.Text.Contains("未连接模型") && mock.Batches.IsEmpty, "Missing model must keep capture local");
            double openHeight = panel.Height;
            Click(panel.Expand);
            Require(panel.Height < openHeight && !panel.HistoryList.IsVisible, "History did not collapse");
            Toggle(panel.OptIn);
            Require(!learning.Enabled && panel.OptIn.IsChecked == false && panel.LearningHint.Text.Contains("设置模型") &&
                mock.Batches.IsEmpty, "Missing model left switch on or sent a caption");
            configured = model;
            panel.RefreshLearning();
            Require(!learning.Enabled && panel.LearningHint.Text.Contains("本轮仅本地") && mock.Batches.IsEmpty,
                "Configuring a model enabled extraction");
            panel.Width = panel.MinWidth;
            panel.Height = panel.MinHeight;
            var first = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            mock.Extract = (_, _) => first.Task;
            Toggle(panel.OptIn);
            Require(learning.Enabled && panel.OptIn.IsChecked == true && learning.Busy && !panel.ExtractionNotice.IsVisible,
                "One click must start extraction without a prompt");
            await Until(() => mock.Batches.Count == 1 && panel.CurrentLine.Inlines.OfType<Run>().Any(
                r => r.Text == "call it a day" && r.TextDecorations.Count > 0), "first local underline");
            await Inspect(panel, directory, "Provisional", panel.LiveCard);
            first.SetResult(Summary);
            await Until(() => panel.CurrentLine.Inlines.OfType<Run>().Any(
                r => r.Text == "call it a day" && r.FontWeight == FontWeights.Bold && r.Foreground == panel.Resources["Cyan"]),
                "grounded current highlight");
            mock.Extract = Highlights;
            string[] lines = ["She was reluctant to leave the studio.", "If only we could finish before dinner.",
                "The extra lamp might come in handy.", "Please turn off the light.", "Can we take this outside?",
                "The rain has stopped.", "I thought the last train would be gone by the time we packed up all the equipment."];
            Click(panel.Expand);
            foreach (var line in lines)
            {
                await Frame(line);
                if (line == lines[2])
                {
                    await Until(() => learning.Review.Count == 4, "live highlights");
                    await Inspect(panel, directory, "Highlights", panel.LiveCard, panel.HistoryList);
                    Require(Descendants(panel.HistoryList).OfType<CaptionText>().SelectMany(c => c.Inlines.OfType<Run>())
                            .Count(r => r.FontWeight == FontWeights.Bold) == 3, "Past rows lost highlights");
                }
            }
            await Until(() => !learning.Busy && learning.Review.Count == 4, "first live summary");
            Require(mock.Batches.SelectMany(batch => batch).SequenceEqual(["Let's call it a day.", .. lines]) &&
                mock.Lines.IsEmpty && mock.Lookups.IsEmpty,
                "Only eligible text should be sent");
            int sent = mock.Batches.Count;
            panel.Width = panel.MinWidth;
            panel.Height = panel.MinHeight;
            await Inspect(panel, directory, "Live-small", panel.Stop, panel.LiveCard, panel.Expand, panel.ReviewButton, panel.OptIn);
            Click(panel.ReviewButton);
            panel.Height = panel.MinHeight;
            await Inspect(panel, directory, "Live-review", panel.Stop, panel.LiveCard, panel.Expand, panel.ReviewButton);
            Require(panel.ReviewList.Items.Count == 3 && panel.ReviewPane.ViewportHeight > 90, "Review layout");
            Click(panel.Expand);
            Require(panel.HistoryList.IsVisible && panel.HistoryList.Items.Count == 8, "Return to live history");
            Click(panel.LiveCard);
            Require(selected == session.History.Current && selected?.Text == lines[^1], "Current study lost its source");
            var pending = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            mock.Extract = (_, _) => pending.Task;
            await Frame("This last line needs a final check.");
            Click(panel.Stop);
            await Until(() => mock.Batches.Count == sent + 1, "finish dispatch");
            Require(!session.Live && panel.CancelBatch.IsVisible && !panel.Stop.IsVisible && panel.ReviewPane.IsVisible,
                "Pending extraction must have one explicit cancellation action");
            pending.SetResult("invalid");
            await Until(() => learning.Error != null && !learning.Busy, "failed extraction");
            panel.Height = panel.MinHeight;
            await Inspect(panel, directory, "Retry-small", panel.Retry, panel.CancelBatch, panel.CopyReview, panel.Expand);
            Require(!panel.Stop.IsVisible, "A second close action can silently discard a retryable batch");
            mock.Extract = (_, _) => Task.FromResult("[]");
            Click(panel.Retry);
            await Until(() => !learning.Enabled, "successful retry");
            Require(mock.Batches.Count == sent + 2 && learning.Error == null && learning.Review.Count == 4 &&
                panel.Stop.IsVisible && !panel.CancelBatch.IsVisible && !panel.LearningBar.IsVisible,
                "Manual retry must retain earlier validated results");
            panel.Width = 408;
            panel.Height = 660;
            await Inspect(panel, directory, "Summary", panel.Expand, panel.CopyReview, panel.ReviewButton);
            var star = Descendants(panel.ReviewList).OfType<BookmarkButton>().First();
            Require(star.IsVisible && star.IsEnabled && star.DataContext is ReviewItem, "Inactive review bookmark");
            Click(star);
            await Until(() => owner.Book.Entries.Count > 0, "review bookmark");
            Require(owner.Book.Entries.Single() is { Pending: true, Expression: "call it a day" } && mock.Batches.Count == sent + 2,
                "Review star lost context or created a new request");
            await owner.Book.CompleteAsync(owner.Book.Entries.Single() with { Meaning = "收工", Sections = [new("本句用法", ["结束工作"])] });
            Require(Equals(star.Content, "★") && !owner.Book.Entries.Single().Pending, "Review detail did not complete");
            Click(panel.CopyReview);
            Require(panel.CopyFeedback.IsVisible && copy.Contains("【短语】call it a day") && copy.Contains("【词汇】reluctant") &&
                copy.Contains("【句式】If only we could") && copy.Contains(lines[2]) && !copy.Contains("studio lights"),
                "Copied categories, original text and opt-in boundary");
            panel.Width = panel.MinWidth;
            panel.Height = panel.MinHeight;
            await Inspect(panel, directory, "Summary-small", panel.CopyReview, panel.Expand, panel.ReviewButton);
            var last = Descendants(panel.ReviewList).OfType<Button>().Last();
            panel.ReviewPane.ScrollToEnd();
            await panel.Dispatcher.InvokeAsync(panel.UpdateLayout, DispatcherPriority.ApplicationIdle);
            Click(last);
            Require(selected?.Text == lines[1] && panel.ReviewPane.VerticalOffset > 0, "Source navigation or scrolling");
            Click(panel.Expand);
            Require(panel.HistoryList.IsVisible && !panel.ReviewPane.IsVisible, "Return to history after stop");
            await CheckBlankConsentAsync(reenable: false);
            await CheckBlankConsentAsync(reenable: true);
            await CheckRollingConsentAsync();
            await CheckLiveTailAsync();
            await CheckScreenCorrectionsAsync();
            Console.WriteLine("PASS blank at consent, bridged fragment, disable/re-enable and in-place correction: exact payloads");
            await CheckCancelAsync(partial: false);
            await CheckCancelAsync(partial: true);
            Console.WriteLine("PASS explicit cancellation during final drain and retry, partial vs. canceled vs. successful empty");
            mock.Batches.Clear();
            session.Start(target);
            panel.SetExpanded(false);
            await Frame("A new session with no model requests.");
            Require(!learning.Enabled && !learning.Used && panel.OptIn.IsVisible && panel.OptIn.IsChecked == false &&
                !panel.ReviewButton.IsVisible && learning.Review.Count == 0, "A session started without a model must remain local");
            Toggle(panel.OptIn);
            Toggle(panel.OptIn);
            await learning.Completion.WaitAsync(TimeSpan.FromSeconds(3));
            Require(!learning.Enabled && mock.Batches.IsEmpty, "Immediate switch-off did not cancel dispatch");
            Toggle(panel.OptIn);
            panel.Close();
            await session.Completion.WaitAsync(TimeSpan.FromSeconds(3));
            Require(!learning.Enabled && !session.Live && mock.Batches.IsEmpty, "Closing the panel flushed private text");
            Console.WriteLine("PASS synthetic WPF single-click opt-in, missing model, grouped review, copy sink, history/source, retry, reset and close");
            if (capture) await CheckTrayAsync(owner, model, mock);
        }
        finally
        {
            if (panel.IsLoaded) panel.Close();
            session.Learning.Disable();
            session.Stop();
            if (owner.Tray != null && Application.Current.Windows.Cast<Window>().Contains(owner))
                owner.Tray.Menu.Items.OfType<MenuItem>().Last().RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            else if (owner.Tray == null) owner.Close();
            store.Save(null);
        }
    }

    private static async Task CheckTrayAsync(MainWindow window, ModelSettings model, MockTutor mock)
    {
        window.EnableTray();
        window.Show();
        await Until(() => window.Tray != null && window.ModelName.Text.Contains(model.Model), "test tray loaded");
        SetPermission(window, true);
        await CheckCaptureAsync(window, model, mock);
    }

    private static async Task CheckShutdownAsync(MainWindow window, ModelSettings model, MockTutor mock, VideoWindow target)
    {
        var learning = window.Follow.Learning;
        window.Follow.Start(target);
        await Until(() => window.Follow.History.Current != null, "current before switching model");
        mock.Extract = async (_, token) => { await Task.Delay(5000, token); return "[]"; };
        learning.Enable(model, window.Follow.History.Current);
        await Until(() => mock.Batches.Count == 1, "authorized current before model change");
        learning.Observe(new Caption("Queued only.", DateTimeOffset.Now));
        _ = window.Dispatcher.InvokeAsync(() =>
        {
            var dialog = window.OwnedWindows.OfType<SettingsWindow>().Single();
            dialog.Opacity = 0;
            dialog.Service.SelectedIndex = (int)Provider.Custom;
            dialog.Address.Text = mock.Address;
            dialog.Model.Text = "local-mock";
            Click(dialog.Enable);
            if (dialog.IsVisible) dialog.Close();
        });
        Click(window.Settings);
        Require(!learning.Enabled && window.ModelName.Text.Contains("local-mock") && window.Follow.Extraction.Enabled,
            "Model change restarted extraction or overwrote the preference");
        window.Follow.Stop();
        await window.Follow.Completion.WaitAsync(TimeSpan.FromSeconds(3));
        Require(mock.Batches.Count == 1 && mock.Batches.Single().Single() != "Queued only.", "Model change sent a queued caption");
        foreach (var action in new[] { "hide", "finish-hide", "quit" })
        {
            mock.Batches.Clear();
            var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            mock.Extract = async (_, token) =>
            {
                using var registration = token.Register(() => cancelled.TrySetResult());
                await Task.Delay(350);
                return Summary;
            };
            window.Follow.Start(target);
            await Until(() => window.Follow.History.Current != null, "active tray fixture");
            var time = DateTimeOffset.Now;
            learning.Enable(model, window.Follow.History.Current);
            await Until(() => mock.Batches.Count == 1, "pending tray extraction");
            if (action == "finish-hide")
            {
                learning.Observe(new Caption("Keep this queued line local.", time));
                window.Follow.Stop();
            }
            bool quit = action == "quit";
            if (quit) window.Tray!.Menu.Items.OfType<MenuItem>().Last().RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            else window.Close();
            await learning.Completion.WaitAsync(TimeSpan.FromSeconds(3));
            await window.Follow.Completion.WaitAsync(TimeSpan.FromSeconds(3));
            await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(3));
            await Task.Delay(400);
            Require(!window.IsVisible && !window.Follow.Live && !learning.Enabled && learning.Review.Count == 0 &&
                mock.Batches.Count == 1 && Application.Current.Windows.Cast<Window>().Contains(window) != quit,
                "Hidden or exited window left background extraction running");
        }
        Console.WriteLine("PASS service change, actual tray close and hidden quit: aborted with no late result or resubmission");
    }

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int width, int height, uint flags);

    private static async Task CheckCaptureAsync(MainWindow window, ModelSettings model, MockTutor mock)
    {
        mock.Batches.Clear();
        mock.ContinueStream.TrySetResult();
        mock.Extract = (_, _) => Task.FromResult(Summary);
        var sample = new SampleWindow { ShowActivated = false, ShowInTaskbar = false, Left = 0, Top = 0 };
        sample.SourceInitialized += (_, _) =>
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(sample).Handle;
            Require(SetWindowPos(hwnd, 1, 0, 0, 0, 0, 0x0213), "Could not place synthetic source behind the desktop");
        };
        try
        {
            sample.Show();
            sample.Captions.Text = "See you tomorrow.";
            window.Follow.Extraction.Choose(false);
            window.OnFollowShortcut(Program.Target(sample));
            var overlay = window.FollowPanel ?? throw new InvalidOperationException("Missing panel");
            overlay.Opacity = 0;
            overlay.Topmost = false;
            await Until(() => window.Follow.History.Current?.Text == sample.Captions.Text, "explicit local choice");
            Require(mock.Batches.IsEmpty && mock.Lines.IsEmpty && mock.Lookups.IsEmpty, "Passive capture sent captions");
            sample.Captions.Text = "We decided to call it a day.";
            await Until(() => window.Follow.History.Current?.Text == sample.Captions.Text, "next local caption");
            Require(mock.Batches.IsEmpty && overlay.OptIn.IsChecked == false, "Discovery enabled extraction");
            Toggle(overlay.OptIn);
            await Until(() => mock.Batches.Count == 1 && !window.Follow.Learning.Busy, "one click processes current caption");
            Toggle(overlay.OptIn);
            await window.Follow.Learning.Completion.WaitAsync(TimeSpan.FromSeconds(3));
            Require(!window.Follow.Learning.Enabled && overlay.OptIn.IsChecked == false, "Switch-off failed");
            Toggle(overlay.OptIn);
            Click(overlay.Stop);
            await Until(() => !window.Follow.Learning.Enabled, "short session finalization");
            Require(mock.Batches.Single().SequenceEqual([sample.Captions.Text]) &&
                window.Follow.Learning.Review.Single().Source == sample.Captions.Text,
                "Consent boundary or source grounding changed in the real capture flow");
            await window.Follow.Completion.WaitAsync(TimeSpan.FromSeconds(3));
            overlay.Close();
            window.Width = window.MinWidth;
            window.Height = window.MinHeight;
            window.Result.Text = "Keep my edit.";
            window.Close();
            Click(window.Tray!.Menu.Items.OfType<MenuItem>().First());
            await Until(() => window.IsVisible && window.WindowState == WindowState.Normal, "restore home from tray");
            window.UpdateLayout();
            Require(window.Result.Text == "Keep my edit." && mock.Lines.IsEmpty && window.History.IsVisible &&
                window.Settings.TranslatePoint(new Point(window.Settings.ActualWidth, 0), window).X < window.ActualWidth,
                "Restoring summary changed the editor or clipped settings at minimum size");
            Click(window.History);
            var reopened = window.FollowPanel ?? throw new InvalidOperationException("Cannot reopen history");
            reopened.Opacity = 0;
            reopened.Topmost = false;
            Require(Equals(window.History.Content, "学习小结") && reopened.ReviewPane.IsVisible &&
                reopened.CopyReview.IsEnabled, "Summary button did not reopen review");
            Click(reopened.Expand);
            Require(reopened.HistoryList.IsVisible && !reopened.ReviewPane.IsVisible, "History lost after reopening");
            reopened.Close();
            mock.Batches.Clear();
            Console.WriteLine("PASS owned WGC source -> OCR -> one click on changed current, off/on without replay");
            await CheckShutdownAsync(window, model, mock, Program.Target(sample));
        }
        finally { sample.Close(); }
    }

    internal static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var nested in Descendants(child)) yield return nested;
        }
    }

    private static async Task Inspect(FollowWindow panel, string? directory, string name, params FrameworkElement[] actions)
    {
        if (directory != null) await Task.Delay(350);
        await panel.Dispatcher.InvokeAsync(panel.UpdateLayout, DispatcherPriority.ApplicationIdle);
        var root = (FrameworkElement)panel.Content;
        Console.WriteLine($"{name}: {panel.ActualWidth}x{panel.ActualHeight}, caption={panel.CurrentLine.ActualHeight:F0}, review={panel.ReviewPane.ViewportHeight:F0}");
        foreach (var action in actions)
        {
            var pos = action.TranslatePoint(new Point(), root);
            Require(action.IsVisible && action.IsEnabled && pos.X >= -1 && pos.Y >= -1 &&
                pos.X + action.ActualWidth <= root.ActualWidth + 1 && pos.Y + action.ActualHeight <= root.ActualHeight + 1,
                $"{name}: clipped control {action.Name}");
            if (action is not Button button || button.Content is not TextBlock label) continue;
            var start = label.TranslatePoint(new Point(), button);
            var natural = new FormattedText(label.Text, System.Globalization.CultureInfo.CurrentUICulture,
                label.FlowDirection, new Typeface(label.FontFamily, label.FontStyle, label.FontWeight, label.FontStretch),
                label.FontSize, label.Foreground, VisualTreeHelper.GetDpi(label).PixelsPerDip);
            Require(start.X >= button.Padding.Left - 1 && start.X + natural.Width <= button.ActualWidth - button.Padding.Right + 1 &&
                label.ActualWidth + 1 >= natural.Width && label.ActualHeight + 1 >= natural.Height,
                $"{name}: clipped label {label.Text} at {start.X} width {natural.Width} inside {button.ActualWidth}");
            if (button == panel.ReviewButton)
                Console.WriteLine($"Review: {label.Text}, text={natural.Width:F1}, button={button.ActualWidth:F1}");
        }
        if (directory == null) return;
        var visual = new DrawingVisual();
        var size = new Rect(0, 0, root.ActualWidth, root.ActualHeight);
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(panel.Background, null, size);
            var content = new VisualBrush(root)
            {
                ViewboxUnits = BrushMappingMode.Absolute,
                Viewbox = size,
                AutoLayoutContent = false
            };
            dc.DrawRectangle(content, null, size);
        }
        var image = new RenderTargetBitmap((int)size.Width, (int)size.Height, 96, 96, PixelFormats.Pbgra32);
        image.Render(visual);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(image));
        using var file = File.Open(Path.Combine(directory, name + ".png"), FileMode.CreateNew);
        png.Save(file);
    }
}
