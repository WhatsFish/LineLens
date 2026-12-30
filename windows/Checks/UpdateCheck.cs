using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using LineLens;
using static StudyCheck;

internal sealed class UpdateCheck : HttpMessageHandler
{
    // The test assembly supplies a real Windows version resource; the launcher is always a stub.
    private static readonly Version Version = new(typeof(UpdateCheck).Assembly.GetName().Version!.ToString(3));
    private string Tag => mode == "patch" ? $"windows-v{Version}" : $"stable-{Version}";
    private static readonly string Name = $"LineLens-{Version}-preview-win-x64-unsigned-setup.exe";
    private string Root => $"https://github.com/WhatsFish/LineLens/releases/download/{Tag}/";
    private static readonly byte[] Payload = File.ReadAllBytes(typeof(UpdateCheck).Assembly.Location);
    private string mode = "";
    private int requests;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        requests++;
        static string Hash(byte[] data) => Convert.ToHexString(SHA256.HashData(data));
        var payload = mode == "wrong-version" ? "not a setup"u8.ToArray() : Payload;
        var name = mode == "signed" ? Name.Replace("unsigned-", "") : Name;
        var check = Encoding.UTF8.GetBytes($"{Hash(payload)}  {(mode == "wrong-name" ? "other.exe" : name)}\n");
        UpdateAsset Asset(string file, byte[] data) => new(file, (mode == "origin" ? "https://example.org/" : Root) + file,
            data.Length, "sha256:" + Hash(data), "uploaded");
        UpdateAsset[] assets = mode == "zip" ? [Asset($"LineLens-{Version}-preview-win-x64.zip", payload)]
            : [Asset(name, payload), Asset(name + ".sha256", check)];
        var url = request.RequestUri!.AbsoluteUri;
        const string api = "https://api.github.com/repos/WhatsFish/LineLens/releases?per_page=30&page=";
        if (url == api + "1" || url == api + "2")
        {
            object Release(string tag, bool preview, bool draft = false, params UpdateAsset[] files) =>
                new { tag_name = tag, draft, prerelease = preview, assets = files, body = "同一句里的不同词义可以分别收藏。" };
            object Candidate(string tag, bool preview, bool draft = false)
            {
                var version = tag[(tag.IndexOf('-') + 1)..].TrimStart('v');
                return Release(tag, preview, draft, assets.Select(a => a with
                {
                    Name = a.Name.Replace(Version.ToString(), version),
                    Url = a.Url.Replace(Tag, tag).Replace($"LineLens-{Version}-", $"LineLens-{version}-")
                }).ToArray());
            }
            object[] list = mode switch
            {
                "mixed" when url == api + "1" => [
                    Candidate("windows-v0.9.10", true), Release("stable-3.0.0", false),
                    Candidate("windows-v4.0.0", true, true), Candidate("v5.0.0", true),
                    Candidate("windows-v6.0.0", false), Candidate("stable-7.0.0", true),
                    Candidate("windows-v08.0.0", true), Candidate("windows-v8.0.0.1", true)],
                "mixed" => [Candidate("windows-v0.10.2", true), Candidate("stable-0.10.1", false)],
                "joint" => [Candidate("windows-v0.10.2", true), Candidate("stable-0.11.0", false)],
                "mac" => [Release("stable-3.0.0", false), Candidate("windows-v0.8.1", true)],
                "tag" => [Release("stable-0.10.0.1", false, false, assets)],
                _ => [Release(Tag, mode is "preview" or "patch", false, assets)]
            };
            var result = new HttpResponseMessage { Content = new StringContent(JsonSerializer.Serialize(list, JsonSerializerOptions.Web)) };
            if (mode == "mixed" && url == api + "1") result.Headers.Add("Link", "<https://example.org/>; rel=\"next\"");
            return Task.FromResult(result);
        }
        const string cdn = "https://release-assets.githubusercontent.com/github-production-release-asset/1508436872/setup";
        Require(url == Root + name || url == Root + name + ".sha256" || url == cdn, "Untrusted download request");
        if (mode == "hold") return new TaskCompletionSource<HttpResponseMessage>().Task.WaitAsync(token);
        if (mode == "redirect") return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Found)
        { Headers = { Location = new Uri("https://example.org/file") } });
        if (url == Root + name) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Found)
        { Headers = { Location = new Uri(cdn) } });
        byte[] data = url.EndsWith(".sha256") ? check : mode == "broken" ? new byte[payload.Length] : payload;
        return Task.FromResult(new HttpResponseMessage { Content = new ByteArrayContent(data) });
    }

    public static async Task RulesAsync()
    {
        var folder = Directory.CreateTempSubdirectory("LineLens-check-update-");
        using var handler = new UpdateCheck();
        using var client = new HttpClient(handler);
        var service = new AppUpdates(false, client, folder.FullName, new(0, 9, 9), _ =>
            throw new InvalidOperationException("Unsafe installer launched"));
        try
        {
            var store = new AppUpdates(true, client, folder.FullName, new(0, 8, 0));
            Require(!store.Automatic && service.Automatic, "Wrong automatic channel");
            try { await store.CheckAsync(); throw new Exception("Store reached GitHub"); }
            catch (InvalidOperationException) { Require(handler.requests == 0, "Store made a request"); }
            service.SetAutomatic(false);
            Require(!service.Automatic, "Opt-out lost");
            service.SetAutomatic(true);
            foreach (var version in new Version[] { Version, new(Version.Major + 1, 0, 0) })
            {
                var recent = new AppUpdates(false, client, folder.FullName, version);
                await recent.CheckAsync();
                Require(recent.Available == null, "Reinstall or downgrade");
            }
            foreach (var mode in new[] { "tag", "preview", "mac" })
            {
                handler.mode = mode;
                await service.CheckAsync();
                Require(service.Available == null, "Unexpected release: " + mode);
            }
            foreach (var mode in new[] { "origin", "redirect", "wrong-name", "broken", "wrong-version" })
            {
                handler.mode = mode;
                try
                {
                    await service.CheckAsync();
                    await service.InstallAsync(service.Available!, () => { }, default);
                    throw new InvalidOperationException(mode);
                }
                catch (InvalidDataException) when (mode != "redirect") { }
                catch (HttpRequestException) when (mode == "redirect") { }
            }
            handler.mode = "mixed";
            await service.CheckAsync();
            Require(service.Available?.Page == "https://github.com/WhatsFish/LineLens/releases/tag/windows-v0.10.2",
                "Did not select highest Windows patch across pages");
            handler.mode = "joint";
            await service.CheckAsync();
            Require(service.Available?.Tag == "stable-0.11.0", "Newer joint release ignored");
            handler.mode = "patch";
            string? launched = null;
            var patch = new AppUpdates(false, client, folder.FullName, new(0, 8, 5), info => launched = info.FileName);
            await patch.CheckAsync();
            await patch.InstallAsync(patch.Available!, () => { }, default);
            Require(launched != null && File.ReadAllText(launched + ":Zone.Identifier").Contains($"windows-v{Version}/"),
                "Missing Windows patch handoff or source");
            File.Delete(launched!);
            Directory.Delete(Path.GetDirectoryName(launched!)!);
            handler.mode = "signed";
            await service.CheckAsync();
            Require(service.Available?.Setup?.Name == Name.Replace("unsigned-", ""), "Signed asset not recognized");
            handler.mode = "zip";
            await service.CheckAsync();
            Require(service.Available is { Setup: null, Checksum: null }, "Missing installer offered");
            Console.WriteLine("PASS updates: joint and Windows patch pagination, numeric order, Store isolation, ZIP, origin, redirect, checksum and damaged setup");
        }
        finally { folder.Delete(true); }
    }

    public static async Task UiAsync(string folder, string? directory)
    {
        using var handler = new UpdateCheck();
        using var client = new HttpClient(handler);
        string? launched = null;
        var updates = new AppUpdates(false, client, folder, new(0, 8, 0), info =>
        {
            Require(info.UseShellExecute && info.Arguments == "" && File.ReadAllBytes(info.FileName).SequenceEqual(Payload)
                && File.ReadAllText(info.FileName + ":Zone.Identifier").Contains("ZoneId=3"), "Unsafe handoff");
            launched = info.FileName;
        });
        var store = new SettingsStore(Path.Combine(folder, "updates.dat"));
        store.Save(ModelSettings.Magpie(ModelSettings.DefaultModel, allowText: true));
        using (var storePage = new SettingsPage(store, store.Load()))
        {
            storePage.EnableUpdates(new AppUpdates(true, client, folder, new(0, 8, 5)), true);
            Require(storePage.Automatic.Visibility == Visibility.Collapsed && Equals(storePage.CheckUpdate.Content, "打开商店") &&
                storePage.Offer.Visibility == Visibility.Collapsed && handler.requests == 0, "Store showed GitHub controls");
        }
        var main = new MainWindow(store, null, dataFolder: folder) { ShowActivated = false, ShowInTaskbar = false };
        main.EnableUpdates(updates);
        main.Show();
        await main.Book.InitializeAsync();
        await Until(() => main.SettingsLabel.Text == "有更新", "silent update check");
        Require(handler.requests == 1 && main.OwnedWindows.Count == 0, "Startup interrupted user");
        Click(main.Settings);
        var dialog = main.Preferences!;
        await Until(() => dialog.Install.IsVisible && dialog.Install.ActualHeight > 0 &&
            dialog.Install.TranslatePoint(new System.Windows.Point(0, dialog.Install.ActualHeight), dialog.SettingsScroll).Y
                <= dialog.SettingsScroll.ViewportHeight, "update entry");
        handler.mode = "hold";
        Click(dialog.Install);
        Require(main.SettingsActivity.Text.Contains("下载"), "No download status");
        Click(main.ReturnToStudy);
        await Until(() => dialog.CheckUpdate.IsEnabled, "navigation cancelled download");
        Require(launched == null && main.Page.IsVisible && main.SettingsActivity.Text == "", "Download outlived settings");
        Click(main.Settings);
        dialog = main.Preferences!;
        await Until(() => dialog.Install.IsVisible, "reopen update");
        handler.mode = "zip";
        Click(dialog.CheckUpdate);
        await Until(() => dialog.CheckUpdate.IsEnabled, "ZIP response");
        Require(dialog.Install.Visibility == Visibility.Collapsed && dialog.InstallHint.Text.Contains("ZIP"), "ZIP fallback");
        handler.mode = "";
        Click(dialog.CheckUpdate);
        await Until(() => dialog.Install.IsVisible, "setup available");
        if (directory != null)
        {
            dialog.UpdateLayout();
            UiCapture.Save(UiCapture.Render((FrameworkElement)main.Content, main.Background),
                Path.Combine(directory, "Updates.png"));
        }
        handler.mode = "broken";
        Click(dialog.Install);
        await Until(() => dialog.CheckUpdate.IsEnabled, "rejected installer");
        Require(dialog.UpdateStatus.Text.Contains("校验失败") && launched == null && main.IsLoaded,
            "Failed installer closed app or launched: " + dialog.UpdateStatus.Text);
        handler.mode = "";
        Click(dialog.Install);
        await Until(() => !dialog.IsLoaded || dialog.CheckUpdate.IsEnabled, "installer handoff");
        Require(launched != null, "Installer not started: " + dialog.UpdateStatus.Text);
        Require(!main.IsVisible && store.Load()?.AllowText == true, "Did not quit or lost settings");
        File.Delete(launched!);
        Directory.Delete(Path.GetDirectoryName(launched!)!);
        Console.WriteLine("PASS update UI: silent startup, manual ZIP, damaged download, marked shell handoff and quit");
    }
}
