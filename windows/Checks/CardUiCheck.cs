using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using LineLens;
using static CardCheck;
using static StudyCheck;

internal static class CardUiCheck
{
    private static void Choose(StudyView view, int index) => Click((Button)view.Choices.Children[index]);
    private static void Page(StudyView view, int index) => Click((Button)view.Pages.Children[index]);

    private static void CheckSelection(StudyView view)
    {
        view.Translation.SelectAll();
        Require(view.Translation.SelectedText == view.Translation.Text && ApplicationCommands.Copy.CanExecute(null, view.Translation),
            "Translation is not selectable");
        view.Translation.Select(0, 0);
        view.Heading.SelectAll();
        Require(view.Heading.Selection.Text.Contains("lukewarm") && view.Heading.Selection.Text.Contains("微温的") &&
            ApplicationCommands.Copy.CanExecute(null, view.Heading), "Heading is not selectable");
        view.Heading.Selection.Select(view.Heading.Document.ContentStart, view.Heading.Document.ContentStart);
    }

    private static async Task Inspect(Window window, StudyView view, string? directory, string name)
    {
        await window.Dispatcher.InvokeAsync(window.UpdateLayout, DispatcherPriority.ApplicationIdle);
        Require(view.IsVisible && view.Translation.IsVisible, $"Missing translation for {name}");
        if (window is MainWindow main)
            Require(view.DetailScroll == null && main.Page.ScrollableWidth == 0, "Unexpected nested home scrolling");
        if (window is ReadingWindow panel)
        {
            var cap = ReadingWindow.ReadingHeight(2000, Overlay.WorkArea(panel).Height - 16);
            var scroll = view.DetailScroll!;
            Require(scroll.ViewportHeight > 50 && scroll.ScrollableWidth == 0 && panel.ActualHeight <= cap + 1 &&
                (panel.ActualHeight >= cap - 1 || scroll.ScrollableHeight < 2),
                $"Incorrect height for {name}: {panel.ActualHeight} with {scroll.ScrollableHeight} overflow below {cap}");
        }
        foreach (var control in view.Choices.Children.Cast<Button>().Concat(view.Pages.Children.Cast<Button>()).Where(b => b.IsVisible))
        {
            var at = control.TranslatePoint(new Point(), window);
            Require(at.X >= 0 && at.X + control.ActualWidth <= window.ActualWidth && at.Y < window.ActualHeight, name + " clipped selector");
        }
        if (directory != null) await Program.ScreenshotAsync(window, Path.Combine(directory, name + ".png"));
    }

