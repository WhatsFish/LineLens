using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using LineLens;
using static StudyCheck;

internal sealed class MaiMemoCheck : HttpMessageHandler
{
    private readonly Queue<(string Path, int Status, string Text)> replies = new();
    private readonly List<string> calls = [];
    private readonly Queue<string[]> expectedQueries = new();
    private readonly TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private const string Records = "study/query_study_records";
    private const string Query = "vocabulary/query";
    private const string Add = "study/add_words";
    private const string Verify = """{"success":true,"data":{"count":3}}""";
    private const string Vocabulary = """
        {"voc":[{"id":"1","spelling":"audit"},{"id":"2","spelling":"coffee"},{"id":"3","spelling":"trial"},
                {"id":"3","spelling":"trial"},{"id":"4","spelling":"other"}]}
        """;
    private string token { get; init; } = Guid.NewGuid().ToString("N");

    internal async Task ConnectForScene(MaiMemoSync sync)
    {
        replies.Enqueue((Records, 200, Verify));
        Require(await sync.ConnectAsync(token, false), "Scene mock connection");
        await sync.SetAutomaticAsync(false);
    }

    internal async Task CheckScene(MaiMemoSync sync, string phrase, string day)
    {
        expectedQueries.Enqueue(["dot", phrase, day]);
        var voc = new[] { new { id = "1", spelling = "dot" }, new { id = "2", spelling = day }, new { id = "3", spelling = phrase } };
        replies.Enqueue((Query, 200, JsonSerializer.Serialize(new { voc })));
        replies.Enqueue((Records, 200, """{"records":[{"voc_id":"1"},{"voc_id":"2"}]}"""));
        await sync.SyncAsync(true);
        Require(replies.Count == 0 && !calls.Contains(Add), "Unexpected scene sync");
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var (path, status, text) = replies.Dequeue();
        Require(request.Method == HttpMethod.Post && request.RequestUri!.AbsoluteUri ==
            "https://open.maimemo.com/open/api/v1/memo/" + path && request.Headers.Authorization?.ToString() == "Bearer " + token,
            "Unexpected API request");
        var json = await request.Content!.ReadAsStringAsync(ct);
        calls.Add(path);
        if (status == -1)
        {
            started.SetResult();
            await Task.Delay(Timeout.Infinite, ct);
        }
        if (status == 0) throw new HttpRequestException();
        using var doc = JsonDocument.Parse(json);
        var body = doc.RootElement;
        Require(!json.Contains("Private") && !json.Contains("pattern") && !json.Contains("note"), "Private fields sent");
        if (path == Query)
        {
            var terms = body.GetProperty("spellings").EnumerateArray().Select(v => v.GetString()).ToArray();
            Require(body.EnumerateObject().Count() == 1 && terms.Length == terms.Distinct().Count() && terms.Length <= 500 &&
                (expectedQueries.TryDequeue(out var expected) ? terms.ToHashSet().SetEquals(expected) :
                terms.All(t => t is "audit" or "coffee" or "trial" or "unknown term")), "Duplicate or unknown term");
        }
        else if (path == Add)
        {
            var words = body.GetProperty("words").EnumerateArray().ToArray();
            Require(body.EnumerateObject().Count() == 2 && !body.GetProperty("advance").GetBoolean() &&
                words.All(w => w.EnumerateObject().Count() == 1) && words.Select(w => w.GetProperty("id").GetString()).SequenceEqual(["2", "3"]),
                "Unexpected write or advance");
        }
        else if (body.TryGetProperty("as_count", out var count)) Require(count.GetBoolean(), "Verification must use count");
        else Require(body.GetProperty("limit").GetInt32() == 1000 && body.GetProperty("voc_ids").GetArrayLength() <= 3, "Unexpected lookup");
        return new HttpResponseMessage((HttpStatusCode)status) { Content = new StringContent(text, Encoding.UTF8, "application/json") };
    }

