using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using LineLens;

internal static class StudyCheck
{
    private static ModelSettings Service(string address, string key, bool chat = true, Provider provider = Provider.Custom) =>
        new() { Provider = provider, Address = address, Model = "local-mock", Key = key, Chat = chat };

    private static void Require(bool ok, string reason)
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

    public static async Task CheckMagpieAsync()
    {
        await using var mock = new MockTutor();
        await mock.StartAsync();
        var folder = Directory.CreateTempSubdirectory("LineLens-Magpie-");
        var path = Path.Combine(folder.FullName, "test.dat");
        var store = new SettingsStore(path);
        var main = new MainWindow(store, null, mock.Address);
        try
        {
            main.Show();
            await Until(() => main.ModelName.Text.Contains(ModelSettings.DefaultModel), "automatic model");
            Require(mock.CatalogRequests == 1 && !File.Exists(path), "Auto discovery must not change settings.");
            Click(main.Sample);
            await Task.Delay(400);
            await main.ReadCaptionAsync();
            Require(mock.Lines.IsEmpty && main.Result.Text == "We decided to call it a day.", "Local OCR isolation");
            Click(main.Study);
            await Until(() => Answer(main).Contains("正在模拟"), "first stream delta");
            mock.ContinueStream.TrySetResult();
            await Until(() => main.Status.Text.StartsWith("精读完成"), "stream completion");
            Require(Answer(main).Contains("短语｜call it a day") && !Answer(main).Contains("正在模拟"), "Final answer replacement");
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
                Require(!Answer(main).Contains("正在模拟"), "Stale stream preview");
            }
            Console.WriteLine("PASS Magpie discovery -> local capture -> Responses SSE delta and completion; cancel, JSON, failure and truncation");

            var dialog = new SettingsWindow(store, ModelSettings.Magpie(address: mock.Address + "/gated"));
            dialog.Show();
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
            dialog.Close();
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
            bool alternate = main.UsesAlternate;
            Require(main.ShortcutError.Visibility == Visibility.Collapsed, main.ShortcutError.Text);
            var second = new MainWindow(store, () => null);
            second.Show();
            Require(second.UsesAlternate || second.ShortcutError.IsVisible, "No fallback on hotkey conflict");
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
            await Until(() => main.Status.Text.Contains("未发送") && main.Result.Text.Length > 0, "unconfigured OCR");
            Require(mock.Lines.IsEmpty && main.Result.Text == "We decided to call it a day.", "Unconfigured study");
            Click(main.Reading!.Full);
            Configure(main, mock);
            Require(store.Load()?.Key == mock.Key && File.ReadAllBytes(path).AsSpan().IndexOf(Encoding.UTF8.GetBytes(mock.Key)) < 0,
                "DPAPI round-trip or key protection failed.");
            var draft = new SettingsWindow(store, store.Load());
            draft.Address.Text = mock.Address + "/changed";
            Require(draft.Secret.Password.Length == 0, "A different endpoint must not inherit the API key.");
            draft.Close();
            await main.ReadCaptionAsync();
            Require(mock.Lines.IsEmpty, "Local OCR or settings unexpectedly contacted the model.");
            Console.WriteLine("PASS conflict, unconfigured OCR, settings, DPAPI and local-only capture");

            await HotkeyAsync(target!, alternate);
            await Until(() => main.Status.Text.StartsWith("精读完成"), "hotkey study");
            Require(mock.Lines.SequenceEqual(["We decided to call it a day."]) && Answer(main).Contains("短语｜call it a day"),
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
            Require(!main.ShortcutError.IsVisible && main.UsesAlternate == alternate, "Hotkey not released");
            await Until(() => main.ModelName.Text.Contains(ModelSettings.DefaultModel), "Magpie ready");
            await HotkeyAsync(target!, alternate);
            await Until(() => Answer(main).Contains("正在模拟"), "hotkey stream");
            mock.ContinueStream.TrySetResult();
            await Until(() => main.Status.Text.StartsWith("精读完成"), "Magpie final");
            Require(Answer(main).Contains("短语｜call it a day") && mock.Lines.Last() == "We decided to call it a day.",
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

    internal static string Answer(MainWindow main) =>
        new TextRange(main.Answer.Document.ContentStart, main.Answer.Document.ContentEnd).Text;

    private static void Configure(MainWindow main, MockTutor mock)
    {
        main.Dispatcher.InvokeAsync(() =>
        {
            var dialog = main.OwnedWindows.OfType<SettingsWindow>().Single();
            dialog.Service.SelectedIndex = (int)Provider.Custom;
            dialog.Address.Text = mock.Address;
            dialog.Model.Text = "local-mock";
            dialog.Secret.Password = mock.Key;
            Click(dialog.Enable);
            if (dialog.IsVisible) dialog.Close();
        });
        Click(main.Settings);
    }

    internal static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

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
        Press(target.Handle, alternate ? [0x11, 0x12, 0x10, 0x4C] : [0x11, 0x12, 0x4C]);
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
