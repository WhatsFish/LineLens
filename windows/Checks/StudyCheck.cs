using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using LineLens;

internal static class StudyCheck
{
    private static ModelSettings Service(string address, string key, bool chat = true, Provider provider = Provider.Custom) =>
        new() { Provider = provider, Address = address, Model = "local-mock", Key = key, Chat = chat, AllowText = true };

    internal static void Require(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException(reason);
    }

    public static void CheckAddresses()
    {
        var key = Guid.NewGuid().ToString("N");
        Require(Service(ModelSettings.DefaultAddress(Provider.OpenAI), key, false, Provider.OpenAI).Endpoint().AbsoluteUri
            == "https://api.openai.com/v1/responses", "OpenAI endpoint");
        Require(Service(ModelSettings.DefaultAddress(Provider.DeepSeek), key, true, Provider.DeepSeek).Endpoint().AbsoluteUri
            == "https://api.deepseek.com/chat/completions", "DeepSeek endpoint");
        Require(Service("http://localhost:8920/v1/", "").Endpoint().AbsolutePath == "/v1/chat/completions", "Loopback endpoint");
        try
        {
            ModelSettings.Magpie(address: "https://example.org/v1").ModelsEndpoint();
            throw new InvalidOperationException("Magpie accepted a remote address.");
        }
        catch (StudyException) { }
        foreach (var address in new[] { "http://example.org", "https://example.org?x=1", "https://user@example.org", "https://example.org/#bad" })
        {
            try { Service(address, "").Endpoint(); }
            catch (StudyException) { continue; }
            throw new InvalidOperationException("Accepted invalid address.");
        }
        foreach (var preset in ModelPreset.All)
        {
            var settings = new ModelSettings { Provider = Provider.Catalog, PresetId = preset.Id,
                Address = preset.Address, Key = preset.Local ? "" : key, Chat = preset.Protocol == "chat",
                Model = preset.Local ? "fixture" : preset.Models.First() };
            Require(settings.Endpoint().AbsoluteUri == preset.Address + (settings.Chat ? "/chat/completions" : "/responses"), preset.Id);
        }
        Console.WriteLine("PASS offline: model routes and address policy");
    }

    public static async Task CheckDiscoveryAsync()
    {
        var store = new SettingsStore(Path.Combine(Path.GetTempPath(), $"LineLens-{Guid.NewGuid():N}.dat"));
        var main = new MainWindow(store, null, ModelSettings.MagpieAddress)
            { ShowInTaskbar = false, ShowActivated = false, Opacity = 0, IsEnabled = false };
        try
        {
            main.Show();
            await Until(() => !main.ModelName.Text.StartsWith("正在"), "Magpie discovery");
            Require(!main.ConnectionError.IsVisible, main.ConnectionError.Text);
            Console.WriteLine($"PASS application discovery (GET only): {main.ModelName.Text}");
        }
        finally { main.Close(); }
    }

