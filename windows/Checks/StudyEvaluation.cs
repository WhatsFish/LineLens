using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using LineLens;

// Live generation is opt-in. Recordings and loopback fixtures share the same scoring path.
internal static class StudyEvaluation
{
    private sealed record Case(string Line, string[] Expected, string Fixture, string Previous = "", bool Switch = false,
        bool Repair = false);
    private static readonly Case[] Cases =
    [
        new("They love a good audit.", ["audit"], "他们喜欢查账。\n词汇｜audit｜查账\n搭配｜a good audit｜一次审计"),
        new("She has the best interests of the team in mind.", ["best interests", "has the best interests of the team in mind"],
            "她为团队着想。\n搭配｜the best interests of the team｜团队利益\n句式｜has the best interests of the team in mind｜为团队着想"),
        new("She got cold feet.", ["got cold feet|cold feet"], "她退缩了。\n短语｜got cold feet｜临阵退缩\n词汇｜feet｜脚"),
        new("He consults on logistics.", ["consults on|consult on", "logistics"],
            "他提供物流咨询。\n短语｜consults on logistics｜就物流提供咨询", Switch: true),
        new("I’m not long on logistics.", ["not long on", "logistics"], "我不擅长后勤。\n短语｜not long on｜不擅长\n词汇｜logistics｜后勤"),
        new(CardCheck.Coffee, ["lukewarm", "a few ounces of", "I am asking you to|asking you to"],
            "我请你取几盎司微温的咖啡。\n词汇｜lukewarm｜微温的", Switch: true),
        new("My assistant needs to make a copy.", ["make a copy", "assistant"],
            "我的助理需要复印一份。\n搭配｜make a copy｜复印一份", Switch: true),
        new("deferred to you.", ["deferred to"], "听从了你的判断。\n短语｜deferred to｜听从"),
        new("We started digging into regulations.", ["digging into", "regulations"],
            "我们开始仔细研究法规。\n短语｜dig into｜深入研究", Repair: true),
        new("He threw me under the bus.", ["threw me under the bus"], "他甩锅给我。\n短语｜threw me under the bus｜出卖我"),
        new("They finally spilled the beans.", ["spilled the beans"], "他们终于泄密了。\n短语｜spilled the beans｜泄密"),
        new("The board shelved the proposal.", ["shelved"], "董事会搁置了提案。\n搭配｜shelved the proposal｜搁置提案"),
        new("We’re looking into discrepancies.", ["looking into", "discrepancies"],
            "我们正在调查差异。\n词汇｜discrepancies｜差异\n短语｜looking into｜调查"),
        new("Fair enough.", ["Fair enough"], "有道理。\n语境｜Fair enough｜有道理"),
        new("She made partner.", ["made partner"], "她成为了合伙人。\n搭配｜made partner｜成为合伙人",
            "She has been arguing cases at the law firm for years.")
    ];

    private static readonly Regex Topic = new(@"^(?:[-*] )?(?:词汇|短语|搭配|句式|语境)[ \t]*[|｜]([^|｜\r\n]+)[|｜]", RegexOptions.Multiline);

