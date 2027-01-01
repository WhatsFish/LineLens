using System.IO;
using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LineLens;

internal sealed record NotebookEntry(Guid Id, DateTimeOffset Created, string Kind, string Expression, string Meaning,
    string Sentence, string Translation, IReadOnlyList<StudySection> Sections, string Note, bool Pending,
    string? OriginalWord = null, int? WordIndex = null)
{
    [JsonIgnore] public string Term => Expression.ToLowerInvariant();
    [JsonIgnore] public (string Kind, string Term, string Sentence, int? WordIndex) Key => (Kind, Term, Sentence, WordIndex);
    [JsonIgnore] public bool Eligible => Kind is "词汇" or "搭配" or "短语";
    [JsonIgnore] public string Details => string.Join('\n', Sections.SelectMany(s => s.Rows.Prepend(s.Title)));

    public static NotebookEntry Create(StudyTopic topic, string sentence, string translation = "",
        IReadOnlyList<StudySection>? sections = null, bool pending = true, int? wordIndex = null)
    {
        // Legacy bookmarks and unpositioned topics refer to the first occurrence.
        if (wordIndex is int index)
        {
            var matches = WordLookup.Tokens(sentence).Where(t => t.Word.Equals(topic.Expression, StringComparison.OrdinalIgnoreCase));
            if (matches.FirstOrDefault()?.Index == index) wordIndex = null;
            else if (!matches.Any(t => t.Index == index)) throw new StudyException("收藏的单词位置与英文原句不符。");
        }
        var form = sections?.FirstOrDefault(s => s.Title == "音标与词性")?.Rows.FirstOrDefault() ?? "";
        return new(Guid.NewGuid(), DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds()), topic.Kind,
            EnglishForms.Bookmark(topic, sentence, form, wordIndex),
            topic.Meaning, sentence, translation, sections ?? [], "", pending,
            topic.Kind == "词汇" ? topic.Expression : null, wordIndex);
    }

    public bool Matches(string query) => query.Length == 0 || new[] { Expression, Meaning, Sentence, Translation, Note }
        .Any(text => text.Contains(query, StringComparison.OrdinalIgnoreCase));

    public void Validate()
    {
        if (Id == Guid.Empty || Created == default || Kind is not ("词汇" or "短语" or "搭配" or "句式" or "语境") ||
            string.IsNullOrWhiteSpace(Expression) || string.IsNullOrWhiteSpace(Sentence) ||
            Expression.Any(char.IsControl) || Expression.TrimStart().StartsWith('#') ||
            Meaning == null || Translation == null || Note == null || Sections == null ||
            Sections.Any(s => s?.Title == null || s.Rows == null || s.Rows.Any(row => row == null)))
            throw new StudyException("收藏内容无效。请检查类型、单行表达和英文原句，表达不能以 # 开头。");
        if (WordIndex is int index && (Kind != "词汇" || OriginalWord == null ||
            !WordLookup.Tokens(Sentence).Where(t => t.Word.Equals(OriginalWord, StringComparison.OrdinalIgnoreCase))
                .Skip(1).Any(t => t.Index == index)))
            throw new StudyException("收藏的单词位置与英文原句不符。");
    }
}

internal static class NotebookExchange
{
    private sealed record NotebookData(int Version, NotebookEntry[] Entries, string[] Imported);
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        AllowDuplicateProperties = false
    };

    public static string Backup(IEnumerable<NotebookEntry> entries) =>
        JsonSerializer.Serialize(new NotebookData(1, entries.Select(e => e with
        {
            Created = DateTimeOffset.FromUnixTimeSeconds(e.Created.ToUnixTimeSeconds())
        }).ToArray(), []), Json);

    public static NotebookEntry[] Read(string json)
    {
        try
        {
            var data = JsonSerializer.Deserialize<NotebookData>(json, Json);
            if (data is not { Version: 1, Entries: not null }) throw new StudyException("无法识别这个备份版本。");
            foreach (var entry in data.Entries)
            {
                if (entry == null) throw new StudyException("备份中有空白记录。");
                entry.Validate();
            }
            return data.Entries;
        }
        catch (JsonException) { throw new StudyException("无法读取备份，请选择有效的 LineLens JSON 文件。"); }
    }

    public static string Anki(IEnumerable<NotebookEntry> items)
    {
        static string Html(string value) => WebUtility.HtmlEncode(value).Replace('\t', ' ').ReplaceLineEndings("<br>");
        return "#separator:Tab\n#html:true\n#tags column:3\n#columns:Front\tBack\tTags\n" + string.Join('\n', items.Select(item =>
        {
            var back = string.Join("<br><br>", new[] { item.Meaning, item.Translation, item.Note, item.Details }
                .Where(s => s.Length > 0).Select(Html));
            return $"<b>{Html(item.Expression)}</b><br><br>{Html(item.Sentence)}\t{back}\tLineLens {item.Kind}";
        })) + "\n";
    }

    public static string Csv(IEnumerable<NotebookEntry> items)
    {
        static string Field(string value)
        {
            if (value.TrimStart() is [var prefix, ..] && "=+-@".Contains(prefix)) value = "'" + value;
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }
        return "\uFEFF类型,表达,释义,台词,翻译,笔记,详解\r\n" + string.Join("\r\n", items.Select(item =>
            string.Join(',', new[] { item.Kind, item.Expression, item.Meaning, item.Sentence, item.Translation,
                item.Note, item.Details }.Select(Field))));
    }
}

