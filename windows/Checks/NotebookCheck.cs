using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows.Media.Imaging;
using LineLens;
using static StudyCheck;

internal static class NotebookCheck
{
    public static async Task RunAsync()
    {
        foreach (var (word, source, expected) in new[]
        {
            ("wonders", "He wonders why.", "wonder"), ("children", "The children laughed.", "child"),
            ("lives", "He lives here.", "live"), ("lives", "They saved many lives.", "life"),
            ("went", "She went home.", "go"), ("studied", "She studied law.", "study"),
            ("running", "They were running.", "run"), ("taken", "These were taken.", "take"),
            ("logistics", "He consults on logistics.", "logistics"), ("news", "I read the news.", "news"),
            ("interested", "They are interested.", "interested"), ("FBI", "The FBI arrived.", "FBI"),
            ("vendettas", "But you've let personal vendettas", "vendetta"),
            ("morning", "The meeting starts this morning.", "morning"), ("meeting", "The meeting starts this morning.", "meeting"),
            ("feed", "Check the feed.", "feed"), ("need", "They need help.", "need"), ("red", "It is red.", "red"),
            ("gas", "Turn off the gas.", "gas"), ("this", "Try this.", "this"), ("serious", "Are you serious?", "serious"),
            ("regulations", "We started digging into regulations.", "regulation")
        })
            Require(EnglishForms.Bookmark(new("词汇", word, ""), source) == expected, source);
        foreach (var (phrase, expected) in new[]
        {
            ("Looked up to", "look up to"), ("looks up to", "look up to"), ("took advantage of", "take advantage of"),
            ("made a copy", "make a copy"), ("practicing attorneys", "practicing attorneys"), ("used to", "used to"),
            ("the straw that broke the camel’s back", "the straw that broke the camel’s back"),
            ("deferred to", "defer to"), ("digging into", "dig into")
        })
            Require(EnglishForms.Bookmark(new("短语", phrase, ""), phrase) == expected, phrase);

        var folder = Directory.CreateTempSubdirectory("LineLens-book-");
        try
        {
            await CheckStills(folder.FullName);
            var path = Path.Combine(folder.FullName, "单词本.sqlite");
            var book = new Notebook(path);
            await book.InitializeAsync();
            var word = NotebookEntry.Create(new("词汇", "wonders", "想知道"), "He wonders why.");
            await book.SaveAsync(word);
            await book.CompleteAsync(word with { Meaning = "想弄清楚", Translation = "他想知道为什么。",
                Sections = [new("本句用法", ["wonder why", "**想知道**原因"])] });
            Require(book.Entries.Single() is { Pending: false, Expression: "wonder", OriginalWord: "wonders", Sections.Count: 1 },
                "Missing streamed completion");
            var edited = word with { Id = Guid.NewGuid(), Sentence = "She wonders why." };
            await book.SaveAsync(edited);
            await book.SaveAsync(edited with { Meaning = "个人释义", Note = "A & B\t<test>\n第二行" });
            await book.CompleteAsync(edited with { Meaning = "迟到" });
            Require(book.Entries.Count(e => e.Matches("个人")) == 1 && book.Terms.Single() == "wonder", "Per-sentence identity");
            try { await book.SaveAsync(word with { Id = Guid.NewGuid(), Expression = "WONDER" }); throw new Exception("Duplicate accepted"); }
            catch (StudyException) { }
            await book.ReconcileAsync([], ["wonder"]);
            var reopened = new Notebook(path);
            await reopened.InitializeAsync();
            Require(reopened.Entries.Count == 2 && reopened.Imported.Contains("wonder"), "Persistence");
            string backup = NotebookExchange.Backup(book.Entries);
            using var data = JsonDocument.Parse(backup);
            var entry = data.RootElement.GetProperty("entries")[0];
            Require(data.RootElement.GetProperty("imported").GetArrayLength() == 0 && entry.GetProperty("originalWord").GetString() == "wonders" &&
                !entry.TryGetProperty("key", out _) && !backup.Contains("\"page\""), "Invalid v1 shape");
            var anki = NotebookExchange.Anki(book.Entries);
            Require(anki.Contains("A &amp; B &lt;test&gt;<br>第二行") && anki.Split('\n')[4].Split('\t').Length == 3 &&
                NotebookExchange.Csv(book.Entries).StartsWith("\uFEFF类型,"), "Export shape");
            await book.RemoveAsync(new HashSet<Guid> { word.Id, edited.Id });
            await book.CompleteAsync(word);
            Require(book.Entries.Count == 0 && await book.RestoreAsync(backup) == 2 && await book.RestoreAsync(backup) == 0, "Merge/delete/late update");
            try { await reopened.RemoveAsync(new HashSet<Guid> { word.Id }); throw new Exception("Stale write accepted"); }
            catch (StudyException) { }
            const string mac = """
                {"version":1,"entries":[{"id":"1C85BF6C-8A19-4652-9DF5-AD9DABBBF349","created":"2026-12-01T12:30:00Z","kind":"词汇","expression":"vendettas","meaning":"私人恩怨","sentence":"No personal vendettas.","translation":"","sections":[{"title":"用法","rows":["旧数据"]}],"note":"保留","pending":false}],"imported":["vendetta"]}
                """;
            Require(await book.RestoreAsync(mac) == 1 && !book.Imported.Contains("vendetta") &&
                book.Entries.Single(e => e.Note == "保留").Expression == "vendetta", "Mac fixture was not merged locally");
            var old = word with { Id = Guid.NewGuid(), OriginalWord = null, Expression = "studied",
                Sentence = "I studied and kept studying.", Note = "first" };
            var pair = NotebookExchange.Backup([old, old with { Id = Guid.NewGuid(), Expression = "studying", Note = "second" }]);
            Require(await book.RestoreAsync(pair) == 2 && await book.RestoreAsync(pair) == 0 &&
                book.Entries.Single(e => e.Note == "first").Expression == "study" &&
                book.Entries.Single(e => e.Note == "second").Expression == "studying", "Legacy collision dropped a note");
            Require(EnglishForms.Bookmark(new("词汇", "meeting", ""), "She is meeting us.", "v.") == "meet" &&
                EnglishForms.Bookmark(new("词汇", "meeting", ""), "There is meeting space.", "n.") == "meeting",
                "Part of speech ignored");
            await CheckOccurrences();
            var times = new List<double>();
            for (int i = 0; i < 20; i++)
            {
                var watch = Stopwatch.StartNew();
                await book.SaveAsync(NotebookEntry.Create(new("短语", "looked up to", "敬佩"), $"I looked up to her. {i}"));
                times.Add(watch.Elapsed.TotalMilliseconds);
            }
            times.Sort();
            Console.WriteLine($"PASS serialized local SQLite saves (20 warm, enqueue through commit) median={(times[9] + times[10]) / 2:F2} ms p90={times[17]:F2} ms");
            Console.WriteLine("PASS contextual forms, completion, edit, delete, SQLite reopen/stale writes, Mac v1 merge, Anki and CSV");
        }
        finally { folder.Delete(true); }
    }

