using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace LineLens;

internal enum Provider { OpenAI, DeepSeek, Custom }

internal sealed class StudyException(string message) : Exception(message) { }

internal sealed class ModelSettings
{
    public required Provider Provider { get; init; }
    public required string Address { get; init; }
    public required string Model { get; init; }
    public required string Key { get; init; }
    public required bool Chat { get; init; }

    public static string DefaultAddress(Provider provider) => provider switch
    {
        Provider.OpenAI => "https://api.openai.com/v1",
        Provider.DeepSeek => "https://api.deepseek.com",
        Provider.Custom => "",
        _ => throw new StudyException("请选择模型服务。")
    };

    public Uri Endpoint()
    {
        if (Provider != Provider.Custom && Address != DefaultAddress(Provider))
            throw new StudyException("服务地址不匹配。自有地址请选择兼容服务。");
        if (!Uri.TryCreate(Address, UriKind.Absolute, out var uri) || string.IsNullOrEmpty(uri.Host)
            || !string.IsNullOrEmpty(uri.UserInfo) || Address.IndexOfAny(['?', '#', '\\', '@']) >= 0
            || !uri.IsWellFormedOriginalString())
            throw new StudyException("请输入完整的 API 基础地址，不要包含凭据、查询参数或片段。");
        bool local = uri.Host is "localhost" or "127.0.0.1" or "[::1]";
        if (uri.Scheme != Uri.UriSchemeHttps && !(uri.Scheme == Uri.UriSchemeHttp && local))
            throw new StudyException("远程服务必须使用 HTTPS。");
        if (string.IsNullOrWhiteSpace(Model)) throw new StudyException("请输入模型 ID。");
        if (Key == null || (Provider != Provider.Custom && string.IsNullOrWhiteSpace(Key)))
            throw new StudyException("请填写 API Key。");
        if (Key.Any(c => c is < '!' or > '~')) throw new StudyException("API Key 包含空格或无效字符。");
        return new Uri(uri.AbsoluteUri.TrimEnd('/') + (Chat ? "/chat/completions" : "/responses"));
    }
}

internal sealed class SettingsStore(string path)
{
    public static SettingsStore ForUser() => new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LineLens", "model.dat"));

    public ModelSettings? Load()
    {
        if (!File.Exists(path)) return null;
        try
        {
            var data = ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser);
            try
            {
                var settings = JsonSerializer.Deserialize<ModelSettings>(data)
                    ?? throw new StudyException("模型设置为空，请重新配置。");
                settings.Endpoint();
                return settings;
            }
            finally { CryptographicOperations.ZeroMemory(data); }
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException or IOException or UnauthorizedAccessException)
        {
            throw new StudyException("无法读取当前 Windows 用户的模型设置，请重新配置。");
        }
    }

    public void Save(ModelSettings? settings)
    {
        try
        {
            if (settings == null)
            {
                File.Delete(path);
                return;
            }
            settings.Endpoint();
            var data = JsonSerializer.SerializeToUtf8Bytes(settings);
            try
            {
                var encrypted = ProtectedData.Protect(data, null, DataProtectionScope.CurrentUser);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                var temp = path + "." + Guid.NewGuid().ToString("N");
                try
                {
                    File.WriteAllBytes(temp, encrypted);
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