    public static async Task CheckMagpieAsync(string? directory)
    {
        await using var mock = new MockTutor();
        await mock.StartAsync();
        var folder = Directory.CreateTempSubdirectory("LineLens-Magpie-");
        var path = Path.Combine(folder.FullName, "test.dat");
        var store = new SettingsStore(path);
        var main = new MainWindow(store, null, mock.Address, dataFolder: folder.FullName,
            follow: UiCapture.Sample(() => Application.Current.Windows.OfType<SampleWindow>().Single(), folder.FullName));
        try
        {
            main.Show();
            await Until(() => main.ModelName.Text.Contains(ModelSettings.DefaultModel), "automatic model");
            Require(mock.CatalogRequests == 1 && !File.Exists(path), "Auto discovery must not change settings.");
            await SetPermission(main, true);
            Require(main.Result.Text == Tutor.Sample && main.Answer.Translation.Text == "我喜欢温咖啡。" &&
                mock.Validations == 1, "First lesson was not reused");
            main.Result.Clear();
            main.ShowStudyShortcut(VideoChord.AlternateStudy);
            main.ShowFollowShortcut(VideoChord.AlternateFollow);
            Require(main.Guide.IsVisible && main.Placeholder.Text.Contains("Ctrl+1") && main.FollowHint.Text == "Ctrl+2" &&
                main.StudyKey.IsVisible && main.FollowKey.IsVisible && main.TryLine.IsVisible &&
                !main.Study.IsEnabled && !main.Lookup.IsVisible && !main.CopyNotes.IsVisible &&
                !main.History.IsVisible && main.FollowToggle.IsEnabled, "Unexpected empty home actions");
            async Task InspectHome(string name)
            {
                var initial = main.RenderSize;
                double width = main.Width, height = main.Height;
                foreach (bool compact in new[] { false, true })
                {
                    if (compact)
                    {
                        main.Width = main.MinWidth;
                        main.Height = main.MinHeight;
                    }
                    await main.Dispatcher.InvokeAsync(main.UpdateLayout, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                    Require(main.Page.ScrollableWidth == 0 && (main.SourceLine.IsVisible || main.Result.ActualHeight >= 40) &&
                        main.FollowToggle.ActualWidth >= 65 && main.Settings.ActualWidth >= 65 &&
                        main.Settings.TranslatePoint(new Point(main.Settings.ActualWidth, 0), main).X < main.ActualWidth &&
                        (!main.Guide.IsVisible || main.Page.ScrollableHeight == 0), $"Clipped home: {name} {main.Width}");
                    if (directory != null)
                        await Program.ScreenshotAsync(main, Path.Combine(directory, name + (compact ? "-small.png" : ".png")));
                }
                main.Width = width;
                main.Height = height;
                await Until(() => main.RenderSize == initial, "restore after resize");
            }
            await InspectHome("Home");
            Click(main.TryLine);
            Require(main.Study.IsEnabled && main.Lookup.IsVisible && !main.TryLine.IsVisible &&
                !main.Placeholder.IsVisible && mock.Lines.IsEmpty, "Example must fill the editor without sending");
            await InspectHome("Input");
            Click(main.SourceButton);
            Require(main.SourceButton.ContextMenu.IsOpen && !main.Capture.IsVisible && main.Sample.IsEnabled,
                "Local menu must not offer capture without a source");
            main.HandleShortcut(Key.Escape, ModifierKeys.None);
            Require(main.WindowState == WindowState.Normal && !main.SourceButton.ContextMenu.IsOpen, "Local menu Esc");
            Click(main.Sample);
            await Task.Delay(400);
            await main.ReadCaptionAsync();
            Require(mock.Lines.IsEmpty && main.Result.Text == "We decided to call it a day.", "Local OCR isolation");
            Click(main.Study);
            await Until(() => Answer(main).Contains("正在模拟"), "first stream delta");
            Require(main.Stop.IsVisible && main.Result.IsReadOnly && !main.Actions.IsVisible &&
                !main.CopyNotes.IsVisible && main.ModelButton.IsEnabled && main.Settings.IsEnabled &&
                !main.Guide.IsVisible, "Busy home exposes duplicate actions");
            await InspectHome("Busy");
            mock.ContinueStream.TrySetResult();
            await Until(() => main.Status.Text.StartsWith("精读完成"), "stream completion");
            await InspectHome("Sentence");
            Require(HasPhrase(main) && !Answer(main).Contains("正在模拟") && !main.Study.IsVisible &&
                main.CopyNotes.IsVisible && main.Lookup.IsVisible, "Final answer replacement");
            main.HandleShortcut(Key.Enter, ModifierKeys.Control);
            Require(main.CopyNotes.IsVisible && mock.Lines.Count == 1, "Hidden action resubmitted a completed study");
            await WordCheck.ChooseAsync(main, "call");
            await Until(() => main.Back.IsVisible && main.CopyNotes.IsVisible, "home word with saved sentence");
            Click(main.Back);
            Require(HasPhrase(main) && mock.Lines.Count == 1 && mock.Lookups.Count == 1 && !main.Back.IsVisible,
                "Returning to a sentence must not send another request");
            Submit(main, "Delayed.");
            await Until(() => Answer(main).Contains("正在模拟"), "in-flight stream");
            Click(main.Stop);
            Submit(main, "JSON.");
            await Until(() => Answer(main).Contains("模拟译文：JSON."), "Magpie JSON fallback");
            await mock.Aborted.Task.WaitAsync(TimeSpan.FromSeconds(3));
            await Task.Delay(800);
            Require(Answer(main).Contains("模拟译文：JSON."), "Cancelled stream overwrote a new result");
            foreach (var (line, error) in new[] { ("Truncated.", "中断"), ("Failed.", "未完成") })
            {
                Submit(main, line);
                await Until(() => main.Status.Text.Contains(error), line);
                Require(!Answer(main).Contains("正在模拟") && main.Feedback.IsVisible && main.Study.IsVisible &&
                    !main.CopyNotes.IsVisible && main.Guide.IsVisible, "Stale stream preview");
            }
            await InspectHome("Failure");
            Console.WriteLine("PASS Magpie discovery -> local capture -> Responses SSE delta and completion; cancel, JSON, failure and truncation");

            var dialog = new SettingsPage(store, ModelSettings.Magpie(address: mock.Address + "/gated"));
            Click(dialog.Refresh);
            await Until(() => dialog.Error.Text.Contains("API Key"), "gated catalog");
            dialog.Secret.Password = mock.Key;
            Click(dialog.Refresh);
            await Until(() => dialog.Models.Length == 2, "authenticated model refresh");
            Require(dialog.Model.Text == ModelSettings.DefaultModel, "Default model missing");
            dialog.Model.SelectedItem = "another";
            Require(dialog.Model.Text == "another", "Model choice");
            dialog.Address.Text = mock.Address + "/fallback";
            Require(dialog.Secret.Password.Length == 0 && dialog.Models.Length == 0, "Credential or catalog transferred");
            dialog.Model.Text = "";
            Click(dialog.Refresh);
            await Until(() => dialog.Model.Text == "copilot/gpt-text", "text fallback");
            dialog.Model.Text = "manual";
            Click(dialog.Refresh);
            await Until(() => dialog.Refresh.IsEnabled, "manual ID refresh");
            Require(dialog.Model.Text == "manual", "Refresh changed manual model");
            dialog.Dispose();
            store.Save(null);
            foreach (var (suffix, error) in new[] { ("empty", "没有可用"), ("denied", "API Key"), ("redirect", "重定向") })
            {
                var failed = new MainWindow(store, null, mock.Address + "/" + suffix);
                failed.Show();
                await Until(() => failed.ConnectionError.Text.Contains(error), "catalog " + suffix);
                Require(failed.Sample.IsEnabled, "Failed discovery blocked local input.");
                failed.Close();
            }
            int before = mock.CatalogRequests;
            store.Save(Service(mock.Address, mock.Key));
            var existing = new MainWindow(store, null, mock.Address);
            existing.Show();
            await Task.Delay(300);
            Require(existing.ModelName.Text.Contains("local-mock") && store.Load()?.Key == mock.Key
                && mock.CatalogRequests == before, "Existing provider or key changed by discovery");
            existing.Close();
            string longModel = "local-" + new string('m', 150);
            store.Save(ModelSettings.Magpie(longModel, mock.Address));
            var narrow = new MainWindow(store, null, mock.Address);
            narrow.Width = narrow.MinWidth;
            narrow.Height = narrow.MinHeight;
            narrow.ShowStudyShortcut(VideoChord.Study);
            narrow.ShowFollowShortcut(VideoChord.Follow);
            narrow.Show();
            await narrow.Dispatcher.InvokeAsync(narrow.UpdateLayout, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Require(narrow.ModelButton.ToolTip.ToString()!.Contains(longModel) &&
                narrow.ModelName.ActualWidth > 100 && narrow.ModelName.ActualWidth < narrow.Page.ViewportWidth - 100 &&
                narrow.Placeholder.Text.Contains("Alt+1") && narrow.FollowHint.Text == "Alt+2" &&
                narrow.Page.ScrollableWidth == 0 && narrow.Page.ScrollableHeight == 0, "Long model squeezed the guide");
            if (directory != null) await Program.ScreenshotAsync(narrow, Path.Combine(directory, "Narrow.png"));
            narrow.Close();
            Console.WriteLine("PASS model list refresh, optional key, choose/manual, fallback, empty, 401, no redirect, saved service precedence");
        }
        finally
        {
            main.Close();
            folder.Delete(recursive: true);
        }
    }

    public static async Task RunAsync(string? screenshot)
    {
        await using var mock = new MockTutor();
        await mock.StartAsync();
        var folder = Directory.CreateTempSubdirectory("LineLens-Study-");
        var path = Path.Combine(folder.FullName, "test.dat");
        var store = new SettingsStore(path);
        using var source = new Process { StartInfo = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "Checks.exe"), "--source")
            { UseShellExecute = false, CreateNoWindow = true } };
        nint fixture = 0;
        VideoWindow? TestWindow()
        {
            if (fixture == 0 || VideoWindow.GetForegroundWindow() != fixture) return null;
            var actual = VideoWindow.Foreground();
            return actual?.Handle == fixture && actual.ProcessId == source.Id ? actual : null;
        }
        var main = new MainWindow(store, TestWindow);
        bool started = false;
        try
        {
            main.Show();
            bool alternate = main.Bindings!.Study == VideoChord.AlternateStudy;
            Require(main.ShortcutError.Visibility == Visibility.Collapsed, "Both default pairs unavailable");
            var second = new MainWindow(store, () => null);
            second.Show();
            Require(second.Bindings!.Study == VideoChord.AlternateStudy || second.ShortcutError.IsVisible, "No fallback on hotkey conflict");
            var conflict = new MainWindow(store, () => null);
            conflict.Show();
            conflict.Result.Text = "Manual input.";
            Require(conflict.ShortcutError.IsVisible && conflict.Study.IsEnabled, "Manual entry after two conflicts");
            conflict.Close();
            second.Close();
            main.Activate();
            started = source.Start();
            Require(started, "Cannot start fixture.");
            await Until(() => { source.Refresh(); return source.MainWindowHandle != 0; }, "fixture startup");
            fixture = source.MainWindowHandle;
            var target = VideoWindow.Describe(fixture);
            Require(target != null && target.ProcessId == source.Id, "Unexpected source process.");
            var panel = Program.Target(main);
            await Task.Delay(400);
            await HotkeyAsync(target!, alternate);
            await Until(() => main.Reading?.Explanation.OfflineHint.IsVisible == true && main.Result.Text.Length > 0, "unconfigured OCR");
            Require(mock.Lines.IsEmpty && main.Result.Text == "We decided to call it a day.", "Unconfigured study");
            Click(main.Reading!.Full);
            await Configure(main, mock);
            Require(store.Load()?.Key == mock.Key && File.ReadAllBytes(path).AsSpan().IndexOf(Encoding.UTF8.GetBytes(mock.Key)) < 0,
                "DPAPI round-trip or key protection failed.");
            var draft = new SettingsPage(store, store.Load());
            draft.Address.Text = mock.Address + "/changed";
            Require(draft.Secret.Password.Length == 0, "A different endpoint must not inherit the API key.");
            draft.Dispose();
            await main.ReadCaptionAsync();
            Require(mock.Lines.IsEmpty, "Local OCR or settings unexpectedly contacted the model.");
            Console.WriteLine("PASS conflict, unconfigured OCR, settings, DPAPI and local-only capture");

            await HotkeyAsync(target!, alternate);
            await Until(() => main.Status.Text.StartsWith("精读完成"), "hotkey study");
            Require(mock.Lines.SequenceEqual(["We decided to call it a day."]) && HasPhrase(main),
                "Hotkey did not send exactly the OCR caption and render its study.");
            Require(VideoWindow.Foreground() == null, "The app must not target itself.");
            Press(Program.Target(main.Reading!).Handle, 0x1B);
            await Until(() => main.WindowState == WindowState.Minimized && VideoWindow.GetForegroundWindow() == target!.Handle, "Esc return");
            Console.WriteLine($"PASS {main.ShortcutLabel.Text} -> foreground WGC -> OCR -> loopback Chat -> Chinese study -> Esc");

            main.WindowState = WindowState.Normal;
            main.Activate();
            Submit(main, "Wait.");
            await Until(() => mock.Lines.Contains("Wait."), "slow request");
            Click(main.Stop);
            Require(main.Status.Text.Contains("取消"), "Cancel not shown.");
            Submit(main, "Let's try \"again\".");
            await Until(() => Answer(main).Contains("Let's try \"again\"."), "corrected caption");
            await mock.Aborted.Task.WaitAsync(TimeSpan.FromSeconds(3));
            await Task.Delay(700);
            Require(!Answer(main).Contains("Wait.") && main.Status.Text.StartsWith("精读完成"), "Stale response");
            foreach (var (line, error) in new[] { ("Denied.", "API Key"), ("Quota.", "额度"), ("Redirect.", "重定向"), ("Broken.", "格式异常") })
            {
                Submit(main, line);
                await Until(() => main.Status.Text.Contains(error), line);
                Require(main.Result.Text == line && main.Study.IsEnabled, "Original sentence unavailable after error.");
            }
            Require(await Tutor.ExplainAsync(Service(mock.Address, mock.Key, false), "Test.", default) == "模拟译文：Test.",
                "Responses protocol");
            Submit(main, "Wait.");
            await Until(() => mock.Lines.Count(line => line == "Wait.") == 2, "pending request before Esc");
            Press(panel.Handle, 0x1B);
            await Until(() => main.WindowState == WindowState.Minimized, "Esc during request");
            await Task.Delay(700);
            Require(main.Status.Text.Contains("取消") && !Answer(main).Contains("Wait."), "Esc did not invalidate the request.");
            Console.WriteLine("PASS edit, cancellation and stale guard, 401, 429, redirect, invalid JSON, Responses and Esc during request");
            main.Close();
            store.Save(null);
            Require(store.Load() == null, "Settings not cleared");
            main = new MainWindow(store, TestWindow, mock.Address);
            main.Show();
            Require(!main.ShortcutError.IsVisible && (main.Bindings!.Study == VideoChord.AlternateStudy) == alternate, "Hotkey not released");
            await Until(() => main.ModelName.Text.Contains(ModelSettings.DefaultModel), "Magpie ready");
            await SetPermission(main, true);
            await HotkeyAsync(target!, alternate);
            await Until(() => Answer(main).Contains("正在模拟"), "hotkey stream");
            mock.ContinueStream.TrySetResult();
            await Until(() => main.Status.Text.StartsWith("精读完成"), "Magpie final");
            Require(HasPhrase(main) && mock.Lines.Last() == "We decided to call it a day.",
                "Automatic Magpie hotkey request");
            if (screenshot != null) await Program.ScreenshotAsync(main.Reading!, screenshot);
            Console.WriteLine("PASS hotkey release/reacquire -> default Magpie -> OCR -> streamed study (mock)");
        }
        finally
        {
            if (main.IsLoaded) main.Close();
            if (started && !source.HasExited)
            {
                source.CloseMainWindow();
                await source.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            }
            folder.Delete(recursive: true);
        }
    }