    private sealed class LegacyBook(string path) : SqliteDatabase(path, "legacy", false)
    {
        public void Seed(NotebookEntry entry)
        {
            Execute("CREATE TABLE entries_v1 (id TEXT PRIMARY KEY, payload TEXT NOT NULL)");
            Execute("INSERT INTO entries_v1 VALUES (?,?)", entry.Id.ToString(), JsonSerializer.Serialize(entry, NotebookExchange.Json));
        }
    }

    private static async Task CheckStills(string folder)
    {
        var follow = new FollowSession(dataFolder: folder);
        Require(follow.SaveStills, "Unset preference");
        var pixels = new byte[1280 * 720 * 4];
        Require(CaptionStill.Encode(pixels, 1280, 720, null) == null, "Black surface");
        Array.Fill(pixels, (byte)150);
        var jpeg = CaptionStill.Encode(pixels, 1280, 720, null)!;
        var frame = BitmapFrame.Create(new MemoryStream(jpeg));
        Require(frame.PixelWidth == 960 && frame.PixelHeight == 540 && jpeg[0] == 255 && jpeg[1] == 216, "JPEG bounds");
        var crop = CaptionStill.Encode(pixels, 1280, 720, new(200, 390, 300, 30), browser: true)!;
        var web = BitmapFrame.Create(new MemoryStream(crop));
        Require(web.PixelWidth < 800 && Math.Abs(web.PixelWidth * 9 - web.PixelHeight * 16) < 16, "Anchored crop");
        var still = new CaptionStill("Private sample", Task.FromResult<byte[]?>(jpeg));
        var now = DateTimeOffset.Now;
        var history = follow.History;
        history.Record("Let's call it a day.", now, still: still);
        history.Record("Let's call it a day.", now, still: new("other", Task.FromResult<byte[]?>(crop)));
        Require(history.Current?.Still == still, "Repeated frame replaced original");
        for (int i = 0; i < 120; i++) history.Record($"Line {i}.", now.AddSeconds(3 * (i + 1)), still: still);
        Require(history.Lines.Count == 121 && history.Lines[0].Still == null && history.Lines.Count(c => c.Still != null) == 120,
            "History eviction");
        follow.ChooseStills(false);
        Require(history.Lines.All(c => c.Still == null) && !new FollowSession(dataFolder: folder).SaveStills, "Disable and restart");

        var path = Path.Combine(folder, "stills.sqlite");
        const string line = "Let's call it a day.";
        var word = NotebookEntry.Create(new("词汇", "call", "宣布"), line);
        var phrase = NotebookEntry.Create(new("短语", "call it a day", "收工"), line);
        var legacy = NotebookEntry.Create(new("语境", "day", "天"), line);
        using (var db = new LegacyBook(path)) db.Seed(legacy);
        var book = new Notebook(path);
        await Task.WhenAll(book.SaveAsync(word, still), book.SaveAsync(phrase, still));
        book = new Notebook(path);
        await book.InitializeAsync();
        Require(book.Entries.Count == 3 && book.Stills.Count == 2 && book.Stills.Values.Distinct().Single() == still.Id &&
            await book.LoadStillAsync(still.Id) is { } saved && saved.Source == still.Source && saved.Jpeg.SequenceEqual(jpeg),
            "Legacy upgrade, shared blob and restart");
        foreach (var export in new[] { NotebookExchange.Backup(book.Entries), NotebookExchange.Anki(book.Entries), NotebookExchange.Csv(book.Entries) })
            Require(!export.Contains(still.Source) && !export.Contains(still.Id.ToString()) && !export.Contains(Convert.ToBase64String(jpeg)), "Still leaked");
        await book.RemoveStillAsync(word.Id);
        Require(book.Entries.Count == 3 && await book.LoadStillAsync(still.Id) != null, "Shared image lost");
        await book.RemoveAsync(new HashSet<Guid> { word.Id, phrase.Id });
        Require(book.Stills.Count == 0 && await book.LoadStillAsync(still.Id) == null, "Orphaned blob");
        var late = new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = new CaptionStill("late", late.Task);
        var first = book.SaveAsync(word, pending);
        var second = book.SaveAsync(phrase, pending);
        await book.RemoveAsync(new HashSet<Guid> { word.Id });
        await book.RemoveStillAsync(phrase.Id);
        await book.SaveAsync(word);
        late.SetResult(jpeg);
        await Task.WhenAll(first, second);
        Require(book.Stills.Count == 0 && await book.LoadStillAsync(pending.Id) == null && book.Entries.Count == 3,
            "Late write attached to a removed or re-created entry");
        Console.WriteLine("PASS stills: 960x540 JPEG, web crop, black rejection, 120 history, preference, legacy upgrade, sharing, removal, delayed re-star, exports");
    }

