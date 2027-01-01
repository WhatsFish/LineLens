using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using LineLens;
using static StudyCheck;

internal static class ViewingCheck
{
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(nint hwnd, int index);

    private static void CheckStandbyActivation(StandbyWindow bar)
    {
        const int gwlExStyle = -20, wsExNoActivate = 0x08000000;
        int style = GetWindowLong(new WindowInteropHelper(bar).Handle, gwlExStyle);
        Require((style & wsExNoActivate) != 0, "Standby can activate before WPF receives the click");
    }

    private static void Press(Button button, bool down)
    {
        if (down)
            button.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(button),
                Environment.TickCount, Key.Space) { RoutedEvent = Keyboard.KeyDownEvent });
        else
        {
            // No real keyboard focus or mouse capture on an inactive desktop.
            button.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, Environment.TickCount, button, null)
                { RoutedEvent = Keyboard.LostKeyboardFocusEvent });
            Click(button);
        }
        Require(button.IsPressed == down, "Playback action did not enter/leave pressed state");
        var label = (ContentPresenter)button.Template.FindName("Label", button);
        Require(TextElement.GetForeground(label) == (down ? button.FindResource("Cyan") : button.Foreground),
            "Pressed playback action did not change its text color");
    }

    private sealed class Lease(Action release) : IDisposable
    {
        public void Dispose() => release();
    }

    private static void CheckHeadingActions(LookupText heading, Pronunciation voice, BookmarkButton star)
    {
        heading.UpdateLayout();
        var play = voice.Children.OfType<Button>().Single();
        var left = play.TranslatePoint(new Point(), heading);
        var right = star.TranslatePoint(new Point(), heading);
        var start = heading.Document.ContentStart.GetNextInsertionPosition(LogicalDirection.Forward)!;
        var first = start.GetCharacterRect(LogicalDirection.Forward);
        Require(play.IsVisible && star.IsVisible && play.RenderSize == star.RenderSize &&
            Math.Abs(left.Y - right.Y) < 1 && right.X - left.X - play.ActualWidth >= 4 &&
            Math.Abs(left.Y + play.ActualHeight / 2 - first.Y - first.Height / 2) <= 3,
            $"Misaligned heading actions: {left}, {right}, first character {first}");
    }

    public static void CheckBindings()
    {
        var temp = Directory.CreateTempSubdirectory("LineLens-keys-");
        var busy = new HashSet<VideoChord>();
        var live = new HashSet<VideoChord>();
        IDisposable Register(VideoChord chord, Action action)
        {
            if (busy.Contains(chord) || !live.Add(chord)) throw new Win32Exception(1409);
            return new Lease(() => Require(live.Remove(chord), "Double release"));
        }
        VideoBindings New(string? folder = null) => new(folder, Register, () => { }, () => { }, () => { });
        try
        {
            var alt1 = new VideoChord(1, '1');
            var alt2 = new VideoChord(1, '2');
            var ctrl1 = new VideoChord(2, '1');
            var ctrl2 = new VideoChord(2, '2');
            using (var keys = New())
            {
                keys.Start();
                Require(live.SetEquals([alt1, alt2, VideoChord.Mask]), "Preferred keys missing");
            }
            var legacy = new VideoChord(3, 'K');
            var path = Path.Combine(temp.FullName, "shortcuts.json");
            File.WriteAllText(path, JsonSerializer.Serialize(new { Study = legacy, Follow = alt2 }));
            busy.Add(VideoChord.Mask);
            using (var keys = New(temp.FullName))
            {
                keys.Start();
                Require(keys.Mask == VideoChord.AlternateMask && live.SetEquals([legacy, alt2, keys.Mask]), "Legacy fallback");
            }
            busy.Add(VideoChord.AlternateMask);
            using (var keys = New(temp.FullName))
            {
                keys.Start();
                Require(keys.MaskError == 1409 && live.SetEquals([legacy, alt2]), "Mask collision broke legacy pair");
                keys.Change(VideoAction.Mask, new(2, '8'));
                Require(keys.MaskError == 0 && live.Contains(new(2, '8')), "Mask recovery");
            }
            busy.Clear();
            using (var keys = New(temp.FullName))
            {
                keys.Start();
                Require(live.SetEquals([legacy, alt2, new(2, '8')]), "Mask rebind lost after restart");
            }
            File.Delete(path);
            File.WriteAllText(path, JsonSerializer.Serialize(new { Study = VideoChord.Mask, Follow = alt2 }));
            using (var keys = New(temp.FullName))
            {
                keys.Start();
                Require(keys.Study == VideoChord.Mask && keys.Mask == VideoChord.AlternateMask && live.Count == 3,
                    "Legacy Alt+3 displaced");
            }
            File.Delete(path);
            foreach (var occupied in new[] { alt1, alt2 })
            {
                busy.Clear();
                busy.Add(occupied);
                using var keys = New();
                keys.Start();
                Require(live.SetEquals([ctrl1, ctrl2, VideoChord.Mask]) && keys.Study == ctrl1 && keys.Follow == ctrl2,
                    "Partial registration survived fallback");
            }
            busy.Add(ctrl2);
            using (var keys = New())
            {
                keys.Start();
                Require(live.SetEquals([VideoChord.Mask]) && keys.StudyError == 1409 && keys.FollowError == 1409,
                    "Double conflict retained a partial binding");
            }
            busy.Remove(ctrl2);
            var custom = new VideoChord(1, '4');
            using (var keys = New(temp.FullName))
            {
                keys.Start();
                keys.Change(VideoAction.Study, custom);
                Require(live.SetEquals([custom, ctrl2, VideoChord.Mask]), "Edited fallback lost active partner");
            }
            busy.Clear();
            using (var keys = New(temp.FullName))
            {
                keys.Start();
                Require(live.SetEquals([custom, ctrl2, VideoChord.Mask]), "Restart silently changed saved pair");
                keys.Change(VideoAction.Follow, new VideoChord(3, 'K'));
            }
            busy.Add(custom);
            using (var keys = New(temp.FullName))
            {
                keys.Start();
                Require(keys.Study == custom && keys.StudyError == 1409 && live.SetEquals([new VideoChord(3, 'K'), VideoChord.Mask]),
                    "Explicit shortcut overwritten on conflict");
            }
            busy.Clear();
            string invalid = Path.Combine(temp.FullName, "not-a-folder");
            File.WriteAllText(invalid, "test");
            using (var keys = New(invalid))
            {
                keys.Start();
                try { keys.Change(VideoAction.Study, custom); throw new InvalidOperationException("Save failure ignored"); }
                catch (StudyException) { }
                Require(live.SetEquals([alt1, alt2, VideoChord.Mask]), "Save failure lost old key or leaked tentative key");
            }
            Require(live.Count == 0, "Leaked bindings");
            Console.WriteLine("PASS single-hand pairs, either conflict, rollback, both unavailable, custom restart and failed persistence");
        }
        finally { temp.Delete(true); }
    }

    public static int Startup()
    {
        var start = Process.GetCurrentProcess().StartTime;
        var temp = Directory.CreateTempSubdirectory("LineLens-startup-");
        var app = new Application();
        var store = new SettingsStore(Path.Combine(temp.FullName, "test.dat"));
        store.Write(new([], null, LocalOnly: true));
        var main = new MainWindow(store, null, dataFolder: temp.FullName)
            { ShowActivated = false, ShowInTaskbar = false };
        main.ContentRendered += async (_, _) =>
        {
            await main.Dispatcher.InvokeAsync(() => Click(main.TryLine), DispatcherPriority.Input);
            Require(main.SourceLine.IsVisible && main.Result.Text == StudyLesson.Line && main.PreviewExample.IsVisible,
                "Local example not usable");
            Console.WriteLine($"Cold process to first rendered editor action: {(DateTime.Now - start).TotalMilliseconds:F1} ms");
            await main.Book.InitializeAsync();
            main.Close();
        };
        try { return app.Run(main); }
        finally { temp.Delete(true); }
    }

    public static async Task RunAsync(string? directory)
    {
        var folder = Directory.CreateTempSubdirectory("LineLens-viewing-");
        var bindings = new Dictionary<VideoChord, Action>();
        IDisposable Register(VideoChord chord, Action handler)
        {
            if (chord == new VideoChord(1, '9') || !bindings.TryAdd(chord, handler))
                throw new Win32Exception(1409);
            return new Lease(() => bindings.Remove(chord));
        }
        await using var mock = new MockTutor();
        await mock.StartAsync();
        mock.ContinueStream.TrySetResult();
        var video = new SampleWindow();
        video.Show();
        var target = Program.Target(video);
        VideoWindow? foreground = target;
        var main = new MainWindow(new SettingsStore(Path.Combine(folder.FullName, "test.dat")), () => foreground, mock.Address,
            _ => throw new Exception("Unexpected copy"), () => [target], folder.FullName, Register,
            UiCapture.Sample(video, folder.FullName));
        async Task Shot(Window window, string name)
        {
            await window.Dispatcher.InvokeAsync(window.UpdateLayout, DispatcherPriority.ApplicationIdle);
            if (directory != null) await Program.ScreenshotAsync(window, Path.Combine(directory, name + ".png"));
        }
        try
        {
            main.Show();
            await Until(() => main.ModelName.Text.Contains(ModelSettings.DefaultModel), "model discovery");
            await SetPermission(main, true);
            var keys = main.Bindings!;
            Require(keys.Study == new VideoChord(1, '1') && keys.Follow == new VideoChord(1, '2') &&
                bindings.Count == 3 && main.MaskHint.Text == "Alt+3" && main.ShortcutLabel.Text == "Alt+1" && main.FollowHint.Text == "Alt+2", "Default shortcuts");
            var study = new VideoChord(2, '1');
            var follow = new VideoChord(2, '2');
            Click(main.Settings);
            var dialog = main.Preferences!;
            dialog.Shortcuts.IsExpanded = true;
            await Until(() => dialog.ShortcutRows.Children.Count == 3, "shortcut picker");
            foreach (var chord in new[] { study, follow })
            {
                var row = (StackPanel)dialog.ShortcutRows.Children[chord == study ? 0 : 1];
                ((ComboBox)row.Children[1]).SelectedItem = "Ctrl";
                ((ComboBox)row.Children[2]).SelectedItem = chord.Key;
                Click((Button)row.Children[3]);
            }
            await Shot(main, "Shortcuts");
            main.WindowState = WindowState.Minimized;
            await Until(() => main.Standby is { IsVisible: true }, "standby in settings");
            Click(main.Standby!.Home);
            Require(main.Preferences == dialog && dialog.Shortcuts.IsExpanded, "Minimizing lost settings");
            main.WindowState = WindowState.Minimized;
            await Until(() => main.Standby.IsVisible, "standby before returning");
            Click(main.Standby.Expand);
            Require(main.Preferences == null && main.Page.IsVisible, "Expand did not return to reading");
            foreach (var conflict in new[] { follow, new VideoChord(1, '9') })
            {
                try { keys.Change(VideoAction.Study, conflict); throw new Exception("Conflict accepted"); }
                catch (StudyException) { }
            }
            Require(bindings.Count == 3 && bindings.ContainsKey(study) && bindings.ContainsKey(follow) &&
                main.ShortcutLabel.Text == "Ctrl+1" && main.FollowHint.Text == "Ctrl+2", "Conflict lost old shortcuts");
            main.WindowState = WindowState.Minimized;
            await Until(() => main.Standby is { IsVisible: true }, "standby");
            var bar = main.Standby!;
            CheckStandbyActivation(bar);
            bar.Left = SystemParameters.WorkArea.Left + 100;
            bar.Top = SystemParameters.WorkArea.Top + 100;
            await Shot(bar, "Standby");
            Press(bar.Mask, true);
            await Shot(bar, "standby-pressed");
            Press(bar.Mask, false);
            Require(main.Follow.MaskTarget == target && !main.Follow.Live &&
                bar.Mask.Content.ToString()!.Contains("Alt+3") && bar.Mask.Foreground == bar.FindResource("Mint"),
                "Standby mask did not use foreground or highlight active key");
            await Shot(bar, "standby-on");
            bindings[VideoChord.Mask]();
            Require(main.Follow.MaskTarget == null && bar.Mask.Foreground == bar.FindResource("Ink"), "Shortcut failed to clear mask");
            Click(bar.MaskOptions);
            var menu = bar.MaskOptions.ContextMenu;
            Require(menu.Items.OfType<MenuItem>().Any(item => Equals(item.Header, "框选固定区域…")), "Missing fixed region");
            menu.IsOpen = false;
            main.Follow.SetMask(target, true, new Rect(.2, .75, .6, .08));
            await Shot(bar, "standby-fixed");
            Click(bar.MaskOptions);
            menu = bar.MaskOptions.ContextMenu;
            Require(menu.Items.OfType<MenuItem>().Any(item => item.IsChecked && Equals(item.Header, "重新框选固定区域…")),
                "Missing reselect option");
            menu.IsOpen = false;
            Click(bar.Mask);
            bindings[VideoChord.Mask]();
            Require(main.Follow.ManualBox != null && bar.Mask.Foreground == bar.FindResource("Mint"), "Fixed shortcut restoration");
            main.Follow.StopMask("模拟捕获权限丢失");
            Require(bar.Mask.Foreground == bar.FindResource("Ink") && bar.MaskOptions.Foreground == bar.FindResource("Secondary"),
                "Error left a stale active indicator");
            foreground = null;
            foreach (var action in new Action[] { () => Click(bar.Study), () => Click(bar.Follow), () => Click(bar.Mask),
                         bindings[study], bindings[follow], bindings[VideoChord.Mask] })
            {
                action();
                Require(bar.IsVisible && main.WindowState == WindowState.Minimized &&
                    main.Reading == null && !main.Follow.Live, "Missing foreground restored home or reused a video");
            }
            foreground = target;
            string sample = video.Captions.Text;
            int requests = mock.Requests.Count;
            video.Captions.Text = "";
            video.UpdateLayout();
            Click(bar.Study);
            await Until(() => main.Reading is { } empty && empty.Activity.Text.Contains("未找到英文字幕") &&
                !empty.Cancel.IsVisible, "blank frame");
            await Shot(main.Reading!, "reading-empty");
            var failed = main.Reading!;
            Console.WriteLine($"Empty: {failed.Height} DIP, active={failed.IsActive}");
            Require(mock.Requests.Count == requests && main.Follow.History.Lines.Count == 0 &&
                failed.Height < 160 && failed.Paste.IsVisible && failed.Dismiss.IsVisible &&
                !failed.Original.IsVisible, "Blank frame changed history, sent to model or left a full card");
            video.Captions.Text = sample;
            video.UpdateLayout();
            bindings[study]();
            await Until(() => main.Reading != null && main.CopyNotes.IsEnabled, "study from standby");
            await Shot(main.Reading!, "reading-recovered");
            Console.WriteLine($"Recovered: {failed.Height} DIP, active={failed.IsActive}");
            Require(main.Reading == failed && !failed.Paste.IsVisible && failed.Height >= 260, "Card did not recover");
            Require(!bar.IsVisible && Math.Abs(bar.Left - main.Reading!.Left) <= 1 &&
                Math.Abs(bar.Top - main.Reading.Top) <= 1, "Standby lost its position");
            main.HandleShortcut(Key.Escape, ModifierKeys.None);
            Require(bar.IsVisible && main.Reading == null, "Esc did not restore standby");
            foreground = null;
            Click(bar.Follow);
            Require(bar.IsVisible && !main.Follow.Live, "Follow reused the previous reading target");
            foreground = target;
            Click(bar.Dismiss);
            bindings[study]();
            await Until(() => main.Reading != null && main.CopyNotes.IsEnabled, "hidden study");
            main.HandleShortcut(Key.Escape, ModifierKeys.None);
            Require(!bar.IsVisible && main.Reading == null, "Hidden standby resurfaced");
            main.WindowState = WindowState.Normal;
            main.WindowState = WindowState.Minimized;
            await Until(() => bar.IsVisible, "minimize restores standby");
            CheckStandbyActivation(bar);
            Click(bar.Follow);
            await Until(() => main.Follow.History.Current != null, "local follow");
            var panel = main.FollowPanel!;
            await Until(() => mock.Batches.Count == 1 && !main.Follow.Learning.Busy, "standby default extraction");
            Require(!bar.IsVisible && main.Follow.Learning.Enabled && panel.OptIn.IsChecked == true,
                "Standby did not apply the default preference");
            await Shot(panel, "Follow");
            Click(panel.LiveCard);
            await Until(() => main.Reading != null && main.CopyNotes.IsEnabled, "direct caption study");
            main.HandleShortcut(Key.Escape, ModifierKeys.None);
            Require(panel.IsVisible && !bar.IsVisible && main.Reading == null, "Esc must leave only follow");
            bindings[follow]();
            Require(!main.Follow.Live && !bar.IsVisible && panel.ReviewPane.IsVisible, "Stop must show only the learning review");
            Click(panel.Expand);
            Require(panel.HistoryList.IsVisible && !bar.IsVisible, "History and standby overlap");
            panel.Close();
            Require(bar.IsVisible && mock.Batches.Count == 1 && main.Follow.Extraction.Enabled,
                "Closing last panel lost standby, resent a caption or changed the preference");
            Click(bar.Home);
            Require(!bar.IsVisible && main.WindowState == WindowState.Normal, "Home did not hide standby");
            Click(main.OpenBook);
            var notebook = main.OwnedWindows.OfType<NotebookWindow>().Single();
            notebook.Query.Text = "day";
            notebook.WindowState = WindowState.Minimized;
            await Until(() => bar.IsVisible, "notebook to standby");
            Click(bar.Home);
            await Until(() => notebook.IsVisible && notebook.WindowState == WindowState.Normal && !bar.IsVisible, "resume notebook");
            notebook.WindowState = WindowState.Minimized;
            await Until(() => bar.IsVisible, "notebook to standby again");
            Click(bar.Expand);
            Require(!bar.IsVisible && main.WindowState == WindowState.Normal && !notebook.IsVisible, "Expand did not return home");
            Click(main.OpenBook);
            Require(notebook.IsVisible && notebook.Query.Text == "day", "Expanding destroyed notebook state");
            notebook.Close();
            main.Close();
            Require(bindings.Count == 0, "Leaked shortcut handler");
            await SharedScene();
            await WebScene(false);
            if (Windows.Media.Ocr.OcrEngine.IsLanguageSupported(new Windows.Globalization.Language("en-US")) &&
                Windows.Media.Ocr.OcrEngine.IsLanguageSupported(new Windows.Globalization.Language("zh-Hans-CN")))
                await WebScene(true);
            else Console.WriteLine("SKIP system bilingual replay: requires en-US and zh-Hans-CN OCR");
            using var reopened = new VideoBindings(folder.FullName, Register, () => { }, () => { }, () => { });
            reopened.Start();
            Require(reopened.Study == study && reopened.Follow == follow, "Bindings not persisted");
            Console.WriteLine("PASS simulated hotkey conflicts, standby position, notebook resume vs home, hidden state, follow and history");
        }
        finally
        {
            if (main.IsLoaded) main.Close();
            await main.Follow.Completion;
            video.Close();
            folder.Delete(true);
        }

        async Task WebScene(bool system)
        {
            bool blank = false;
            int observed = 0;
            var session = new FollowSession(async (_, token) =>
            {
                var text = await OcrCheck.StageAsync(system, blank, below: true, token);
                observed++;
                return text;
            },
                folder.FullName) { UseSystemOcr = system };
            var reader = new MainWindow(new SettingsStore(Path.Combine(folder.FullName, "test.dat")), () => target,
                mock.Address, availableWindows: () => [target], dataFolder: folder.FullName, register: Register, follow: session);
            mock.StudyReply = (_, _) => Task.FromResult("你应该在搭末班车之前告诉我们。\n词汇｜train｜火车\n本句用法｜这里指末班车。");
            mock.Extract = (_, _) => Task.FromResult("[]");
            int studies = mock.Requests.Count, batches = mock.Batches.Count;
            try
            {
                reader.Show();
                await reader.Book.InitializeAsync();
                var keys = reader.Bindings!;
                bindings[keys.Mask]();
                await Until(() => observed >= 2, "standalone web frames");
                bindings[keys.Mask]();
                await session.Completion;
                Require(!session.Live && session.History.Lines.Count == 0 && mock.Requests.Count == studies &&
                    mock.Batches.Count == batches, "Standalone mask produced history or model requests");
                blank = true;
                bindings[keys.Follow]();
                await Until(() => session.Status == "等待英文字幕…", "empty web page in follow");
                bindings[keys.Study]();
                await Until(() => reader.Reading?.Paste.IsVisible == true, "empty web shortcut");
                Require(session.History.Lines.Count == 0 && mock.Requests.Count == studies &&
                    mock.Batches.Count == batches, "Web page chrome reached study or extraction");
                blank = false;
                bindings[keys.Study]();
                await Until(() => reader.CopyNotes.IsEnabled && mock.Batches.Count > batches &&
                    !session.Learning.Busy, "web study and extraction");
                Require(mock.Requests.Last().Line == OcrCheck.StageLine &&
                    mock.Batches.Last().SequenceEqual([OcrCheck.StageLine]), "Stage line lost its ending");
                reader.HandleShortcut(Key.Escape, ModifierKeys.None);
                blank = true;
                await Until(() => session.History.Current == null && session.Status == "等待英文字幕…", "web blank gap");
                var caption = session.History.Lines.Single();
                Require(caption.Text == OcrCheck.StageLine && mock.Batches.Count == batches + 1 &&
                    mock.Requests.Count == studies + 1, "Blank gap or repeated frames produced an extra request");
                var panel = reader.FollowPanel!;
                if (!panel.HistoryList.IsVisible) Click(panel.Expand);
                Click(FollowCheck.HistoryButton(panel, caption));
                await Until(() => reader.Reading?.Copy.IsVisible == true, "web history reading");
                Require(reader.Result.Text == OcrCheck.StageLine && mock.Requests.Last().Previous == "" &&
                    mock.Requests.Count == studies + 1 && mock.Batches.Count == batches + 1,
                    "History used the blank frame or unrelated context");
                Console.WriteLine($"PASS web system={system}: single history and extraction, blank +0, " +
                    $"study requests including history={mock.Requests.Count - studies}");
            }
            finally
            {
                reader.Close();
                await session.Completion;
            }
        }

        async Task SharedScene()
        {
            var scene = ReferenceScene.Load();
            bool paused = true;
            var session = new FollowSession(async (_, token) =>
            {
                if (!paused) await Task.Delay(Timeout.Infinite, token);
                return scene.Line;
            }, folder.FullName);
            var main = new MainWindow(new SettingsStore(Path.Combine(folder.FullName, "test.dat")), () => target, mock.Address,
                _ => throw new InvalidOperationException("Unexpected copy"), () => [target], folder.FullName, Register, session);
            var rows = scene.History.Append([scene.Line, scene.Phrase, scene.Meaning]).ToArray();
            // The Windows caption stream splits the two sentences of the final frame.
            var split = scene.Line.Split(". ");
            string current = split[1];
            string previous = string.Join("\n", scene.History.Select(row => row[0]).Append(split[0] + "."));
            mock.Extract = (batch, _) => Task.FromResult(JsonSerializer.Serialize(batch.Select((text, index) =>
            {
                var row = rows.Single(r => r[0].Contains(text, StringComparison.Ordinal));
                return new { index, kind = "短语", quote = text.Contains(row[1]) ? row[1] : "", meaning = row[2] };
            }).Where(item => item.quote.Length != 0)));
            mock.StudyReply = (input, _) => Task.FromResult(input.Focus != "" ? scene.Entry :
                input.Line == scene.Line ? scene.Answer :
                input.Line == current ? scene.Answer[(scene.Translation.IndexOf('。') + 1)..] :
                    "这件事可以等到明天吗？\n词汇｜wait｜等候\n本句用法｜说话人希望推迟任务。");
            int Panels() => Application.Current.Windows.Cast<Window>().Count(w =>
                w.IsVisible && w is ReadingWindow or FollowWindow or StandbyWindow);
            try
            {
                main.Show();
                await main.Book.InitializeAsync();
                main.OnShortcut(() => target);
                await Until(() => main.CopyNotes.IsEnabled, "paused shared line");
                var pausedCard = main.Reading!;
                await Shot(pausedCard, "reference-reading");
                CardUiCheck.ClickWord(pausedCard.Explanation.Heading, scene.Word);
                await Until(() => main.CopyNotes.IsEnabled && pausedCard.Back.IsVisible, "paused direct lookup");
                await Shot(pausedCard, "reference-lookup");
                var sample = Application.Current.Windows.OfType<SampleWindow>().Single();
                bool hadFocus = pausedCard.IsActive;
                bool ownedForeground = VideoWindow.GetForegroundWindow() == new System.Windows.Interop.WindowInteropHelper(pausedCard).Handle;
                main.HandleShortcut(Key.Escape, ModifierKeys.None);
                Require(main.Standby?.IsVisible == true && Panels() == 1, "Direct hotkey Escape did not restore standby");
                await main.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                if (hadFocus) await Until(() => sample.IsActive, "Esc activation of owned sample");
                if (ownedForeground) await Until(() => VideoWindow.GetForegroundWindow() == target.Handle, "Esc foreground return");
                Console.WriteLine($"Owned desktop focus: reading active={hadFocus}, foreground={ownedForeground}; " +
                    $"sample active={sample.IsActive}, foreground={VideoWindow.GetForegroundWindow() == target.Handle}");
                paused = false;
                main.OnFollowShortcut(target);
                var panel = main.FollowPanel!;
                foreach (var row in rows)
                {
                    session.RecordStudy(target, row[0]);
                    await session.Learning.Completion.WaitAsync(TimeSpan.FromSeconds(3));
                }
                Require(session.Learning.Review.Count == 3 && panel.HistoryList.Items.Count == 4 &&
                    panel.HistoryList.Items[0] == session.History.Lines[3] && session.History.Current?.Text == current,
                    $"Shared scene: review={session.Learning.Review.Count}, used={session.Learning.Used}, " +
                    $"error={session.Learning.Error}, history={string.Join(" / ", session.History.Lines.Select(c => c.Text))}");
                Click(panel.Expand);
                await Shot(panel, "current");
                Press(panel.MaskToggle, true);
                await Shot(panel, "follow-pressed");
                Press(panel.MaskToggle, false);
                Require(panel.MaskToggle.Content.ToString() == "自动遮挡" && panel.MaskToggle.Foreground == panel.FindResource("Mint"),
                    "Missing automatic mask state");
                await Shot(panel, "follow-mask");
                session.SetMask(target, false, new Rect(.2, .75, .6, .08));
                await Shot(panel, "follow-fixed");
                Click(panel.MaskToggle);
                Require(panel.MaskToggle.Foreground == panel.FindResource("Secondary"), "Mask highlight survived stop");
                Click(panel.Expand);
                await Shot(panel, "history");
                panel.Width = panel.MinWidth;
                await Shot(panel, "history-narrow");
                panel.Width = 376;
                Click(FollowCheck.HistoryButton(panel, session.History.Lines[2]));
                await Until(() => main.CopyNotes.IsEnabled, "study history");
                Require(Panels() == 2 && mock.Requests.Last().Line == rows[2][0] &&
                    mock.Requests.Last().Previous == rows[0][0] + "\n" + rows[1][0], "History included later captions");
                await Shot(main.Reading!, "history-reading");
                main.HandleShortcut(Key.Escape, ModifierKeys.None);
                Require(Panels() == 1 && panel.IsVisible, "History Escape left a second panel");
                Click(panel.LiveCard);
                await Until(() => main.CopyNotes.IsEnabled, "study latest");
                var card = main.Reading!;
                var view = card.Explanation;
                await Shot(card, "reading");
                Require(Panels() == 2 && !new Rect(card.Left, card.Top, card.ActualWidth, card.ActualHeight)
                    .IntersectsWith(new Rect(panel.Left, panel.Top, panel.ActualWidth, panel.ActualHeight)) &&
                    view.SourceLine.Text == current && scene.Translation.EndsWith(view.Translation.Text), "Overlap or lost source");
                int requests = mock.Requests.Count;
                CardUiCheck.ClickWord(view.Heading, scene.Word);
                await Until(() => main.CopyNotes.IsEnabled && view.ParentRow.IsVisible, "compact word");
                Require(mock.Requests.Last().Expression == scene.Phrase && mock.Requests.Last().Previous == previous, "Wrong phrase or context");
                await Shot(card, "word-lookup");
                CheckHeadingActions(view.ParentHeading, view.ParentVoice, view.ParentStar);
                Require(view.PhraseVoice.Children.Count == 0 && view.WordVoices.Children.Count == 2 &&
                    view.Star.IsVisible, "Word actions replaced the accent row");
                Click(view.ParentStar);
                await Until(() => main.Book.Entries.Count == 1, "parent star");
                Click(card.Back);
                CardUiCheck.ClickWord(view.SourceLine, scene.Word);
                Click(card.Back);
                Require(view.Heading.Text == scene.Phrase && Equals(view.Star.Content, "★") &&
                    mock.Requests.Count == requests + 1, "Return or source click reissued a request");
                await Shot(card, "reading-saved");
                CheckHeadingActions(view.Heading, view.PhraseVoice, view.Star);
                if (directory != null) await UiCapture.Playback(panel, card, directory);
                panel.Left = card.Left;
                panel.Top = card.Top;
                await Until(() => !new Rect(card.Left, card.Top, card.ActualWidth, card.ActualHeight)
                    .IntersectsWith(new Rect(panel.Left, panel.Top, panel.ActualWidth, panel.ActualHeight)), "moved follow panel avoidance");
                Click(card.More);
                main.HandleShortcut(Key.Escape, ModifierKeys.None);
                Require(Panels() == 2 && !card.More.ContextMenu.IsOpen, "First Escape did not close only the menu");
                main.HandleShortcut(Key.Escape, ModifierKeys.None);
                Require(Panels() == 1 && panel.IsVisible, "Escape did not return to follow");
                await Shot(panel, "after-escape");
                Click(panel.Stop);
                await Until(() => !session.Live && panel.ReviewPane.IsVisible && panel.Stop.IsVisible, "stopped review");
                await Shot(panel, "summary");
                var saved = LearningUiCheck.Descendants(panel.ReviewList).OfType<BookmarkButton>()
                    .Single(b => b.DataContext is ReviewItem item && item.Source == current);
                Require(Equals(saved.Content, "★") && Panels() == 1, "Review lost the saved expression");
                var other = LearningUiCheck.Descendants(panel.ReviewList).OfType<BookmarkButton>()
                    .Single(b => b.DataContext is ReviewItem item && item.Source == rows[1][0]);
                Click(other);
                await Until(() => main.Book.Entries.Count == 2, "star from review");
                Click(other);
                await Until(() => main.Book.Entries.Count == 1, "unstar from review");
                Click(panel.Stop);
                await Until(() => Panels() == 1 && main.Standby?.IsVisible == true, "last panel restores standby");
                Click(main.Standby!.Expand);
                Click(main.OpenBook);
                var notebook = main.OwnedWindows.OfType<NotebookWindow>().Single();
                Require(notebook.Items.Items.Cast<NotebookEntry>().Single() is { } item && item.Expression == scene.Phrase &&
                    item.Sentence == current && item.Sections.Count == 3 && !item.Pending &&
                    mock.Requests.Count == requests + 1, "Wrong notebook source or refetch");
                await Shot(notebook, "notebook");
                Console.WriteLine("PASS fixed scene, history context, two disjoint panels, source/phrase cache, menu-first Esc, review and notebook");
            }
            finally
            {
                main.Close();
                await session.Completion;
            }
        }
    }
}
