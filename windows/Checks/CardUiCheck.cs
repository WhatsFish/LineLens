using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using LineLens;
using static CardCheck;
using static StudyCheck;

internal static class CardUiCheck
{
    private static void Choose(StudyView view, int index) => Click((Button)view.Choices.Children[index]);
    private static void Page(StudyView view, int index) => Click((Button)view.Pages.Children[index]);

    private static async Task Inspect(Window window, StudyView view, string? directory, string name)
    {
        await window.Dispatcher.InvokeAsync(window.UpdateLayout, DispatcherPriority.ApplicationIdle);
        Require(view.IsVisible && view.Scroll.ViewportHeight > 50 && view.Scroll.ScrollableWidth == 0 &&
            view.Translation.IsVisible, $"Clipped {name}: {view.ActualWidth} x {view.ActualHeight}, body {view.Scroll.ViewportHeight}");
        if (window is ReadingWindow panel)
        {
            var cap = ReadingWindow.ReadingHeight(2000, Overlay.WorkArea(panel).Height - 16);
            Require(panel.ActualHeight <= cap + 1 && (panel.ActualHeight >= cap - 1 || view.Scroll.ScrollableHeight < 2),
                $"Incorrect height for {name}: {panel.ActualHeight} with {view.Scroll.ScrollableHeight} overflow below {cap}");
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
            availableWindows: () => [Program.Target(video)]);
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
            Click(main.TryLine);
            Click(main.Study);
            await Until(() => main.CopyNotes.IsEnabled, "first topic");
            var home = main.Answer;
            Require(home.Choices.Children.Count == 4 && home.Pages.Children.Count == 3 && mock.Requests.Count == 1 &&
                home.Sections.Children.OfType<TextBlock>().First().Text == "一句话记住", "Home choices or memory cue");
            await Inspect(main, home, directory, "Home");
            Page(home, 1);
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
            Require(home.Term.Text == "a few ounces of" && !home.Pages.IsVisible && mock.Requests.Count == 2, "Double submission");
            WordCheck.Choose(main, "coffee");
            await Until(() => main.Back.IsVisible && main.CopyNotes.IsEnabled, "lookup");
            Click(main.CopyNotes);
            Require(copied.Contains("我请你取") && copied.Contains("土耳其语") && !copied.Contains("计量单位"), "Lookup note leaked topic");
            Click(main.Back);
            Require(home.Term.Text == "a few ounces of" && Answer(main).Contains("加几盎司水"), "Lost quantity after lookup");
            WordCheck.Choose(main, "coffee");
            Click(main.Back);
            Choose(home, 0);
            Require(home.Term.Text == "lukewarm" && mock.Requests.Count == 3 && Answer(main).Contains("常见搭配"), "Cached return");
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
            Require(home.Term.Text == "a few ounces of" && !Answer(main).Contains("过时") && mock.Requests.Count == 7, "Late result");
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
            await Until(() => compact.Scroll.ViewportHeight > 100, "initial panel layout");
            await Inspect(panel, compact, directory, "Panel");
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
            Click(panel.Full);
            Require(main.Reading == null && Answer(main).Contains("派生词") && mock.Requests.Count == 10, "Lost page on full view");
            var report = new SettingsWindow(store, null, timings: main.Timings);
            report.Show();
            Click(report.Diagnostics);
            var entries = report.Entries.Text;
            Require(main.Timings.Entries.Count == 10 && report.Report.IsVisible && report.Build.Text.Contains("构建") &&
                new[] { "首译", "首个重点", "首段详解", "切换重点", "缓存复用", "已取消", "截图精读" }.All(entries.Contains) &&
                !new[] { "coffee", "lukewarm", mock.Address, mock.Key, "派生词" }.Any(entries.Contains),
                "Missing or sensitive timing fields");
            if (directory != null) await Program.ScreenshotAsync(report, Path.Combine(directory, "Timing.png"));
            report.Close();
            Console.WriteLine("PASS owned sample OCR, shared panel and home state, overflow, Esc and cached return");
        }
        finally
        {
            delayed.TrySetResult("本句用法｜结束");
            main.Close();
            video.Close();
            temp.Delete(true);
        }
    }
}
