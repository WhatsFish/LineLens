using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LineLens;

internal sealed record UpdateAsset(string Name, [property: JsonPropertyName("browser_download_url")] string Url,
    long Size, string Digest, string State);

internal sealed record AppRelease(Version Version, string Tag, string Notes, UpdateAsset? Setup, UpdateAsset? Checksum)
{
    public string Page => $"https://github.com/WhatsFish/LineLens/releases/tag/{Tag}";
}

internal sealed class AppUpdates(bool store, HttpClient client, string folder, Version current,
    Action<ProcessStartInfo>? launch = null)
{
    private const string Releases = "https://api.github.com/repos/WhatsFish/LineLens/releases?per_page=30&page=";
    private const string StorePage = "ms-windows-store://downloadsandupdates";
    private const int MaxSetup = 512 * 1024 * 1024;
    private readonly string manualOnly = Path.Combine(folder, "manual-updates");
    private Task? checking;
    public bool Store => store;
    public bool Automatic => !store && !File.Exists(manualOnly);
    public AppRelease? Available { get; private set; }
    public event Action? Changed;

    [DllImport("kernel32.dll")]
    private static extern int GetCurrentPackageFullName(ref uint length, IntPtr name);

    public static AppUpdates Create(string folder)
    {
        uint length = 0;
        // Only APPMODEL_ERROR_NO_PACKAGE positively identifies a standalone app.
        bool packaged = GetCurrentPackageFullName(ref length, IntPtr.Zero) != 15700;
        var version = typeof(AppUpdates).Assembly.GetName().Version!;
        return new(packaged, new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }),
            folder, new Version(version.Major, version.Minor, version.Build));
    }

    public void SetAutomatic(bool enabled)
    {
        if (store) return;
        Directory.CreateDirectory(folder);
        if (enabled) File.Delete(manualOnly);
        else File.WriteAllText(manualOnly, "");
    }

    public Task CheckAsync()
    {
        if (store) throw new InvalidOperationException("请通过 Microsoft Store 更新。");
        return checking is { IsCompleted: false } ? checking : checking = FetchAsync();
    }

    private sealed record Metadata([property: JsonPropertyName("tag_name")] string Tag, bool? Draft,
        bool? Prerelease, string? Body, UpdateAsset[] Assets);

    private async Task FetchAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        AppRelease? installer = null, portable = null;
        for (int page = 1; ; page++)
        {
            using var response = await GetAsync(Releases + page, timeout.Token);
            await response.Content.LoadIntoBufferAsync(2 * 1024 * 1024, timeout.Token);
            var releases = JsonSerializer.Deserialize<Metadata[]>(await response.Content.ReadAsByteArrayAsync(timeout.Token),
                JsonSerializerOptions.Web) ?? throw new InvalidDataException("无法确认发布版本。");
            foreach (var release in releases)
            {
                if (release is not { Draft: false, Prerelease: bool preview, Tag: not null, Assets: not null }) continue;
                string channel = preview ? "windows-v" : "stable-";
                if (!release.Tag.StartsWith(channel, StringComparison.Ordinal) ||
                    !Version.TryParse(release.Tag[channel.Length..], out var version) ||
                    version.Build < 0 || version.Revision >= 0 || release.Tag != channel + version ||
                    version <= current || (installer != null && version <= installer.Version)) continue;
                var candidate = WindowsRelease(release, version);
                if (candidate?.Checksum != null) installer = candidate;
                else if (candidate != null && (portable == null || version > portable.Version)) portable = candidate;
            }
            // Never follow a URL supplied in Link; keep pagination on the official repository.
            if (!response.Headers.TryGetValues("Link", out var links) ||
                !links.Any(link => link.Contains("rel=\"next\"", StringComparison.Ordinal))) break;
        }
        Available = installer ?? portable;
        Changed?.Invoke();
    }

    private static AppRelease? WindowsRelease(Metadata release, Version version)
    {
        if (release.Assets.Any(a => a == null)) throw new InvalidDataException("发布文件列表无效。");

        UpdateAsset? Find(string name, long limit)
        {
            var matches = release.Assets.Where(a => a.Name == name).ToArray();
            if (matches.Length == 0) return null;
            string url = $"https://github.com/WhatsFish/LineLens/releases/download/{release.Tag}/{name}";
            if (matches.Length != 1 || matches[0] is not { State: "uploaded", Size: > 0, Digest: { Length: 71 } } asset ||
                asset.Url != url || asset.Size > limit || !asset.Digest.StartsWith("sha256:", StringComparison.Ordinal) ||
                !asset.Digest[7..].All(char.IsAsciiHexDigit))
                throw new InvalidDataException("安装文件来源或摘要无效。");
            return asset;
        }

        string prefix = $"LineLens-{version}-preview-win-x64";
        var setup = Find(prefix + "-setup.exe", MaxSetup) ?? Find(prefix + "-unsigned-setup.exe", MaxSetup);
        var checksum = setup == null ? null : Find(setup.Name + ".sha256", 4096);
        if (checksum == null && Find(prefix + ".zip", MaxSetup) == null) return null;
        return new(version, release.Tag, release.Body?.Trim() ?? "", setup, checksum);
    }

    private async Task<HttpResponseMessage> GetAsync(string url, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd("LineLens-Windows");
        var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
        if (response.StatusCode == HttpStatusCode.OK) return response;
        using (response)
        {
            if (!url.StartsWith(Releases, StringComparison.Ordinal) && response.StatusCode == HttpStatusCode.Found &&
                response.Headers.Location is { IsAbsoluteUri: true, Scheme: "https", IsDefaultPort: true,
                    UserInfo: "", Host: "release-assets.githubusercontent.com" } location &&
                location.AbsolutePath.StartsWith("/github-production-release-asset/1508436872/", StringComparison.Ordinal))
            {
                using var redirect = new HttpRequestMessage(HttpMethod.Get, location);
                var download = await client.SendAsync(redirect, HttpCompletionOption.ResponseHeadersRead, token);
                if (download.StatusCode == HttpStatusCode.OK) return download;
                download.Dispose();
            }
            throw new HttpRequestException("无法从官方发布页获取更新。");
        }
    }

    public void OpenStore()
    {
        Process.Start(new ProcessStartInfo(StorePage) { UseShellExecute = true })?.Dispose();
    }

    public async Task InstallAsync(AppRelease release, Action ensureIdle, CancellationToken cancellation)
    {
        if (store || !ReferenceEquals(Available, release) || release.Setup is not { } setup ||
            release.Checksum is not { } checksum) throw new InvalidDataException("请重新检查更新。");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromMinutes(10));
        var token = timeout.Token;
        ensureIdle();
        using var metadata = await GetAsync(checksum.Url, token);
        await metadata.Content.LoadIntoBufferAsync(checksum.Size, token);
        var bytes = await metadata.Content.ReadAsByteArrayAsync(token);
        var fields = Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF').Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (bytes.Length != checksum.Size || !Matches(checksum, SHA256.HashData(bytes)) || fields.Length != 2 ||
            (fields[1] != setup.Name && fields[1] != "*" + setup.Name) ||
            !string.Equals(fields[0], setup.Digest[7..], StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("校验文件与安装程序不匹配。");

        using var response = await GetAsync(setup.Url, token);
        var directory = Directory.CreateTempSubdirectory("LineLens-update-");
        var path = Path.Combine(directory.FullName, setup.Name);
        bool started = false;
        try
        {
            await using (var output = new FileStream(path + ".part", FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
            {
                await using var input = await response.Content.ReadAsStreamAsync(token);
                var buffer = new byte[81920];
                int count;
                while ((count = await input.ReadAsync(buffer, token)) > 0)
                {
                    if (output.Position + count > setup.Size) throw new InvalidDataException("安装程序大小不符。");
                    await output.WriteAsync(buffer.AsMemory(0, count), token);
                }
            }
            // Preserve Windows Internet-zone checks even though the download didn't use a browser.
            await File.WriteAllTextAsync(path + ".part:Zone.Identifier", $"[ZoneTransfer]\r\nZoneId=3\r\nHostUrl={setup.Url}\r\n", token);
            File.Move(path + ".part", path);
            await using var locked = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true);
            if (locked.Length != setup.Size || !Matches(setup, await SHA256.HashDataAsync(locked, token)))
                throw new InvalidDataException("安装程序校验失败。");
            var file = FileVersionInfo.GetVersionInfo(path);
            if (file.FileMajorPart != release.Version.Major || file.FileMinorPart != release.Version.Minor ||
                file.FileBuildPart != release.Version.Build || file.FilePrivatePart != 0)
                throw new InvalidDataException("安装程序版本与发布版本不符。");
            token.ThrowIfCancellationRequested();
            ensureIdle();
            var info = new ProcessStartInfo(path) { UseShellExecute = true, WorkingDirectory = directory.FullName };
            if (launch != null) launch(info);
            else (Process.Start(info) ?? throw new Win32Exception("无法启动安装程序。")).Dispose();
            started = true;
        }
        finally
        {
            if (!started)
            {
                File.Delete(path);
                File.Delete(path + ".part");
                directory.Delete();
            }
        }
    }

    private static bool Matches(UpdateAsset asset, byte[] hash) =>
        string.Equals(asset.Digest[7..], Convert.ToHexString(hash), StringComparison.OrdinalIgnoreCase);

    public static bool IsFailure(Exception e) => e is IOException or UnauthorizedAccessException or InvalidDataException
        or HttpRequestException or JsonException or OperationCanceledException or Win32Exception;
}