    public static void Replay(string path)
    {
        int count = 0, complete = 0, needed = 0;
        var timings = new Dictionary<string, List<double>>();
        var scores = new Dictionary<string, (int First, int Hit, int Extra, int Grounded, int Total)>();
        foreach (var line in File.ReadLines(path))
        {
            using var row = JsonDocument.Parse(line);
            var item = row.RootElement;
            if (count >= Cases.Length) throw new InvalidDataException("Unexpected extra cases");
            var test = Cases[count++];
            if (item.GetProperty("Line").GetString() != test.Line) throw new InvalidDataException("Wrong input order");
            if (count == 1) Console.WriteLine($"{item.GetProperty("Model")} {item.GetValueOrDefault("protocol")} {item.GetValueOrDefault("source")}");
            foreach (string field in new[] { "headers", "firstText", "completeResponse", "translation", "done", "change", "cache" })
            {
                if (!item.TryGetProperty(field, out var value) || value.ValueKind != JsonValueKind.Number) continue;
                if (!timings.TryGetValue(field, out var samples)) timings.Add(field, samples = []);
                samples.Add(value.GetDouble());
            }
            if (item.GetProperty("replies").GetArrayLength() == 0) throw new InvalidDataException($"No reply at case {count}");
            var text = item.GetProperty("replies")[0].GetString()!;
            var raw = Topic.Matches(text).Select(m => m.Groups[1].Value.Trim()).Distinct().ToArray();
            var visible = item.GetProperty("visible").EnumerateArray().Select(s => s.GetString()!).ToArray();
            var parsed = StudyCard.Parse(text, test.Line);
            var replay = parsed?.Topics.Select(t => t.Expression).ToArray() ?? [];
            needed += test.Expected.Length;
            foreach (var (name, choices) in new[] { ("raw", raw), ("displayed", visible), ("replay", replay) })
            {
                bool Match(string a, string e) => e.Split('|').Contains(a.Trim(' ', '.', '!', '?'), StringComparer.OrdinalIgnoreCase);
                var stats = scores.GetValueOrDefault(name);
                stats.Total += choices.Length;
                stats.Grounded += choices.Count(a => StudyPoint.Match(test.Line, a).Success);
                stats.Hit += test.Expected.Count(e => choices.Any(a => Match(a, e)));
                stats.Extra += choices.Count(a => !test.Expected.Any(e => Match(a, e)));
                if (choices.Length > 0 && Match(choices[0], test.Expected[0])) stats.First++;
                scores[name] = stats;
            }
            if (parsed?.HasExplanation() == true) complete++;
            Console.WriteLine($"{count}: {string.Join("; ", raw)} -> {string.Join("; ", replay)} | complete={parsed?.HasExplanation()}");
        }
        if (count != Cases.Length) throw new InvalidDataException("Incomplete evaluation");
        Console.WriteLine($"N={count} required={needed} complete on replay before repair={complete}");
        foreach (var (name, result) in scores) Console.WriteLine($"{name}: first/hit/extra/grounded/total={result}");
        foreach (var (field, samples) in timings)
        {
            samples.Sort();
            double median = (samples[(samples.Count - 1) / 2] + samples[samples.Count / 2]) / 2;
            Console.WriteLine($"{field} ms: N={samples.Count}, median={median:F2}, max={samples[^1]:F2}");
        }
    }

    private static string? GetValueOrDefault(this JsonElement item, string field) =>
        item.TryGetProperty(field, out var value) ? value.GetString() : null;