    public static async Task RunAsync(string? directory)
    {
        await using var mock = new MockTutor();
        await mock.StartAsync();
        var temp = Directory.CreateTempSubdirectory("LineLens-Cards-");
        var store = new SettingsStore(Path.Combine(temp.FullName, "test.dat"));
        string copied = "";
        var video = new SampleWindow();
        video.Captions.Text = "I am asking you to take a few\nounces of lukewarm coffee.";
        var main = new MainWindow(store, null, mock.Address, value => copied = value,
            availableWindows: () => [Program.Target(video)], dataFolder: temp.FullName,
            follow: UiCapture.Sample(video, temp.FullName));
        var delayed = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        const string pattern = "本句用法｜这里在提出明确的请求。\n关键结构｜ask + 人 + to + 动词原形\n例句｜I asked her to stay. 我请她留下。";
        int attempts = 0;
        mock.StudyReply = (input, _) => input switch
        {
            { Focus: "coffee" } => Task.FromResult(Dictionary),
            { Expression: "a few ounces of" } => Task.FromResult(Quantity),
            { Expression: "I am asking you to" } => Task.FromResult(++attempts == 1 ? "词汇｜coffee｜咖啡\n本句用法｜错位" : pattern),
            { Expression: "lukewarm coffee" } => delayed.Task,
            _ => Task.FromResult(CoffeeAnswer)
        };
        try
        {
            main.Show();
            await Until(() => main.ModelName.Text.Contains(ModelSettings.DefaultModel), "mock ready");
            await SetPermission(main, true);
            Click(main.TryLine);
            Click(main.Study);
            await Until(() => main.CopyNotes.IsEnabled, "first topic");
            var home = main.Answer;
            Require(home.Choices.Children.Count == 4 && home.Pages.Children.Count == 3 && mock.Requests.Count == 1 &&
                home.Sections.Children.OfType<TextBlock>().First().Text == "一句话记住", "Home choices or memory cue");
            await Inspect(main, home, directory, "Home");
            CheckSelection(home);
            var tab = (Button)home.Pages.Children[1];
            Require(tab.Focus(), "Cannot reach the page selector");
            tab.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(tab), 0, Key.Enter)
            { RoutedEvent = Keyboard.KeyDownEvent });
            Require(Answer(main).Contains("派生词") && !Answer(main).Contains("常见搭配"), "Word pages mixed");
            await Inspect(main, home, directory, "Home-forms");
            main.Width = main.MinWidth;
            main.Height = main.MinHeight;
            main.Page.ScrollToBottom();
            await Inspect(main, home, directory, "Home-narrow");
            Click(main.CopyNotes);
            Require(copied.Contains("微温的咖啡") && copied.Contains("lukewarmness") && copied.Contains("温水") &&
                copied.Contains("The soup") && !copied.Contains("请求句式") && mock.Requests.Count == 1, "Incomplete notes or page request");
            Choose(home, 1);
            Choose(home, 1);
            await Until(() => main.CopyNotes.IsEnabled, "quantity");
            Require(home.Heading.Text == "a few ounces of" && !home.Pages.IsVisible && mock.Requests.Count == 2, "Double submission");
            await WordCheck.ChooseAsync(main, "coffee");
            await Until(() => main.Back.IsVisible && main.CopyNotes.IsEnabled, "lookup");
            Click(main.CopyNotes);
            Require(copied.Contains("我请你取") && copied.Contains("土耳其语") && !copied.Contains("计量单位"), "Lookup note leaked topic");
            Click(main.Back);
            Require(home.Heading.Text == "a few ounces of" && Answer(main).Contains("加几盎司水"), "Lost quantity after lookup");
            await WordCheck.ChooseAsync(main, "coffee");
            Click(main.Back);
            Choose(home, 0);
            Require(home.Heading.Text == "lukewarm" && mock.Requests.Count == 3 && Answer(main).Contains("常见搭配"), "Cached return");
            Choose(home, 2);
            await Until(() => main.Retry.IsVisible, "invalid detail");
            Require(!main.CopyNotes.IsEnabled && home.Translation.IsVisible, "Invalid content copyable");
            Click(main.Retry);
            await Until(() => main.CopyNotes.IsEnabled, "pattern retry");
            Require(mock.Requests.Count == 5 && attempts == 2 && Answer(main).Contains("明确的请求"), "Wrong retry");
            Choose(home, 3);
            await Until(() => mock.Requests.Count == 6, "pending detail");
            Click(main.Stop);
            Require(main.Retry.IsVisible && !main.CopyNotes.IsEnabled, "Interrupted topic exposed notes");
            Click(main.Retry);
            await Until(() => mock.Requests.Count == 7, "retry detail");
            Choose(home, 1);
            delayed.SetResult("本句用法｜过时的结果");
            await Task.Delay(250);
            Require(home.Heading.Text == "a few ounces of" && !Answer(main).Contains("过时") && mock.Requests.Count == 7, "Late result");
            main.Result.Text = Coffee;
            Require(!main.CopyNotes.IsEnabled && !home.IsVisible, "Edit retained a card");
            Click(main.Study);
            await Until(() => main.CopyNotes.IsEnabled, "edited line");
            Require(mock.Requests.Count == 8, "Edit retained the cache");
            Console.WriteLine("PASS WPF selector, narrow layout, paging, complete notes, lookup return, cancel, late response and edit");
            video.Show();
            await Task.Delay(350);
            main.OnShortcut(() => Program.Target(video));
            await Until(() => main.Reading != null && main.CopyNotes.IsEnabled, "shortcut OCR");
            var panel = main.Reading!;
            var compact = panel.Explanation;
            Require(main.Result.Text == Coffee && mock.Requests.Count == 9, "Wrong OCR or new source reused the editor");
            await Until(() => compact.DetailScroll!.ViewportHeight > 100, "initial panel layout");
            await Inspect(panel, compact, directory, "Panel");
            CheckSelection(compact);
            Page(compact, 2);
            await Inspect(panel, compact, directory, "Panel-examples");
            Choose(compact, 1);
            await Until(() => main.CopyNotes.IsEnabled, "panel quantity");
            await Inspect(panel, compact, directory, "Panel-quantity");
            Click(panel.More);
            Require(panel.More.ContextMenu.IsOpen && panel.Lookup.IsEnabled, "Missing overflow lookup");
            panel.More.ContextMenu.IsOpen = false;
            Click(panel.Lookup);
            await Until(() => main.Lookup.ContextMenu is { IsOpen: true }, "overflow word menu");
            main.HandleShortcut(Key.Escape, ModifierKeys.None);
            Require(main.Reading == panel && mock.Requests.Count == 10, "Opening lookup sent a request");
            Choose(compact, 0);
            Page(compact, 1);
            ClickWord(compact.SourceLine, "lukewarm");
            Require(panel.Back.IsVisible && compact.Heading.Text == "lukewarm", "Source lookup missed the cached word");
            Click(panel.Back);
            Require(Answer(main).Contains("派生词") && mock.Requests.Count == 10, "Lookup lost the selected page");
            Click(panel.Full);
            Require(main.Reading == null && Answer(main).Contains("派生词") && mock.Requests.Count == 10, "Lost page on full view");
            main.Page.ScrollToEnd();
            await main.Dispatcher.InvokeAsync(main.UpdateLayout, DispatcherPriority.ApplicationIdle);
            var offset = main.Page.VerticalOffset;
            var size = main.RenderSize;
            Click(main.Settings);
            var report = main.Preferences!;
            await report.Dispatcher.InvokeAsync(report.UpdateLayout, DispatcherPriority.ApplicationIdle);
            var settingsHeight = report.ActualHeight;
            report.Diagnostics.IsExpanded = true;
            await report.Dispatcher.InvokeAsync(report.UpdateLayout, DispatcherPriority.ApplicationIdle);
            var entries = report.Entries.Text;
            Require(main.Timings.Entries.Count == 10 && report.Entries.IsVisible && report.Build.Text.Contains("构建") &&
                new[] { "首译", "首个重点", "首段详解", "切换重点", "缓存复用", "已取消", "截图精读" }.All(entries.Contains) &&
                !new[] { "coffee", "lukewarm", mock.Address, mock.Key, "派生词" }.Any(entries.Contains),
                "Missing or sensitive timing fields");
            if (directory != null) await Program.ScreenshotAsync(main, Path.Combine(directory, "Timing.png"));
            Require(report.ActualHeight <= settingsHeight + 1 && report.SettingsScroll.ScrollableHeight > 0,
                "Diagnostics expanded past settings");
            report.SettingsScroll.ScrollToEnd();
            await Until(() => report.SettingsScroll.VerticalOffset >= report.SettingsScroll.ScrollableHeight - 1, "last timing reachable");
            report.Diagnostics.IsExpanded = false;
            await Until(() => !report.Entries.IsVisible && report.Configuration.IsVisible, "collapse diagnostics");
            Click(main.ReturnToStudy);
            await main.Dispatcher.InvokeAsync(main.UpdateLayout, DispatcherPriority.ApplicationIdle);
            Require(main.Preferences == null && main.Page.IsVisible && main.RenderSize == size &&
                Math.Abs(main.Page.VerticalOffset - offset) < 1 && Answer(main).Contains("派生词") &&
                mock.Requests.Count == 10, "Settings lost reading state");
            Console.WriteLine("PASS owned sample OCR, shared panel and home state, overflow, Esc and cached return");
            await CheckLongHome(main, mock, directory);
            await CheckPanelStreams(main, mock, video, directory);
            main.WindowState = WindowState.Normal;
            int sent = mock.Requests.Count;
            await Configure(main, mock);
            Require(main.Study.IsEnabled && !main.CopyNotes.IsEnabled && !home.IsVisible && mock.Requests.Count == sent,
                "Switching service retained or submitted a study");
            Click(main.Study);
            await Until(() => main.CopyNotes.IsEnabled, "same line after service change");
            Require(mock.Requests.Count == sent + 1 && mock.Requests.Last().Line == Coffee, "New service reused prior answer");
            await CaptureSharedScene(main, mock, directory);
        }
        finally
        {
            delayed.TrySetResult("本句用法｜结束");
            main.Close();
            video.Close();
            temp.Delete(true);
        }
    }

    internal static void ClickWord(LookupText text, string word, bool select = false, int occurrence = 1)
    {
        text.UpdateLayout();
        var span = (Span)((Paragraph)text.Document.Blocks.FirstBlock!).Inlines.FirstInline!;
        var run = span.Inlines.OfType<Run>().Where(r => r.Text == word).ElementAt(occurrence - 1);
        var rect = run.ContentStart.GetPositionAtOffset(word.Length / 2)!.GetCharacterRect(LogicalDirection.Forward);
        var point = new Point(rect.Left + 1, rect.Top + rect.Height / 2);
        Require(text.IsVisible && text.HitAt(point) == run, "Missing glyph target: " + word);
        text.Selection.Select(run.ContentStart, select ? run.ContentEnd : run.ContentStart);
        text.ReleaseWord(text.HitAt(point), point);
    }

    private static async Task CaptureSharedScene(MainWindow main, MockTutor mock, string? directory)
    {
        var scene = ReferenceScene.Load();
        string entry = scene.Entry;
        mock.StudyReply = (input, _) => Task.FromResult(input.Focus == "" ? scene.Answer : entry);
        main.ShowStudyShortcut(VideoChord.Study);
        main.ShowFollowShortcut(VideoChord.Follow);
        main.ApplyTheme(false);
        main.Width = 520;
        main.Height = 680;
        main.Result.Text = scene.Line;
        main.Page.ScrollToTop();
        await main.Dispatcher.InvokeAsync(main.UpdateLayout, DispatcherPriority.ApplicationIdle);
        if (directory != null) await Program.ScreenshotAsync(main, Path.Combine(directory, "reference-home.png"));
        Click(main.Study);
        await Until(() => main.CopyNotes.IsEnabled, "shared design scene");
        Require(main.Answer.Translation.Text == scene.Translation && Answer(main).Contains(scene.Phrase),
            "Shared design fixture did not render");
        main.Page.ScrollToTop();
        await Inspect(main, main.Answer, directory, "study");
        if (directory != null)
        {
            main.Width = 580;
            main.Height = 750;
            await UiCapture.Home(main, directory, "study-default");
            main.Width = 520;
            main.Height = 680;
        }
        int requests = mock.Requests.Count;
        var home = main.Answer;
        ClickWord(home.Heading, scene.Word, select: true);
        Require(ApplicationCommands.Copy.CanExecute(null, home.Heading) && !main.Back.IsVisible, "Selection submitted a lookup");
        Click(home.Star);
        await Until(() => main.Book.Entries.Count == 1, "shared phrase saved");
        ClickWord(home.Heading, scene.Word);
        await Until(() => main.Back.IsVisible && main.CopyNotes.IsEnabled, "direct lookup");
        Require(home.ParentHeading.Text == scene.Phrase && Equals(home.ParentStar.Content, "★") &&
            Equals(home.Star.Content, "☆") && home.Heading.Text == scene.Word && main.Back.Content.Equals("返回短语"),
            "Lookup lost the expression or reused its star");
        Click(home.Star);
        await Until(() => main.Book.Entries.Count == 2, "independent word saved");
        await Inspect(main, home, directory, "study-word");
        Click(home.ParentStar);
        await Until(() => main.Book.Entries.Count == 1 && main.Book.Entries.Single().Expression == scene.Word, "only word remains");
        Click(main.Back);
        ClickWord(main.SourceLine, scene.Word);
        Require(Equals(home.Star.Content, "★") && mock.Requests.Count == requests + 1, "Same source position missed cache");
        Click(home.Star);
        await Until(() => main.Book.Entries.Count == 0, "word removed");
        Click(main.Back);
        Require(home.Heading.Text == scene.Phrase && main.CopyNotes.IsEnabled &&
            mock.Requests.Count == requests + 1, "Parent return issued an extra request");
        main.ApplyTheme(true);
        Click(main.EditLine);
        Require(main.Result.IsVisible && main.Result.IsKeyboardFocused && !home.IsVisible, "Cannot edit the original line");
        Click(main.Study);
        await Until(() => main.CopyNotes.IsEnabled, "dark study");
        await Inspect(main, home, directory, "study-dark");
        main.Width = main.MinWidth;
        main.Height = main.MinHeight;
        await Inspect(main, home, directory, "study-narrow");
        if (directory != null) await UiCapture.Home(main, directory, "study-narrow");
        main.Page.ScrollToBottom();
        await main.Dispatcher.InvokeAsync(main.UpdateLayout, DispatcherPriority.ApplicationIdle);
        Require(main.Page.VerticalOffset >= main.Page.ScrollableHeight - 1, "Narrow home cannot reach the last example");
        main.Page.ScrollToTop();
        var late = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        mock.StudyReply = (input, _) => input.Focus == "call" ? late.Task : Task.FromResult(entry);
        try
        {
            Require(home.Heading.Focus(), "Expression is not keyboard reachable");
            foreach (var key in new[] { Key.Right, Key.Enter })
                home.Heading.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(home.Heading), 0, key)
                    { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            await Until(() => main.PendingBack.IsVisible && mock.Requests.Last().Focus == "call", "keyboard lookup");
            ClickWord(home.ParentHeading, "it");
            await Until(() => main.CopyNotes.IsEnabled && home.Heading.Text == "it", "direct function word");
            ClickWord(home.ParentHeading, "a");
            await Until(() => main.CopyNotes.IsEnabled && home.Heading.Text == "a", "single-letter function word");
            Click(main.Back);
            ClickWord(home.Heading, "call");
            await Until(() => main.PendingBack.IsVisible && mock.Requests.Last().Focus == "call", "second in-flight lookup");
            Click(main.PendingBack);
            late.SetResult(entry);
            await Task.Delay(150);
            Require(home.Heading.Text == scene.Phrase && main.CopyNotes.IsEnabled && !main.Back.IsVisible, "Late lookup replaced original");
        }
        finally { late.TrySetResult(entry); }
        Console.WriteLine("PASS shared home, selection, indexed keyboard and pointer targets, independent stars, cached and pending return");
    }

    private static async Task CheckLongHome(MainWindow main, MockTutor mock, string? directory)
    {
        const string translation = "站在小店门口的朋友对我说，他想请我从那只放在窗边、已经没有多少热气的玻璃壶里取几液量盎司微温的咖啡，放进那个蓝色陶杯里，等店员回来以后再把壶放回原位，因为晚上还有客人会来这里喝咖啡。";
        var answer = translation + CoffeeAnswer[CoffeeAnswer.IndexOf('\n')..];
        mock.StudyReply = (_, _) => Task.FromResult(answer);
        main.Result.Text = Coffee + " The blue mug is on the shelf.";
        Click(main.Study);
        await Until(() => main.CopyNotes.IsEnabled, "long translation");
        var home = main.Answer;
        await main.Dispatcher.InvokeAsync(main.UpdateLayout, DispatcherPriority.ApplicationIdle);
        Require(home.Translation.Text == translation && home.Translation.LineCount > 3 &&
            home.Translation.GetLastVisibleLineIndex() == home.Translation.LineCount - 1 &&
            home.DetailScroll == null && main.Page.ScrollableHeight > 0, "Home truncated translation");
        var choice = (Button)home.Choices.Children[0];
        Require(choice.Focus(), "Cannot focus topic");
        main.Page.ScrollToVerticalOffset(home.TranslatePoint(new Point(), main.Page).Y + main.Page.VerticalOffset);
        await Inspect(main, home, directory, "Home-long");
        Require(main.HandleShortcut(Key.PageDown, ModifierKeys.None), "PageDown unavailable");
        await Until(() => main.Page.VerticalOffset == main.Page.ScrollableHeight, "home page down");
        Require(main.HandleShortcut(Key.PageUp, ModifierKeys.None), "PageUp unavailable");
        await Until(() => main.Page.VerticalOffset < main.Page.ScrollableHeight, "home page up");
        main.Page.ScrollToTop();
        Console.WriteLine("PASS single home scroll, selectable headword and full long translation, Enter and page keys");
    }

    private static async Task CheckWaiting(MainWindow main, MockTutor mock, VideoWindow target, string? directory)
    {
        mock.StudyChunks = [];
        var pending = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        mock.StudyReply = (_, token) => pending.Task.WaitAsync(token);
        main.OnShortcut(() => target);
        var panel = main.Reading!;
        await Until(() => panel.Placeholder.IsVisible && panel.Activity.Text.Contains("翻译"), "pending panel");
        await panel.Dispatcher.InvokeAsync(panel.UpdateLayout, DispatcherPriority.ApplicationIdle);
        var scale = (ScaleTransform)panel.Wave.Children[2].RenderTransform;
        var sweep = panel.Shimmer.Background.RelativeTransform;
        var size = panel.RenderSize;
        Require(panel.Original.Text == Coffee && panel.Original.IsVisible && panel.Cancel.Focus() &&
            panel.Wave.IsVisible && panel.Track.IsVisible && !panel.Explanation.IsVisible, "Missing waiting controls");
        panel.AllowMotion = false;
        Require(!scale.HasAnimatedProperties && !sweep.HasAnimatedProperties && panel.Wave.IsVisible &&
            panel.Cancel.IsKeyboardFocused, "Reduced motion lost controls or kept moving");
        panel.AllowMotion = true;
        if (SystemParameters.ClientAreaAnimation)
        {
            var start = scale.ScaleY;
            await Until(() => Math.Abs(scale.ScaleY - start) > .1 && sweep.HasAnimatedProperties, "moving waveform");
        }
        if (directory != null) UiCapture.Save(UiCapture.Render(panel.Surface, Brushes.Black), Path.Combine(directory, "Panel-waiting.png"));
        Require(size == panel.RenderSize, "Waveform resized panel");
        panel.Hide();
        Require(!scale.HasAnimatedProperties && !sweep.HasAnimatedProperties, "Hidden panel still moving");
        panel.Show();
        Click(panel.Cancel);
        await Until(() => panel.Retry.IsVisible, "stopped waiting");
        Require(!panel.Wave.IsVisible && !panel.Placeholder.IsVisible && !scale.HasAnimatedProperties &&
            !sweep.HasAnimatedProperties && panel.Original.Text == Coffee, "Cancel retained progress or lost line");
        mock.StudyReply = (_, _) => Task.FromResult("");
        Click(panel.Retry);
        await Until(() => panel.Retry.IsVisible && !panel.Cancel.IsVisible, "failed retry");
        Require(!panel.Track.IsVisible && !sweep.HasAnimatedProperties, "Failed retry kept moving");
        mock.StudyReply = (_, token) => pending.Task.WaitAsync(token);
        Click(panel.Retry);
        await Until(() => panel.Placeholder.IsVisible, "waiting on retry");
        main.HandleShortcut(Key.Escape, ModifierKeys.None);
        Require(main.Reading == null && !scale.HasAnimatedProperties && !sweep.HasAnimatedProperties,
            "Esc retained panel or animation");
        Console.WriteLine("PASS shortcut waiting, reduced motion, hide, stop, failed retry and Esc");
    }

    private static async Task CheckPanelStreams(MainWindow main, MockTutor mock, SampleWindow video, string? directory)
    {
        var target = Program.Target(video);
        await CheckWaiting(main, mock, target, directory);
        int requests = mock.Requests.Count;
        var longAnswer = CoffeeAnswer + "\n" + string.Join("\n", Enumerable.Range(1, 24)
            .Select(i => $"常见搭配｜第 {i} 条补充说明：温度、语气和搭配随上下文而变化。"));
        foreach (int delay in new[] { 0, 35, 125 })
        {
            for (int i = 0; i < 8; i++)
            {
                var answer = i % 2 == 0 ? longAnswer : CoffeeAnswer;
                mock.StudyReply = (_, _) => Task.FromResult(answer);
                mock.ChunkDelay = delay;
                mock.StudyChunks = [answer[..5], answer[5..(answer.IndexOf('\n') + 1)],
                        answer[(answer.IndexOf('\n') + 1)..answer.IndexOf("本句用法")],
                        answer[answer.IndexOf("本句用法")..]];
                main.OnShortcut(() => target);
                var panel = main.Reading!;
                var view = panel.Explanation;
                if (delay == 125)
                {
                    await Until(() => view.Translation.IsVisible, "streamed translation");
                    Require(panel.Cancel.IsVisible && !panel.Copy.IsVisible && !panel.Original.IsVisible &&
                        panel.Activity.IsVisible && panel.Wave.IsVisible && !panel.Placeholder.IsVisible,
                        "Missing controls or stale placeholder during streaming");
                }
                await Until(() => main.CopyNotes.IsEnabled, "stream finish");
                Require(!panel.Wave.IsVisible && !panel.Shimmer.Background.RelativeTransform.HasAnimatedProperties,
                    "Completed panel kept moving");
                await panel.Dispatcher.InvokeAsync(panel.UpdateLayout, DispatcherPriority.ApplicationIdle);
                var edge = panel.Top + panel.ActualHeight;
                int movements = 0;
                panel.SizeChanged += (_, _) => movements++;
                panel.LocationChanged += (_, _) => movements++;
                await Task.Delay(300);
                Require(movements == 0 && panel.Top + panel.ActualHeight == edge, "Unstable first opening after completion");
                var scroll = view.DetailScroll!;
                if (i % 2 == 0)
                {
                    Require(scroll.ScrollableHeight > 0 && Math.Abs(panel.Height -
                        ReadingWindow.ReadingHeight(5000, Overlay.WorkArea(panel).Height - 16)) < 1, "Long card cap");
                    var before = view.Pages.TranslatePoint(new Point(), panel);
                    main.HandleShortcut(Key.PageDown, ModifierKeys.None);
                    await Until(() => scroll.VerticalOffset > 0, "panel page down");
                    Require(view.Pages.TranslatePoint(new Point(), panel) == before && view.Translation.IsVisible,
                        "Panel overview moved with details");
                    if (delay == 0 && i == 0) await Inspect(panel, view, directory, "Panel-long");
                    Page(view, 2);
                    await Until(() => scroll.VerticalOffset == 0 && panel.ActualHeight < edge - panel.Top, "short page did not reset");
                    Page(view, 0);
                    await Until(() => panel.Top + panel.ActualHeight == edge, "long page did not recover");
                    if (i == 0)
                    {
                        panel.Height = panel.FitContent(panel.Width, 300);
                        await panel.Dispatcher.InvokeAsync(panel.UpdateLayout, DispatcherPriority.ApplicationIdle);
                        Require(panel.Height <= 234 && scroll.ScrollableHeight > 0 && !view.Layout.Children.Contains(view.Overview)
                            && panel.Footer.TranslatePoint(new Point(0, panel.Footer.ActualHeight), panel).Y <= panel.ActualHeight,
                            "Small work area hid actions");
                    }
                }
                else Require(scroll.ScrollableHeight < 2 || panel.Height >=
                    ReadingWindow.ReadingHeight(5000, Overlay.WorkArea(panel).Height - 16) - 1, "Short panel clipped");
                main.HandleShortcut(Key.Escape, ModifierKeys.None);
            }
        }
        Require(mock.Requests.Count == requests + 24, "Page switches submitted another study");
        Console.WriteLine("PASS 24 fresh WPF panel streams (0/35/125 ms chunks), stable edge, pinned controls, scroll reset and small area");
    }
}