    internal static string Answer(MainWindow main)
    {
        var view = main.Answer;
        var lines = new[] { view.Translation.Text, view.Heading.Text, view.Heading.Gloss.Trim(), view.Form.Text }
            .Concat(view.Sections.Children.Cast<UIElement>().Select(c => c switch
            {
                TextBlock t => t.Text, TextBox b => b.Text,
                RichTextBox r => new System.Windows.Documents.TextRange(r.Document.ContentStart, r.Document.ContentEnd).Text,
                _ => throw new InvalidOperationException("Unexpected section")
            }));
        return string.Join("\n", lines.Where(line => line.Length > 0));
    }

    internal static bool HasPhrase(MainWindow main) =>
        Answer(main).Contains("短语｜call it a day");

    internal static Task SetPermission(MainWindow main, bool allowed) =>
        SaveModel(main, dialog => dialog.ShareText.IsChecked = allowed);

    internal static Button ConnectionButton(SettingsPage page, int index, bool edit)
    {
        page.UpdateLayout();
        var row = page.Rows.ItemContainerGenerator.ContainerFromIndex(index);
        return LearningUiCheck.Descendants(row).OfType<Button>().Single(b =>
            AutomationProperties.GetAutomationId(b) != "TextPermission" && AutomationProperties.GetName(b).StartsWith("编辑 ") == edit);
    }

