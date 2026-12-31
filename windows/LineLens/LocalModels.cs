using System.Net.Http;

namespace LineLens;

internal sealed record LocalModels(ModelSettings Profile, string[] Ids)
{
    public static async Task<LocalModels[]> DiscoverAsync(HttpClient? transport, CancellationToken token)
    {
        var services = new[] { ModelSettings.Magpie() }.Concat(ModelPreset.All
            .Where(p => p.Local && p.Id is "ollama" or "lm-studio")
            .Select(p => new ModelSettings
            {
                Provider = Provider.Catalog, PresetId = p.Id, Address = p.Address,
                Model = "", Chat = p.Protocol == "chat", Key = ""
            }));
        async Task<LocalModels?> Read(ModelSettings service)
        {
            var endpoint = service.ModelsEndpoint();
            if (endpoint.Host != "127.0.0.1" || endpoint.AbsolutePath != "/v1/models")
                throw new InvalidOperationException("本机检测仅支持预设回环地址。");
            var probe = new ModelSettings
            {
                Provider = service.Provider, PresetId = service.PresetId, Address = service.Address,
                Chat = service.Chat, Model = "", Key = "", Transport = transport
            };
            try
            {
                var ids = await Tutor.ModelsAsync(probe, token, 2);
                return new(new ModelSettings
                {
                    Provider = probe.Provider, PresetId = probe.PresetId, Address = probe.Address, Chat = probe.Chat,
                    Key = "", Model = probe.Provider == Provider.Magpie ? Tutor.PreferredModel(ids) : ids[0],
                    NeedsValidation = true, Transport = transport
                }, ids);
            }
            catch (StudyException) { return null; } // Offline, gated or empty: still available through manual setup.
        }
        var results = await Task.WhenAll(services.Select(Read));
        token.ThrowIfCancellationRequested();
        return results.OfType<LocalModels>().ToArray();
    }
}