internal sealed class Notebook(string? path)
{
    private readonly SemaphoreSlim gate = new(1);
    internal bool Busy => gate.CurrentCount == 0;
    private int revision;
    private bool loaded;
    public IReadOnlyList<NotebookEntry> Entries { get; private set; } = [];
    public IReadOnlySet<string> Imported { get; private set; } = new HashSet<string>();
    public IReadOnlyDictionary<string, string> MatchedSpellings { get; private set; } = new Dictionary<string, string>();
    public IReadOnlyDictionary<Guid, Guid> Stills { get; private set; } = new Dictionary<Guid, Guid>();
    private readonly Dictionary<Guid, object> pendingStills = [];
    public Task<(string Source, byte[] Jpeg)?> LoadStillAsync(Guid id) =>
        Task.Run(() => path == null ? null : NotebookDatabase.LoadStill(path, id));
    public event Action? Changed;
    public NotebookEntry? Find(NotebookEntry entry) => Entries.FirstOrDefault(e => SamePoint(e, entry));
    private static bool SamePoint(NotebookEntry saved, NotebookEntry detail) => saved.Key == detail.Key ||
        saved.Kind == "词汇" && detail.Kind == saved.Kind && saved.Sentence == detail.Sentence && saved.WordIndex == detail.WordIndex &&
        saved.OriginalWord != null && string.Equals(saved.OriginalWord, detail.OriginalWord, StringComparison.OrdinalIgnoreCase);
    public IEnumerable<string> Terms => Entries.Where(e => e.Eligible).Select(e => e.Term).Distinct();

    public Task InitializeAsync() => Change(null);

    public async Task SaveAsync(NotebookEntry item, CaptionStill? still = null)
    {
        var ticket = still == null || path == null ? null : new object();
        await Change((entries, _) => Save(entries, item), saved: () =>
        {
            if (ticket != null) pendingStills[item.Id] = ticket;
        });
        if (ticket == null || still == null) return;
        var jpeg = await still.Jpeg;
        await Change((_, _) => { }, picture: links =>
        {
            // A deleted and re-starred item can have exactly the same entry and frame IDs.
            if (pendingStills.GetValueOrDefault(item.Id) != ticket) return;
            pendingStills.Remove(item.Id);
            if (jpeg != null && !still.Disabled.IsCancellationRequested) links[item.Id] = still.Id;
        }, attachment: jpeg == null ? null : new(still.Id, still.Source, jpeg));
    }

    private static void Save(List<NotebookEntry> entries, NotebookEntry item)
    {
        item.Validate();
        if (entries.Any(e => e.Key == item.Key && e.Id != item.Id)) throw new StudyException("这个原句中已经收藏过该表达。");
        int index = entries.FindIndex(e => e.Id == item.Id);
        if (index < 0) entries.Insert(0, item);
        else
        {
            var old = entries[index];
            entries[index] = item with
            {
                Pending = old.Pending && old.Key == item.Key && old.Meaning == item.Meaning && old.Translation == item.Translation,
                Sections = old.Sections,
                OriginalWord = old.OriginalWord ?? (item.Kind == "词汇" ? old.Expression : null)
            };
        }
    }

    public Task RemoveAsync(IReadOnlySet<Guid> ids) => Change((entries, _) => entries.RemoveAll(e => ids.Contains(e.Id)),
        picture: links => { foreach (var id in ids) Unlink(links, id); });

    public Task RemoveStillAsync(Guid id) => Change((_, _) => { }, picture: links => Unlink(links, id));

    private void Unlink(Dictionary<Guid, Guid> links, Guid id)
    {
        pendingStills.Remove(id);
        links.Remove(id);
    }