    public static async Task RunAsync()
    {
        var temp = Directory.CreateTempSubdirectory("LineLens-Memo-");
        try
        {
            var book = new Notebook(Path.Combine(temp.FullName, "test.sqlite"));
            var api = new MaiMemoCheck();
            using var sync = new MaiMemoSync(book, temp.FullName, api);
            foreach (var term in new[] { "audit", "Audit", "coffee", "trial", "unknown term", "pattern" })
                await book.SaveAsync(NotebookEntry.Create(new(term == "pattern" ? "句式" : "词汇", term, "Private"),
                    $"Private {term}.") with { Note = "Private note." });
            Require(api.calls.Count == 0 && !sync.Automatic, "Default sync");
            api.replies.Enqueue((Records, 401, "{}"));
            await sync.ConnectAsync(api.token, true);
            Require(!sync.Connected && sync.Message.Contains("失效") && !File.Exists(Path.Combine(temp.FullName, "maimemo.dat")), "Invalid token stored");
            api.replies.Enqueue((Records, 200, Verify));
            api.replies.Enqueue((Query, 200, Vocabulary));
            api.replies.Enqueue((Records, 200, """{"records":[{"voc_id":"1"},{"voc_id":"1"}]}"""));
            api.replies.Enqueue((Add, 200, """{"data":{"added_count":1}}"""));
            api.replies.Enqueue((Records, 200, """{"records":[{"voc_id":"2"}]}"""));
            await sync.ConnectAsync(api.token, true);
            await sync.Completion.WaitAsync(TimeSpan.FromSeconds(6));
            Require(sync.Connected && sync.Automatic && book.Imported.SetEquals(["audit", "coffee"]) &&
                sync.PendingCount == 1 &&
                sync.Status(book.Entries.Single(e => e.Term == "unknown term")).Contains("未匹配") &&
                sync.Status(book.Entries.Single(e => e.Kind == "句式")) == "" && api.replies.Count == 0, "Partial reconciliation");
            var tokenPath = Path.Combine(temp.FullName, "maimemo.dat");
            Require(!Encoding.UTF8.GetString(File.ReadAllBytes(tokenPath)).Contains(api.token) &&
                !NotebookExchange.Backup(book.Entries).Contains(api.token), "Token not isolated");
            await sync.SetAutomaticAsync(false);
            var secondApi = new MaiMemoCheck();
            using var resumed = new MaiMemoSync(book, temp.FullName, secondApi);
            Require(resumed.Connected && !resumed.Automatic && secondApi.calls.Count == 0, "Restored token triggered sync");
            api.replies.Enqueue((Query, 200, Vocabulary));
            api.replies.Enqueue((Records, 200, """{"records":[{"voc_id":"3"}]}"""));
            await sync.SyncAsync(false);
            Require(book.Imported.SetEquals(["audit", "coffee", "trial"]) && api.calls.Count(p => p == Add) == 1 &&
                sync.PendingCount == 0, "Partial retry re-added a remotely confirmed word");
            api.replies.Enqueue((Query, 200, Vocabulary));
            api.replies.Enqueue((Records, 200, """{"records":[{"voc_id":"1"}]}"""));
            await sync.SyncAsync(true);
            Require(book.Imported.SetEquals(["audit"]) && api.calls.Count(p => p == Add) == 1, "Check-only wrote remote words");
            api.replies.Enqueue((Query, 401, "{}"));
            await sync.SyncAsync(false);
            Require(!sync.Connected && !sync.Automatic && sync.Expired, "Expired token still usable");
            using (var restored = new MaiMemoSync(book, temp.FullName, new MaiMemoCheck()))
            {
                Require(restored.Expired && !restored.Automatic && !restored.PreferAutomatic, "Lost expiry on restart");
                await restored.SyncAsync(false);
                Require(restored.Message.Contains("失效"), "Manual sync reused expired token");
            }
            await book.SaveAsync(NotebookEntry.Create(new("句式", "What if", "假如"), "What if it rains?"));
            api.replies.Enqueue((Records, 200, Verify));
            await sync.ConnectAsync(api.token, false);
            Require(sync.Connected && book.Imported.SetEquals(["audit"]), "Token update lost same-account confirmations");
            int count = api.calls.Count;
            await book.RemoveAsync(book.Entries.Select(e => e.Id).Take(2).ToHashSet());
            await sync.DisconnectAsync();
            Require(!sync.Connected && !sync.Expired && book.Imported.Count == 0 && api.calls.Count == count &&
                book.Entries.Count == 5 && !File.Exists(tokenPath), "Disconnect or delete mutated remote");
            Console.WriteLine("PASS mock-only MaiMemo: DPAPI, explicit activation, distinct terms, no private payload, partial confirmation, check-only, expiry and reconnect");
            await CheckVariants(temp.FullName);
            await CheckAccessAsync(temp.FullName);
        }
        finally { temp.Delete(true); }
    }