    public static async Task RunAsync(string path)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        var model = ModelSettings.Magpie(ModelSettings.DefaultModel, allowText: true);
        if (!(await Tutor.ModelsAsync(model, timeout.Token)).Contains(model.Model)) throw new InvalidOperationException("Model unavailable");
        await CaptureAsync(path, model, "magpie", timeout.Token);
    }

    public static Task EvaluateAsync(string path, string provider, string model)
    {
        if (string.IsNullOrWhiteSpace(model)) throw new ArgumentException("Specify a model ID");
        if (provider == "magpie") return CaptureAsync(path, ModelSettings.Magpie(model, allowText: true), provider);
        var preset = ModelPreset.All.SingleOrDefault(p => p.Id == provider) ?? throw new ArgumentException("Unknown preset ID");
        var settings = new ModelSettings
        {
            Provider = Provider.Catalog, PresetId = provider, Model = model, Chat = preset.Protocol == "chat",
            Address = preset.Address, AllowText = true,
            Key = preset.Local ? "" : Environment.GetEnvironmentVariable("LINELENS_TEST_KEY") ?? ""
        };
        settings.Endpoint();
        return CaptureAsync(path, settings, provider);
    }

    public static async Task FixtureAsync(string path, bool chat)
    {
        await using var mock = new MockTutor();
        await mock.StartAsync();
        mock.Respond = async (context, body) =>
        {
            var input = (chat ? body.GetProperty("messages")[0].GetProperty("content") : body.GetProperty("input")).GetString()!;
            using var payload = JsonDocument.Parse(input[(input.LastIndexOf('\n') + 1)..]);
            var fields = payload.RootElement;
            var test = Cases.Single(item => item.Line == fields.GetProperty("current").GetString());
            if (test.Previous != fields.GetProperty("previous").GetString())
                throw new InvalidDataException("Unexpected fixture input");
            const string detail = "本句用法｜模拟讲解，用于测试分区。\n关键结构｜模拟结构\n例句｜This is a test. 这是测试。";
            var answer = fields.GetProperty("focus").GetString() is { Length: > 0 }
                ? """{"meaning":"模拟词义","usage":"模拟查词，用于检查切换。"}"""
                : fields.TryGetProperty("expression", out _) ? detail
                : test.Fixture + (test.Repair ? "" : "\n" + detail);
            int split = answer.Contains('\n') ? answer.IndexOf('\n') + 1 : answer.Length / 2;
            await ModelCheck.Event(context, ModelCheck.Delta(chat, answer[..split]));
            await Task.Delay(15, context.RequestAborted);
            await ModelCheck.Event(context, ModelCheck.Delta(chat, answer[split..]));
            await ModelCheck.Event(context, ModelCheck.Stop(chat));
        };
        await CaptureAsync(path, ModelCheck.Local(mock, chat), "loopback fixture");
    }

    private static async Task CaptureAsync(string path, ModelSettings model, string source, CancellationToken token = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(10));
        using var output = new StreamWriter(File.Open(path, FileMode.CreateNew)) { AutoFlush = true };
        foreach (var test in Cases)
        {
            var session = new StudySession(test.Line, test.Previous, model);
            var replies = new List<string>();
            double? translation = null, topic = null, done = null, change = null;
            double? cache = null, headers = null, firstText = null, completeResponse = null;
            var attempt = new Stopwatch();
            int requests = 0;
            void Progress(ModelProgress p)
            {
                if (p.Stage == ModelStage.Sending)
                {
                    requests++;
                    if (completeResponse == null) attempt.Restart();
                }
                if (completeResponse != null) return;
                if (p.Stage is ModelStage.StreamHeaders or ModelStage.JsonHeaders) headers = attempt.Elapsed.TotalMilliseconds;
                if (p.Stage == ModelStage.FirstText) firstText = attempt.Elapsed.TotalMilliseconds;
                if (p.Stage == ModelStage.Completed) completeResponse = attempt.Elapsed.TotalMilliseconds;
            }
            var clock = Stopwatch.StartNew();
            string? error = null;
            try
            {
                await session.LoadAsync(new(), timeout.Token, card =>
                {
                    if (card?.Translation.Length > 0) translation ??= clock.Elapsed.TotalMilliseconds;
                    if (card?.Selected != null) topic ??= clock.Elapsed.TotalMilliseconds;
                }, replies.Add, progress: Progress);
                done = clock.Elapsed.TotalMilliseconds;
            }
            catch (StudyException ex) { session.Interrupt(); error = ex.Message; }
            var first = session.Card;
            var parsed = replies.Count == 0 ? null : StudyCard.Parse(replies[0], test.Line);
            var raw = replies.Count == 0 ? [] : Topic.Matches(replies[0]).Select(m => m.Groups[1].Value.Trim()).ToArray();
            var visible = first?.Topics.Select(t => t.Expression).ToArray() ?? [];
            int initialRequests = requests;
            if (test.Switch && first is { Topics.Count: > 1 } && error == null)
            {
                try
                {
                    clock.Restart();
                    await session.LoadAsync(new(Topic: first.Topics[1]), timeout.Token, _ => { }, replies.Add, progress: Progress);
                    change = clock.Elapsed.TotalMilliseconds;
                    clock.Restart();
                    if (!await session.LoadAsync(new(Topic: first.Selected), timeout.Token, _ => { }, replies.Add))
                        throw new InvalidOperationException("Cache miss");
                    cache = clock.Elapsed.TotalMilliseconds;
                }
                catch (StudyException ex) { error = ex.Message; }
            }
            bool Match(string actual, string expected) => expected.Split('|').Contains(actual.Trim(' ', '.', '!', '?'), StringComparer.OrdinalIgnoreCase);
            object Score(string[] choices) => new
            {
                hit = test.Expected.Count(e => choices.Any(a => Match(a, e))),
                first = choices.Length > 0 && Match(choices[0], test.Expected[0]),
                extra = choices.Where(a => !test.Expected.Any(e => Match(a, e))),
                grounded = choices.Count(a => StudyPoint.Match(test.Line, a).Success)
            };
            var row = new
            {
                test.Line, test.Previous, test.Expected, model.Model, raw, rawScore = Score(raw),
                parsed = parsed?.Topics.Select(t => t.Expression), visible, score = Score(visible),
                sections = first?.Sections, owner = first?.Selected, translation, topic, done, change, cache,
                initialRequests, requests, error, replies, source, protocol = model.Chat ? "Chat" : "Responses",
                headers, firstText, completeResponse
            };
            output.WriteLine(JsonSerializer.Serialize(row));
            Console.WriteLine($"{test.Line} | {string.Join("; ", raw)} -> {string.Join("; ", visible)} | {translation:F2}/{topic:F2}/{done:F2} | {error}");
            if (replies.Count == 0 || source == "loopback fixture" && (error != null || firstText == null || done == null ||
                translation == null || translation >= done || initialRequests != (test.Repair ? 2 : 1)))
                throw new InvalidOperationException("Stopped after model request failure");
        }
    }
}
