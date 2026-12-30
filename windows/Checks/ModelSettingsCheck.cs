using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LineLens;
using Microsoft.AspNetCore.Http;
using static StudyCheck;

internal static class ModelSettingsCheck
{
    public static async Task RunAsync(string? directory)
    {
        await using var mock = new MockTutor();
        await mock.StartAsync();
        var folder = Directory.CreateTempSubdirectory("LineLens-ModelCheck-");
        var path = Path.Combine(folder.FullName, "test.dat");
        var store = new SettingsStore(path);
        try
        {
            if (directory != null) Screenshot(store, directory);
            var draft = new SettingsWindow(store, ModelSettings.Magpie(ModelSettings.DefaultModel, mock.Address));
            Require(!draft.Test.IsEnabled && draft.ShareText.IsChecked == false, "Discovery granted consent");
            Click(draft.Refresh);
            await Until(() => draft.Refresh.IsEnabled, "refresh models");
            Require(draft.Models.Length == 2 && mock.Validations == 0 && mock.Requests.IsEmpty, "Refresh sent text");
            Save(draft);
            Require(store.Load() is { AllowText: false, NeedsValidation: true } && mock.Validations == 0,
                "Local-only save bypassed onboarding or sent text");
            draft = new SettingsWindow(store, store.Load());
            draft.ShareText.IsChecked = true;
            Require(draft.Test.IsEnabled && Equals(draft.Enable.Content, "验证并保存"), "Missing explicit onboarding");
            Save(draft);
            Require(store.Load() is { AllowText: true, NeedsValidation: false } && mock.Validations == 1 &&
                mock.Requests.IsEmpty && mock.Batches.IsEmpty, "First save did not send only the sample");
            draft = new SettingsWindow(store, store.Load());
            draft.Protocol.SelectedIndex = 0;
            Require(draft.ShareText.IsChecked == false, "Changed protocol retained permission");
            draft.Streaming.IsChecked = false;
            draft.Secret.Password = mock.Key;
            draft.ShareText.IsChecked = true;
            Save(draft);
            var saved = store.Load();
            Require(saved is { AllowText: true, Streaming: false, Chat: true } && saved.Key == mock.Key
                && File.ReadAllBytes(path).AsSpan().IndexOf(Encoding.UTF8.GetBytes(mock.Key)) < 0 && mock.Validations == 1,
                "Direct save, DPAPI or streaming option failed");
            draft = new SettingsWindow(store, saved);
            draft.ShareText.IsChecked = false;
            Save(draft);
            Require(store.Load()?.AllowText == false && mock.Validations == 1, "Revocation transmitted text");
            store.Save(null);

            draft = new SettingsWindow(store, ModelSettings.Magpie(ModelSettings.DefaultModel, mock.Address));
            draft.ShareText.IsChecked = true;
            foreach (string text in new[] { "OK", "我喜欢温咖啡。\n词汇｜lukewarm｜微温的", "我喜欢温咖啡。\n词汇｜iced｜冰的\n本句用法｜这里讲温度。" })
            {
                mock.Respond = (context, _) => context.Response.WriteAsJsonAsync(new
                    { output = new[] { new { type = "message", content = new[] { new { text } } } } });
                Click(draft.Enable);
                await Until(() => draft.Enable.IsEnabled, "incomplete sample");
                Require(!store.Exists && draft.Error.Text.Contains("缺少"), "Accepted incomplete sample");
            }
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            mock.Respond = async (context, _) =>
            {
                started.TrySetResult();
                await release.Task;
                await context.Response.WriteAsJsonAsync(new { output = new[] { new { type = "message",
                    content = new[] { new { text = "我喜欢温咖啡。\n词汇｜lukewarm｜微温的\n本句用法｜这里形容咖啡的温度。" } } } } });
            };
            Click(draft.Enable);
            await started.Task.WaitAsync(TimeSpan.FromSeconds(3));
            draft.Address.Text += "/changed";
            Require(!draft.Test.IsEnabled && draft.Enable.IsEnabled && draft.Secret.Password.Length == 0,
                "Changing receiver did not cancel validation");
            release.SetResult();
            await Task.Delay(150);
            Require(!store.Exists && draft.Error.Text == "", "Late validation saved a changed draft");
            draft.Close();
            mock.Respond = null;
            draft = new SettingsWindow(store, ModelSettings.Magpie(ModelSettings.DefaultModel, mock.Address));
            draft.ShareText.IsChecked = true;
            Click(draft.Test);
            await Until(() => draft.Test.IsEnabled, "test only");
            Require(!store.Exists && draft.Error.Text.Contains("精读通过"), "Test persisted a profile");
            Save(draft);
            Require(mock.Validations == 2 && store.Load()?.AllowText == true, "Reposted after explicit test");
            Console.WriteLine("PASS WPF first validation, invalid and stale responses, test reuse, refresh, DPAPI, save and revoke");
        }
        finally
        {
            store.Save(null);
            folder.Delete();
        }
    }

    private static void Save(SettingsWindow dialog)
    {
        dialog.ShowActivated = false;
        dialog.Opacity = 0;
        var timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        timeout.Tick += (_, _) => dialog.Close();
        timeout.Start();
        var click = dialog.Dispatcher.InvokeAsync(() => Click(dialog.Enable), DispatcherPriority.ApplicationIdle);
        bool? saved = dialog.ShowDialog();
        timeout.Stop();
        click.Task.GetAwaiter().GetResult();
        Require(saved == true, "Settings failed: " + dialog.Error.Text);
    }

    private static void Screenshot(SettingsStore store, string directory)
    {
        var dialog = new SettingsWindow(store, ModelSettings.Magpie("English"));
        var root = dialog.SettingsScroll;
        var bounds = new Rect(0, 0, 474, 940);
        root.Measure(bounds.Size);
        root.Arrange(bounds);
        root.UpdateLayout();
        Require(root.ScrollableWidth == 0 && root.ScrollableHeight == 0, "Settings clipped");
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(dialog.Background, null, bounds);
            dc.DrawRectangle(new VisualBrush(root)
                { AutoLayoutContent = false, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = bounds }, null, bounds);
        }
        var bitmap = new RenderTargetBitmap((int)bounds.Width, (int)bounds.Height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = File.Open(Path.Combine(directory, "model-settings.png"), FileMode.CreateNew);
        png.Save(output);
        dialog.Close();
    }
}