    private static async Task CheckVariants(string folder)
    {
        Require(MaiMemoSpelling.Candidates("jackpot!").SequenceEqual(["jackpot"]) &&
            MaiMemoSpelling.Candidates("to our detriment").SequenceEqual(["to one's detriment"]) &&
            MaiMemoSpelling.Candidates("word to the wise").SequenceEqual(["a word to the wise"]) &&
            MaiMemoSpelling.Candidates("defer to them").SequenceEqual(["defer to"]), "Dictionary variants");
        foreach (var term in new[] { "swift resolution", "in cuffs", "wouldn't wish it on my worst enemy", "give it up", "u.s." })
            Require(MaiMemoSpelling.Candidates(term).Length == 0, term);
        var path = Path.Combine(folder, "variants.sqlite");
        var book = new Notebook(path);
        foreach (var term in new[] { "Defer to you", "defer to him", "Jackpot!", "a cakewalk", "be a cakewalk", "in cuffs" })
            await book.SaveAsync(NotebookEntry.Create(new("短语", term, "Private"), "Private sentence.") with { Note = "Private note" });
        var original = book.Entries;
        var api = new MaiMemoCheck();
        using var sync = new MaiMemoSync(book, folder, api);
        api.replies.Enqueue((Records, 200, Verify));
        await sync.ConnectAsync(api.token, false);
        void Lookup()
        {
            api.expectedQueries.Enqueue(book.Terms.ToArray());
            api.expectedQueries.Enqueue(["defer to", "cakewalk"]);
            api.replies.Enqueue((Query, 200, """{"voc":[{"id":"1","spelling":"Jackpot!"},{"id":"2","spelling":"a cakewalk"}]}"""));
            api.replies.Enqueue((Query, 200, """{"voc":[{"id":"3","spelling":"defer to"},{"id":"4","spelling":"cakewalk"},{"id":"5","spelling":"cuffs"}]}"""));
        }
        Lookup();
        api.replies.Enqueue((Records, 200, """{"records":[{"voc_id":"1"}]}"""));
        api.replies.Enqueue((Add, 200, """{"added_count":2}"""));
        api.replies.Enqueue((Records, 200, """{"records":[{"voc_id":"2"},{"voc_id":"3"}]}"""));
        await sync.SyncAsync(false);
        Require(book.Entries.SequenceEqual(original) && book.Imported.Count == 5 && book.MatchedSpellings.Count == 3 &&
            book.MatchedSpellings["be a cakewalk"] == "a cakewalk" && !NotebookExchange.Backup(original).Contains("matchedSpellings"),
            "Shared remote IDs or original text");
        Require(sync.Status(book.Entries.Single(e => e.Term == "defer to him")) == "墨墨已收录 · defer to" &&
            sync.Status(book.Entries.Single(e => e.Term == "in cuffs")).Contains("未匹配"), "Matched spelling labels");
        api.expectedQueries.Enqueue(["in cuffs"]);
        api.replies.Enqueue((Query, 200, """{"voc":[{"id":"6","spelling":"in cuffs"}]}"""));
        api.replies.Enqueue((Records, 200, """{"records":[{"voc_id":"6"}]}"""));
        await sync.SyncAsync(false);
        Require(book.Imported.Count == 6 && api.calls.Count(p => p == Add) == 1, "Retry unmatched only");
        var reopened = new Notebook(path);
        await reopened.InitializeAsync();
        Require(reopened.MatchedSpellings.Count == 3 && reopened.MatchedSpellings["defer to him"] == "defer to", "Restart");
        using var resumed = new MaiMemoSync(reopened, folder, api);
        Lookup();
        api.replies.Enqueue((Records, 200, """{"records":[{"voc_id":"3"}]}"""));
        await resumed.SyncAsync(true);
        Require(reopened.Imported.SetEquals(["defer to you", "defer to him"]) && reopened.MatchedSpellings.Count == 2 &&
            api.calls.Count(p => p == Add) == 1 && api.replies.Count == 0, "Read-only reconciliation");
        await resumed.DisconnectAsync();
        var cleared = new Notebook(path);
        await cleared.InitializeAsync();
        Require(cleared.MatchedSpellings.Count == 0 && cleared.Imported.Count == 0 && cleared.Entries.Count == 6, "Disconnect");
        Console.WriteLine("PASS exact-first variants, shared IDs, negative examples, unmatched retry, restart, check-only and disconnect");
    }

