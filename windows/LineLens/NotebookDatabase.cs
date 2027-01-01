using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace LineLens;

// Use Windows SQLite for both the writable notebook and the read-only bundled dictionary.
internal abstract class SqliteDatabase : IDisposable
{
    private readonly string name;
    private const string Library = "winsqlite3.dll";
    private readonly nint db;
    [DllImport(Library, CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int sqlite3_open16(string path, out nint db);
    [DllImport(Library)] private static extern int sqlite3_open_v2(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string path, out nint db, int flags, nint vfs);
    [DllImport(Library)] private static extern int sqlite3_close(nint db);
    [DllImport(Library)] private static extern int sqlite3_busy_timeout(nint db, int ms);
    [DllImport(Library, CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int sqlite3_prepare16_v2(nint db, string sql, int bytes, out nint statement, nint tail);
    [DllImport(Library, CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int sqlite3_bind_text16(nint statement, int index, string value, int bytes, nint destructor);
    [DllImport(Library)] private static extern int sqlite3_step(nint statement);
    [DllImport(Library)] private static extern int sqlite3_bind_blob(nint statement, int index, byte[] value, int bytes, nint destructor);
    [DllImport(Library)] private static extern nint sqlite3_column_blob(nint statement, int index);
    [DllImport(Library)] private static extern int sqlite3_column_bytes(nint statement, int index);
    [DllImport(Library)] private static extern nint sqlite3_column_text16(nint statement, int index);
    [DllImport(Library)] private static extern int sqlite3_finalize(nint statement);

    protected SqliteDatabase(string path, string name, bool readOnly)
    {
        this.name = name;
        const int sqliteOpenReadOnly = 1;
        if (!readOnly) Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        int status = readOnly ? sqlite3_open_v2(path, out db, sqliteOpenReadOnly, 0) : sqlite3_open16(path, out db);
        if (status != 0)
        {
            if (db != 0) sqlite3_close(db);
            throw new StudyException($"无法打开本地{name}（SQLite {status}）。");
        }
        sqlite3_busy_timeout(db, 500);
    }

    public void Dispose() => sqlite3_close(db);

    protected List<string> Execute(string sql, params string[] values) => ExecuteStatement(sql, values);

    protected List<string> ExecuteStatement(string sql, string[] values, byte[]? blob = null, Action<byte[]>? read = null)
    {
        void Check(int status)
        {
            if (status != 0) throw new StudyException($"{name}读写失败（SQLite {status}），请重试。");
        }
        Check(sqlite3_prepare16_v2(db, sql, -1, out var stmt, 0));
        try
        {
            for (int i = 0; i < values.Length; i++) Check(sqlite3_bind_text16(stmt, i + 1, values[i], -1, -1));
            if (blob != null) Check(sqlite3_bind_blob(stmt, values.Length + 1, blob, blob.Length, -1));
            List<string> result = [];
            int status;
            while ((status = sqlite3_step(stmt)) == 100)
            {
                result.Add(Marshal.PtrToStringUni(sqlite3_column_text16(stmt, 0)) ?? throw new JsonException());
                if (read == null) continue;
                var bytes = new byte[sqlite3_column_bytes(stmt, 1)];
                Marshal.Copy(sqlite3_column_blob(stmt, 1), bytes, 0, bytes.Length);
                read(bytes);
            }
            if (status != 101) Check(status);
            return result;
        }
        finally { sqlite3_finalize(stmt); }
    }
}

internal sealed class NotebookDatabase(string path) : SqliteDatabase(path, "单词本", readOnly: false)
{
    private int Revision => int.Parse(Execute("SELECT revision FROM local_revision").Single());

    internal static (string Source, byte[] Jpeg)? LoadStill(string path, Guid id)
    {
        using var store = new NotebookDatabase(path);
        byte[]? jpeg = null;
        var source = store.ExecuteStatement("SELECT source,jpeg FROM stills WHERE id=?", [id.ToString()], read: bytes => jpeg = bytes);
        return jpeg == null ? null : (source.Single(), jpeg);
    }

    internal static (NotebookEntry[], HashSet<string>, Dictionary<string, string>, Dictionary<Guid, Guid>, int) Read(string path)
    {
        using var store = new NotebookDatabase(path);
        store.Execute("BEGIN IMMEDIATE");
        store.Execute("CREATE TABLE IF NOT EXISTS entries_v1 (id TEXT PRIMARY KEY, payload TEXT NOT NULL)");
        store.Execute("CREATE TABLE IF NOT EXISTS maimemo (term TEXT PRIMARY KEY)");
        store.Execute("CREATE TABLE IF NOT EXISTS maimemo_matches (term TEXT PRIMARY KEY, spelling TEXT NOT NULL)");
        store.Execute("CREATE TABLE IF NOT EXISTS stills (id TEXT PRIMARY KEY, source TEXT NOT NULL, jpeg BLOB NOT NULL)");
        store.Execute("CREATE TABLE IF NOT EXISTS entry_stills (entry TEXT PRIMARY KEY, still TEXT NOT NULL)");
        store.Execute("CREATE TABLE IF NOT EXISTS local_revision (revision INTEGER NOT NULL)");
        store.Execute("INSERT INTO local_revision SELECT 0 WHERE NOT EXISTS(SELECT 1 FROM local_revision)");
        var revision = store.Revision;
        var entries = store.Execute("SELECT payload FROM entries_v1 ORDER BY rowid DESC")
            .Select(s => JsonSerializer.Deserialize<NotebookEntry>(s, NotebookExchange.Json) ?? throw new JsonException())
            .OrderByDescending(e => e.Created).ToArray();
        foreach (var entry in entries) entry.Validate();
        var imported = store.Execute("SELECT term FROM maimemo").ToHashSet();
        var matches = store.Execute("SELECT term || char(10) || spelling FROM maimemo_matches")
            .Select(row => row.Split('\n', 2)).ToDictionary(p => p[0], p => p[1]);
        var links = store.Execute("SELECT entry || ':' || still FROM entry_stills JOIN entries_v1 ON entry=entries_v1.id")
            .Select(row => row.Split(':')).ToDictionary(p => Guid.Parse(p[0]), p => Guid.Parse(p[1]));
        store.Execute("COMMIT");
        return (entries, imported, matches, links, revision);
    }

    internal static bool Write(string path, int revision, IReadOnlyList<NotebookEntry> previous,
        List<NotebookEntry> next, IReadOnlySet<string> synced, HashSet<string> imported,
        IReadOnlyDictionary<string, string> previousMatches, Dictionary<string, string> matches,
        IReadOnlyDictionary<Guid, Guid> previousLinks, Dictionary<Guid, Guid> links, SavedStill? attachment)
    {
        using var store = new NotebookDatabase(path);
        store.Execute("BEGIN IMMEDIATE");
        // Closing a connection without COMMIT rolls back stale or failed edits.
        if (store.Revision != revision) return false;
        var old = previous.ToDictionary(e => e.Id);
        foreach (var entry in next)
        {
            if (old.Remove(entry.Id, out var existing) && existing == entry) continue;
            store.Execute("INSERT OR REPLACE INTO entries_v1 VALUES (?,?)", entry.Id.ToString(), JsonSerializer.Serialize(entry, NotebookExchange.Json));
        }
        foreach (var id in old.Keys) store.Execute("DELETE FROM entries_v1 WHERE id=?", id.ToString());
        foreach (var term in imported.Except(synced)) store.Execute("INSERT INTO maimemo VALUES (?)", term);
        foreach (var term in synced.Except(imported)) store.Execute("DELETE FROM maimemo WHERE term=?", term);
        foreach (var term in previousMatches.Keys.Except(matches.Keys))
            store.Execute("DELETE FROM maimemo_matches WHERE term=?", term);
        foreach (var (term, spelling) in matches.Except(previousMatches))
            store.Execute("INSERT OR REPLACE INTO maimemo_matches VALUES (?,?)", term, spelling);
        if (attachment != null)
            store.ExecuteStatement("INSERT OR IGNORE INTO stills VALUES (?,?,?)", [attachment.Id.ToString(), attachment.Source], attachment.Jpeg);
        foreach (var id in previousLinks.Keys.Except(links.Keys))
            store.Execute("DELETE FROM entry_stills WHERE entry=?", id.ToString());
        foreach (var (entry, still) in links.Except(previousLinks))
            store.Execute("INSERT OR REPLACE INTO entry_stills VALUES (?,?)", entry.ToString(), still.ToString());
        if (previousLinks.Except(links).Any())
            store.Execute("DELETE FROM stills WHERE id NOT IN (SELECT still FROM entry_stills)");
        store.Execute("UPDATE local_revision SET revision = revision + 1");
        store.Execute("COMMIT");
        return true;
    }
}