    public Task CompleteAsync(NotebookEntry detail) =>
        loaded && gate.CurrentCount == 1 && !Entries.Any(e => e.Pending && SamePoint(e, detail)) ? Task.CompletedTask : Change((entries, _) =>
    {
        int index = entries.FindIndex(e => e.Pending && SamePoint(e, detail));
        if (index < 0) return;
        var old = entries[index];
        entries[index] = old with { Pending = false, Sections = detail.Sections, Meaning = detail.Meaning,
            Expression = old.Key != detail.Key && !entries.Any(e => e.Key == detail.Key) ? detail.Expression : old.Expression,
            Translation = detail.Translation.Length == 0 ? old.Translation : detail.Translation };
    });

    public Task ReconcileAsync(IEnumerable<string> checkedTerms, IEnumerable<string> confirmed,
        IReadOnlyDictionary<string, string>? spellings = null) => Change((_, imported) =>
    {
        imported.ExceptWith(checkedTerms);
        imported.UnionWith(confirmed.Select(t => t.ToLowerInvariant()));
    }, matches =>
    {
        foreach (var term in checkedTerms) matches.Remove(term);
        foreach (var term in confirmed)
            if (spellings != null && spellings[term].ToLowerInvariant() != term) matches[term] = spellings[term];
    });

    public async Task<int> RestoreAsync(string json)
    {
        var incoming = await Task.Run(() => NotebookExchange.Read(json));
        int added = 0;
        await Change((entries, imported) =>
        {
            var ids = entries.Select(e => e.Id).ToHashSet();
            var keys = entries.Select(e => e.Key).ToHashSet();
            var legacyKeys = incoming.Select(e => e.Key).ToHashSet();
            legacyKeys.UnionWith(keys);
            foreach (var original in incoming)
            {
                if (ids.Contains(original.Id) || keys.Contains(original.Key)) continue;
                var item = original;
                if (item.Kind == "词汇" && item.OriginalWord == null && !imported.Contains(item.Term))
                {
                    var normalized = item with { OriginalWord = item.Expression,
                        Expression = EnglishForms.Bookmark(new(item.Kind, item.Expression, item.Meaning), item.Sentence) };
                    item = normalized.Key == item.Key || legacyKeys.Add(normalized.Key)
                        ? normalized : item with { OriginalWord = item.Expression };
                }
                if (ids.Contains(item.Id) || !keys.Add(item.Key)) continue;
                ids.Add(item.Id);
                entries.Add(item);
                added++;
            }
            entries.Sort((a, b) => b.Created.CompareTo(a.Created));
        });
        return added;
    }

    // Serialize mutations, but keep disk access and JSON work off the dispatcher.
    private async Task Change(Action<List<NotebookEntry>, HashSet<string>>? update,
        Action<Dictionary<string, string>>? reconcile = null, Action? saved = null,
        Action<Dictionary<Guid, Guid>>? picture = null, SavedStill? attachment = null)
    {
        await gate.WaitAsync();
        try
        {
            if (!loaded)
            {
                if (path != null) (Entries, Imported, MatchedSpellings, Stills, revision) = await Task.Run(() => NotebookDatabase.Read(path));
                loaded = true;
                Changed?.Invoke();
            }
            if (update == null) return;
            var (next, imported) = await Task.Run(() =>
            {
                var items = Entries.ToList();
                var terms = Imported.ToHashSet();
                update(items, terms);
                return (items, terms);
            });
            var matches = MatchedSpellings.ToDictionary();
            reconcile?.Invoke(matches);
            var links = Stills.ToDictionary();
            picture?.Invoke(links);
            if (next.SequenceEqual(Entries) && imported.SetEquals(Imported) && matches.Count == MatchedSpellings.Count &&
                !matches.Except(MatchedSpellings).Any() && links.Count == Stills.Count && !links.Except(Stills).Any()) return;
            if (path != null)
            {
                if (!await Task.Run(() => NotebookDatabase.Write(path, revision, Entries, next, Imported, imported,
                    MatchedSpellings, matches, Stills, links, attachment)))
                {
                    pendingStills.Clear();
                    (Entries, Imported, MatchedSpellings, Stills, revision) = await Task.Run(() => NotebookDatabase.Read(path));
                    Changed?.Invoke();
                    throw new StudyException("单词本已在其他窗口更新，已重新载入，请重试。");
                }
                revision++;
            }
            Entries = next;
            Imported = imported;
            MatchedSpellings = matches;
            Stills = links;
            saved?.Invoke();
            Changed?.Invoke();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        { throw new StudyException("无法读写本地单词本，请检查存储空间、文件权限和数据格式。"); }
        finally { gate.Release(); }
    }
}