    private static async Task CheckOccurrences()
    {
        const string line = "He lives here and saved many lives.";
        var book = new Notebook(null);
        var legacy = NotebookEntry.Create(new("词汇", "lives", "居住"), line);
        var first = NotebookEntry.Create(new("词汇", "lives", "居住"), line, wordIndex: line.IndexOf("lives", StringComparison.Ordinal));
        var second = NotebookEntry.Create(new("词汇", "lives", "生命"), line, wordIndex: line.LastIndexOf("lives", StringComparison.Ordinal));
        await book.SaveAsync(legacy);
        Require(book.Find(first)?.Id == legacy.Id && book.Find(second) == null &&
            first.Expression == "live" && second.Expression == "life", "Legacy or OriginalWord fallback crossed occurrences");
        await book.CompleteAsync(second);
        Require(book.Entries.Single() == legacy, "Wrong occurrence completed the legacy pending save");
        await book.SaveAsync(second);
        await book.CompleteAsync(second with { Expression = "lives", Meaning = "生命（复数）" });
        Require(book.Find(second) is { Pending: false, Meaning: "生命（复数）" } && book.Find(first) == legacy,
            "Same-position OriginalWord fallback did not complete its own entry");
        const string cold = "It was cold, and she got cold feet.";
        var weather = NotebookEntry.Create(new("词汇", "cold", "冷"), cold);
        var idiom = NotebookEntry.Create(new("词汇", "cold", "害怕"), cold, wordIndex: cold.LastIndexOf("cold", StringComparison.Ordinal));
        var json = NotebookExchange.Backup([weather, idiom]);
        Require(await book.RestoreAsync(json) == 2 && await book.RestoreAsync(json) == 0 &&
            book.Find(weather)?.Meaning == "冷" && book.Find(idiom)?.Meaning == "害怕", "v1 merge lost a repeated spelling");
        try { await book.RestoreAsync(NotebookExchange.Backup([idiom with { WordIndex = 1 }])); throw new Exception("Invalid offset accepted"); }
        catch (StudyException) { }
        Console.WriteLine("PASS position-aware normalization, legacy fallback, independent v1 merge and invalid offset rejection");
    }
}