    internal static Task Configure(MainWindow main, MockTutor mock) => SaveModel(main, dialog =>
    {
        dialog.Service.SelectedIndex = (int)Provider.Custom;
        dialog.Address.Text = mock.Address;
        dialog.Model.Text = "local-mock";
        dialog.Secret.Password = mock.Key;
        dialog.ShareText.IsChecked = true;
    });

    private static async Task SaveModel(MainWindow main, Action<SettingsPage> configure)
    {
        if (main.Tour is { } tour) Click(tour.ConnectModel);
        else Click(main.Settings);
        var page = main.Preferences!;
        if (page.ConnectionList.Visibility == Visibility.Visible)
        {
            if (page.Rows.Items.Count > 0) Click(ConnectionButton(page, 0, true));
            else Click(page.AddService);
        }
        configure(page);
        Click(page.Enable);
        await Until(() => main.Preferences == null || page.Enable.IsEnabled, "save model");
        Require(main.Preferences == null && page.Value != null, $"Model settings did not save: {page.Error.Text}");
    }

    internal static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    internal static void Click(MenuItem item) => item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

    private static void Submit(MainWindow main, string text)
    {
        main.Result.Text = text;
        Require(main.Study.IsEnabled, "Submit disabled");
        Click(main.Study);
    }

    internal static async Task Until(Func<bool> condition, string step)
    {
        var timer = Stopwatch.StartNew();
        while (!condition())
        {
            if (timer.Elapsed > TimeSpan.FromSeconds(12)) throw new TimeoutException(step);
            await Task.Delay(30);
        }
    }

    private static async Task HotkeyAsync(VideoWindow target, bool alternate)
    {
        target.Validate();
        target.Activate();
        if (VideoWindow.GetForegroundWindow() != target.Handle)
            AutomationElement.FromHandle(target.Handle).SetFocus();
        await Until(() => VideoWindow.GetForegroundWindow() == target.Handle, "fixture foreground");
        Press(target.Handle, alternate ? [0x11, 0x31] : [0x12, 0x31]);
    }

    private static void Press(nint owned, params byte[] keys)
    {
        Require(owned != 0 && VideoWindow.GetForegroundWindow() == owned, "Refusing input outside the test window.");
        foreach (byte key in keys) keybd_event(key, 0, 0, 0);
        foreach (byte key in keys.Reverse()) keybd_event(key, 0, 2, 0);
    }

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte key, byte scanCode, uint flags, nuint extraInfo);
}
