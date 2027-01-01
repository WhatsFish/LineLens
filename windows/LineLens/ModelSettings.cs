using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;

namespace LineLens;

// These numeric IDs are persisted in the encrypted settings file.
internal enum Provider { OpenAI = 0, DeepSeek = 1, Custom = 2, Magpie = 3, Catalog = 4 }

internal sealed record ModelPreset(string Id, string Name, string Address, string Protocol, bool Local, string[] Models,
    Uri? Dashboard, string? Hint)
{
    public static IReadOnlyList<ModelPreset> All { get; } = Load();

    private static ModelPreset[] Load()
    {
        using var resource = typeof(ModelPreset).Assembly.GetManifestResourceStream("LineLens.models.json")
            ?? throw new InvalidDataException("缺少模型目录。");
        return JsonSerializer.Deserialize<ModelPreset[]>(resource, JsonSerializerOptions.Web)
            ?? throw new InvalidDataException("无法读取模型目录。");
    }

    public static ModelPreset? Resolve(Provider provider, string? id = null) => provider switch
    {
        Provider.OpenAI => All.Single(p => p.Id == "openai"),
        Provider.DeepSeek => All.Single(p => p.Id == "deepseek"),
        Provider.Catalog => All.FirstOrDefault(p => p.Id == id) ?? throw new StudyException("模型服务已变更，请重新选择。"),
        _ => null
    };
}

internal class StudyException(string message) : Exception(message) { }

internal sealed class ModelSettings
{
    public const string MagpieAddress = "http://127.0.0.1:3425/v1";
    public const string DefaultModel = "copilot/gpt-4.1";

    public static ModelSettings Magpie(string model = "", string address = MagpieAddress, bool allowText = false) => new()
    {
        Provider = Provider.Magpie, Address = address, Key = "", Model = model, Chat = false, AllowText = allowText
    };

    public required Provider Provider { get; init; }
    public string? PresetId { get; init; }
    public required string Address { get; init; }
    public required string Model { get; init; }
    public required string Key { get; init; }
    public required bool Chat { get; init; }
    public bool Streaming { get; init; } = true;
    public bool FastStudy { get; init; } = true;
    public bool NeedsValidation { get; init; }
    internal HttpClient? Transport { get; init; }
    internal bool IsKimi => Provider == Provider.Catalog && PresetId == "moonshotai-cn";
    internal string ServiceId => ModelPreset.Resolve(Provider, PresetId)?.Id ??
        (Provider == Provider.Magpie ? "magpie" : "custom");
    internal string ConnectionId => Provider switch
    {
        Provider.Custom => ModelsEndpoint().AbsoluteUri,
        Provider.Magpie when Address != MagpieAddress => "magpie:" + ModelsEndpoint().AbsoluteUri,
        _ => ServiceId
    };
    public static bool SupportsFastStudy(Provider provider, string? presetId, string model, bool chat) =>
        chat ? provider == Provider.Catalog && presetId == "moonshotai-cn" && model == "kimi-k3.2-flash"
            : provider == Provider.Magpie && model == "copilot/gpt-6.1-terra";
    // Missing on legacy profiles. An extraction preference is not permission
    // to send text to a newly discovered or configured service.
    public bool AllowText { get; init; }

