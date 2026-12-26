using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using LineLens;

// Explicit opt-in only: one bounded, serial pass through the normal Magpie client.
internal static class StudyEvaluation
{
    private sealed record Case(string Line, string[] Expected, string Previous = "", bool Switch = false);
    private static readonly Case[] Cases =
    [
        new("They love a good audit.", ["audit"]),
        new("She has the best interests of the team in mind.", ["best interests", "has the best interests of the team in mind"]),
        new("She got cold feet.", ["got cold feet|cold feet"]),
        new("He consults on logistics.", ["consults on|consult on", "logistics"], Switch: true),
        new("I’m not long on logistics.", ["not long on", "logistics"]),
        new(CardCheck.Coffee, ["lukewarm", "a few ounces of", "I am asking you to|asking you to"], Switch: true),
        new("My assistant needs to make a copy.", ["make a copy", "assistant"], Switch: true),
        new("deferred to you.", ["deferred to"]),
        new("We started digging into regulations.", ["digging into", "regulations"]),
        new("He threw me under the bus.", ["threw me under the bus"]),
        new("They finally spilled the beans.", ["spilled the beans"]),
        new("The board shelved the proposal.", ["shelved"]),
        new("We’re looking into discrepancies.", ["looking into", "discrepancies"]),
        new("Fair enough.", ["Fair enough"]),
        new("She made partner.", ["made partner"], "She has been arguing cases at the law firm for years.")
    ];

    private static readonly Regex Topic = new(@"^(?:词汇|短语|搭配|句式|语境)\s*[|｜]\s*([^|｜]+)[|｜]", RegexOptions.Multiline);

    public static async Task RunAsync(string path)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        var model = ModelSettings.Magpie(ModelSettings.DefaultModel);
        if (!(await Tutor.ModelsAsync(model, timeout.Token)).Contains(model.Model)) throw new InvalidOperationException("Model unavailable");
        using var output = new StreamWriter(File.Open(path, FileMode.CreateNew)) { AutoFlush = true };
        foreach (var test in Cases)
        {
            var session = new StudySession(test.Line, test.Previous, model);
            var replies = new List<string>();
            long? translation = null, topic = null, done = null, change = null;
            double? cache = null;
            var clock = Stopwatch.StartNew();
            string? error = null;
            try
            {
                await session.LoadAsync(new(), timeout.Token, card =>
                {
                    if (card?.Translation.Length > 0) translation ??= clock.ElapsedMilliseconds;
                    if (card?.Selected != null) topic ??= clock.ElapsedMilliseconds;
                }, replies.Add);
                done = clock.ElapsedMilliseconds;
            }
            catch (StudyException ex) { session.Interrupt(); error = ex.Message; }
            var first = session.Card;
            var parsed = replies.Count == 0 ? null : StudyCard.Parse(replies[0], test.Line);
            var raw = replies.Count == 0 ? [] : Topic.Matches(replies[0]).Select(m => m.Groups[1].Value.Trim()).ToArray();
            var visible = first?.Topics.Select(t => t.Expression).ToArray() ?? [];
            int initialRequests = replies.Count;
            if (test.Switch && first is { Topics.Count: > 1 } && error == null)
            {
                try
                {
                    clock.Restart();
                    await session.LoadAsync(new(Topic: first.Topics[1]), timeout.Token, _ => { }, replies.Add);
                    change = clock.ElapsedMilliseconds;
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
                initialRequests, requests = replies.Count, error, replies
            };
            output.WriteLine(JsonSerializer.Serialize(row));
            Console.WriteLine($"{test.Line} | {string.Join("; ", raw)} -> {string.Join("; ", visible)} | {translation}/{topic}/{done} | {error}");
            if (replies.Count == 0) throw new InvalidOperationException("Stopped after model request failure");
        }
    }
}