    private static async Task CheckAccessAsync(string folder)
    {
        var book = new Notebook(null);
        var api = new MaiMemoCheck();
        using (var setup = new MaiMemoSync(book, folder, api))
        {
            api.replies.Enqueue((Records, 200, Verify));
            await setup.ConnectAsync(api.token, true);
        }
        foreach (string term in new[] { "audit", "Audit" })
            await book.SaveAsync(NotebookEntry.Create(new("词汇", term, "Private"), $"Private {term}."));
        string file = Path.Combine(folder, "maimemo.dat");
        FileStream Lock() => File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        MaiMemoCheck Mock() => new() { token = api.token };
        using (var locked = Lock())
        {
            var mock = Mock();
            using var sync = new MaiMemoSync(book, folder, mock);
            Require(sync.ReadFailed && sync.PreferAutomatic && sync.PendingCount == 1, "Lost preference or distinct count");
            mock.replies.Enqueue((Query, 200, Vocabulary));
            mock.replies.Enqueue((Records, 200, """{"records":[{"voc_id":"1"}]}"""));
            var start = System.Diagnostics.Stopwatch.StartNew();
            sync.StartRecovery();
            locked.Dispose();
            await sync.Completion.WaitAsync(TimeSpan.FromSeconds(6));
            Require(start.ElapsedMilliseconds >= 2900 && sync.Automatic && sync.PendingCount == 0 &&
                mock.calls.SequenceEqual([Query, Records]), "Retry was early or re-added a known word");
            Console.WriteLine($"PASS DPAPI one-shot {start.ElapsedMilliseconds} ms: 2 reads, 0 adds, 1 → 0 pending");
        }
        using (var locked = Lock())
        {
            var mock = Mock();
            using var sync = new MaiMemoSync(book, folder, mock);
            sync.StartRecovery();
            await sync.Completion.WaitAsync(TimeSpan.FromSeconds(5));
            locked.Dispose();
            await Task.Delay(3200);
            Require(sync.ReadFailed && sync.PreferAutomatic && mock.calls.Count == 0, "Retried a persistent lock twice");
            await sync.OnActivatedAsync();
            Require(sync.Automatic && sync.PendingCount == 0 && mock.calls.Count == 0, "Empty queue could not recover");
        }
        await book.ReconcileAsync(book.Imported, []);
        {
            var mock = Mock();
            using var sync = new MaiMemoSync(book, folder, mock);
            mock.replies.Enqueue((Query, -1, ""));
            var pending = sync.SyncAsync(false);
            await mock.started.Task.WaitAsync(TimeSpan.FromSeconds(3));
            await sync.SetAutomaticAsync(false);
            await pending.WaitAsync(TimeSpan.FromSeconds(3));
            Require(sync.Connected && !sync.PreferAutomatic && !sync.Busy && sync.PendingCount == 1 &&
                mock.calls.SequenceEqual([Query]), "Cancelling in flight lost the queue or submitted words");
            await sync.SetAutomaticAsync(true);
        }
        using (var locked = Lock())
        {
            var mock = Mock();
            using var sync = new MaiMemoSync(book, folder, mock);
            sync.StartRecovery();
            await sync.SetAutomaticAsync(false);
            await sync.Completion;
            locked.Dispose();
            await sync.OnActivatedAsync();
            Require(sync.ReadFailed && !sync.PreferAutomatic, "Cancelled retry ran on activation");
            await sync.CheckAccessAsync(interactive: true);
            Require(sync.Connected && !sync.Automatic && sync.PendingCount == 1 && mock.calls.Count == 0,
                "Manual recovery wrote pending terms");
            mock.replies.Enqueue((Query, 0, ""));
            await sync.SyncAsync(false);
            Require(sync.Connected && !sync.ReadFailed && sync.Message.Contains("中断") && sync.PendingCount == 1,
                "Network failure invalidated credentials");
        }
        using (var locked = Lock())
        {
            var mock = Mock();
            using var sync = new MaiMemoSync(book, folder, mock);
            Require(sync.ReadFailed && sync.PreferenceKnown && !sync.PreferAutomatic, "Manual preference lost at restart");
            locked.Dispose();
            mock.replies.Enqueue((Query, 200, Vocabulary));
            mock.replies.Enqueue((Records, 200, """{"records":[{"voc_id":"1"}]}"""));
            await sync.SetAutomaticAsync(true);
            Require(sync.Automatic && sync.PendingCount == 0 && mock.calls.SequenceEqual([Query, Records]), "Toggle did not recover");
            await sync.DisconnectAsync();
            Require(!File.Exists(file + ".auto") && book.Entries.Count == 2, "Disconnect left preferences or removed entries");
        }
        Console.WriteLine("PASS persistent lock, empty activation, cancellation, manual restart, network interruption and toggle recovery");
    }
}