    internal string Recipient => $"{ModelPreset.Resolve(Provider, PresetId)?.Name ??
        (Provider == Provider.Magpie ? "Magpie" : "自定义")} · {Model}\n{Address}";

    internal const string Disclosure = "发送原句、选词或重点及最多 8 句前文，用于翻译和讲解。开启 AI 提取时发送当前及后续字幕生成小结。本机服务也可能转发。记住此授权，可在设置中撤回。";

    internal ModelSettings WithPermission(bool allow) => new()
    {
        Provider = Provider, PresetId = PresetId, Model = Model, Address = Address, Chat = Chat, Key = Key,
        FastStudy = FastStudy, Streaming = Streaming, Transport = Transport, AllowText = allow, NeedsValidation = !allow
    };

    internal bool SameRecipient(ModelSettings other) => Provider == other.Provider && PresetId == other.PresetId &&
        Address == other.Address && Chat == other.Chat && Key == other.Key && Model == other.Model;

    public void RequireTextPermission()
    {
        if (!AllowText) throw new StudyException("文字仍在本机。请在「设置」中允许向当前模型发送文字后再试。");
    }

    public static string DefaultAddress(Provider provider, string? id = null) => provider switch
    {
        Provider.OpenAI or Provider.DeepSeek or Provider.Catalog => ModelPreset.Resolve(provider, id)!.Address,
        Provider.Magpie => MagpieAddress,
        Provider.Custom => "",
        _ => throw new StudyException("请选择模型服务。")
    };

    public Uri Endpoint()
    {
        if (string.IsNullOrWhiteSpace(Model)) throw new StudyException("请输入模型 ID。");
        return Route(Chat ? "/chat/completions" : "/responses");
    }

    public Uri ModelsEndpoint() => Route("/models");

    private Uri Route(string path)
    {
        if (Provider is not (Provider.Custom or Provider.Magpie) && Address != DefaultAddress(Provider, PresetId))
            throw new StudyException("服务地址不匹配。自有地址请选择兼容服务。");
        if (!Uri.TryCreate(Address, UriKind.Absolute, out var uri) || string.IsNullOrEmpty(uri.Host)
            || !string.IsNullOrEmpty(uri.UserInfo) || Address.IndexOfAny(['?', '#', '\\', '@']) >= 0
            || !uri.IsWellFormedOriginalString())
            throw new StudyException("请输入完整的 API 基础地址，不要包含凭据、查询参数或片段。");
        bool local = uri.Host is "localhost" or "127.0.0.1" or "[::1]";
        if (Provider == Provider.Magpie && !local)
            throw new StudyException("Magpie 只允许本机地址，远程地址请使用兼容服务。");
        if (uri.Scheme != Uri.UriSchemeHttps && !(uri.Scheme == Uri.UriSchemeHttp && local))
            throw new StudyException("远程服务必须使用 HTTPS。");
        if (Key == null || (ModelPreset.Resolve(Provider, PresetId) is { Local: false } && string.IsNullOrWhiteSpace(Key)))
            throw new StudyException("请填写 API Key。");
        if (Key.Any(c => c is < '!' or > '~')) throw new StudyException("API Key 包含空格或无效字符。");
        return new Uri(uri.AbsoluteUri.TrimEnd('/') + path);
    }
}

internal sealed record Connections(ModelSettings[] Profiles, string? Selected, bool LocalOnly = false)
{
    internal ModelSettings? Active => LocalOnly ? null : Profiles.FirstOrDefault(p => p.ConnectionId == Selected);

    internal Connections Replace(ModelSettings? previous, ModelSettings? next)
    {
        var remaining = Profiles.Where(p => p != previous).ToList();
        if (next == null)
            return new([.. remaining], previous?.ConnectionId == Selected ? null : Selected, LocalOnly);
        next.Endpoint();
        if (remaining.Any(p => p.ConnectionId == next.ConnectionId))
            throw new StudyException("这个服务已添加，请在列表中编辑。");
        if (previous == null) remaining.Add(next);
        else remaining.Insert(Array.IndexOf(Profiles, previous), next);
        return new([.. remaining], next.ConnectionId);
    }
}

internal sealed class SettingsStore(string path)
{
    public bool Exists => File.Exists(path);

    internal bool TrayVisible => !File.Exists(path + ".hide-tray");
    internal void SetTrayVisible(bool visible) => WritePreference(".hide-tray", visible ? null : "1");

    internal SetupStep ResumeStep()
    {
        try
        {
            if (!File.Exists(path + ".setup")) return SetupStep.Welcome;
            var raw = File.ReadAllText(path + ".setup");
            if (!Enum.TryParse<SetupStep>(raw, out var step) || !Enum.IsDefined(step))
                throw new StudyException("无法识别上次的设置步骤。");
            return Exists ? step : SetupStep.Model;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { throw new StudyException("无法读取首次设置进度。"); }
    }

    internal void Remember(SetupStep step) => WritePreference(".setup", step == SetupStep.Welcome ? null : step.ToString());

    private void WritePreference(string suffix, string? value)
    {
        string file = path + suffix;
        try
        {
            if (value == null) { if (File.Exists(file)) File.Delete(file); return; }
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            string temp = file + "." + Guid.NewGuid().ToString("N");
            try { File.WriteAllText(temp, value); File.Move(temp, file, true); }
            finally { File.Delete(temp); }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { throw new StudyException("无法保存偏好，请检查当前用户的数据目录后重试。"); }
    }

    public static SettingsStore ForUser() => new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LineLens", "model.dat"));

    public ModelSettings? Load() => Read().Active;

    internal ModelSettings SetPermission(ModelSettings expected, bool allow, bool unsaved)
    {
        var saved = Read();
        var active = saved.Active;
        bool matches = active == null ? unsaved && !Exists :
            !unsaved && active.SameRecipient(expected) && active.AllowText == expected.AllowText;
        if (!matches)
            throw new StudyException("连接已更改，请重新选择模型。");
        var updated = expected.WithPermission(allow);
        Write(saved.Replace(active, updated));
        return updated;
    }

    public Connections Read()
    {
        if (!File.Exists(path)) return new([], null);
        try
        {
            var data = ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser);
            try
            {
                using var document = JsonDocument.Parse(data);
                var root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object) throw new JsonException();
                if (!root.TryGetProperty(nameof(Connections.Profiles), out _))
                {
                    var legacy = root.Deserialize<ModelSettings>() ?? throw new JsonException();
                    legacy.Endpoint();
                    return new([legacy], legacy.ConnectionId);
                }
                var saved = root.Deserialize<Connections>() ?? throw new JsonException();
                if (saved.Profiles == null) throw new JsonException();
                var ids = new HashSet<string>();
                foreach (var profile in saved.Profiles)
                {
                    if (profile == null) throw new JsonException();
                    profile.Endpoint();
                    if (!ids.Add(profile.ConnectionId)) throw new JsonException();
                }
                if (saved.Selected == "magpie" && !ids.Contains("magpie") &&
                    saved.Profiles.FirstOrDefault(p => p.Provider == Provider.Magpie) is { } previous)
                    saved = saved with { Selected = previous.ConnectionId };
                if (saved.Selected != null && !ids.Contains(saved.Selected)) throw new JsonException();
                return saved;
            }
            finally { CryptographicOperations.ZeroMemory(data); }
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException or IOException or UnauthorizedAccessException)
        {
            throw new StudyException("无法读取当前 Windows 用户的模型设置，请重新配置。");
        }
    }

    public void Save(ModelSettings? settings) =>
        Write(settings == null ? new([], null) : new([settings], settings.ConnectionId));

    public void Write(Connections settings)
    {
        try
        {
            if (settings.Profiles.Length == 0 && !settings.LocalOnly)
            {
                File.Delete(path);
                return;
            }
            foreach (var profile in settings.Profiles) profile.Endpoint();
            var data = JsonSerializer.SerializeToUtf8Bytes(settings);
            try
            {
                var encrypted = ProtectedData.Protect(data, null, DataProtectionScope.CurrentUser);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                var temp = path + "." + Guid.NewGuid().ToString("N");
                try
                {
                    using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        file.Write(encrypted);
                        file.Flush(flushToDisk: true);
                    }
                    File.Move(temp, path, overwrite: true);
                }
                finally { File.Delete(temp); }
            }
            finally { CryptographicOperations.ZeroMemory(data); }
        }
        catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException)
        {
            throw new StudyException("无法保存模型设置，请检查当前用户的文件权限。");
        }
    }
}
