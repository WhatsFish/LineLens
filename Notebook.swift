import SwiftUI
import SQLite3

struct NotebookEntry: Identifiable, Codable, Equatable {
    var id = UUID()
    var created = Date()
    var kind: String
    var expression: String
    var meaning: String
    var sentence: String
    var translation: String
    var sections: [LearningCard.Section]
    var note = ""
    var pending = false

    var term: String { expression.lowercased() }
    var key: [String] { [kind, term, sentence] }
    var eligible: Bool { ["词汇", "短语", "搭配"].contains(kind) }
    var details: String { sections.flatMap { [$0.title] + $0.rows }.joined(separator: "\n") }
    func matches(_ query: String) -> Bool {
        query.isEmpty || [expression, meaning, sentence, translation, note].contains { $0.localizedCaseInsensitiveContains(query) }
    }
    func validate() throws {
        guard !expression.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty,
              !sentence.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty,
              !expression.contains(where: { $0.isNewline || $0 == "\t" }), !expression.hasPrefix("#") else {
            throw Issue("请填写单行表达和原句，表达不能以 # 开头。")
        }
    }
}

struct NotebookData: Codable, Equatable {
    var version = 1
    var entries: [NotebookEntry] = []
    var imported: Set<String> = []

    func terms(_ items: [NotebookEntry], newOnly: Bool) -> [String] {
        var seen = newOnly ? imported : []
        return items.compactMap { item in
            guard item.eligible, seen.insert(item.term).inserted else { return nil }
            return item.expression
        }
    }
}

// Keep individual entries and the confirmed MaiMemo vocabulary in separate tables.
@MainActor final class Notebook: ObservableObject {
    @Published private(set) var data = NotebookData()
    @Published var error: String?
    var entries: [NotebookEntry] { data.entries }
    private var db: OpaquePointer?
    private let encoder = JSONEncoder()
    private let decoder = JSONDecoder()
    private var revision: Int32 = 0

    init(url: URL = URL.applicationSupportDirectory.appending(path: "LineLens/Notebook.sqlite")) {
        encoder.dateEncodingStrategy = .iso8601
        decoder.dateDecodingStrategy = .iso8601
        do {
            try FileManager.default.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
            guard sqlite3_open(url.path, &db) == SQLITE_OK else { throw databaseError }
            sqlite3_busy_timeout(db, 500)
            try execute("CREATE TABLE IF NOT EXISTS entries_v1 (id TEXT PRIMARY KEY, payload TEXT NOT NULL)")
            try execute("CREATE TABLE IF NOT EXISTS maimemo (term TEXT PRIMARY KEY)")
            try reload()
        } catch {
            self.error = error.localizedDescription
            sqlite3_close(db)
            db = nil
        }
    }
    deinit { sqlite3_close(db) }

    private var databaseError: Issue { Issue("单词本读写失败，" + String(cString: sqlite3_errmsg(db))) }
    private func execute(_ sql: String, _ values: [String] = [], row: ((String) throws -> Void)? = nil) throws {
        var statement: OpaquePointer?
        guard sqlite3_prepare_v2(db, sql, -1, &statement, nil) == SQLITE_OK else { throw databaseError }
        defer { sqlite3_finalize(statement) }
        for (index, value) in values.enumerated() {
            let transient = unsafeBitCast(-1, to: sqlite3_destructor_type.self)
            guard sqlite3_bind_text(statement, Int32(index + 1), value, -1, transient) == SQLITE_OK else { throw databaseError }
        }
        while true {
            let status = sqlite3_step(statement)
            if status == SQLITE_DONE { return }
            guard status == SQLITE_ROW, let text = sqlite3_column_text(statement, 0) else { throw databaseError }
            try row?(String(cString: text))
        }
    }
    private func reload() throws {
        var snapshot = NotebookData()
        try execute("PRAGMA data_version") { self.revision = Int32($0) ?? 0 }
        try execute("SELECT payload FROM entries_v1 ORDER BY rowid DESC") { value in
            snapshot.entries.append(try self.decoder.decode(NotebookEntry.self, from: Data(value.utf8)))
        }
        snapshot.entries.sort { $0.created > $1.created }
        try execute("SELECT term FROM maimemo") { snapshot.imported.insert($0) }
        data = snapshot
    }
    @discardableResult func perform(_ operation: () throws -> Void) -> Bool {
        do {
            try operation()
            return true
        } catch {
            self.error = error.localizedDescription
            return false
        }
    }
    private func change(_ edit: (inout NotebookData) throws -> Void) throws {
        guard db != nil else { throw Issue("无法打开单词本，请检查本地存储后重启。") }
        var next = data
        try edit(&next)
        try execute("BEGIN IMMEDIATE")
        do {
            var current: Int32 = 0
            try execute("PRAGMA data_version") { current = Int32($0) ?? 0 }
            if current != revision {
                try reload()
                throw Issue("单词本已在其他窗口更新，已重新载入，请重试。")
            }
            let old = Dictionary(uniqueKeysWithValues: entries.map { ($0.id, $0) })
            for id in Set(old.keys).subtracting(next.entries.map(\.id)) {
                try execute("DELETE FROM entries_v1 WHERE id=?", [id.uuidString])
            }
            for entry in next.entries where old[entry.id] != entry {
                try entry.validate()
                let value = String(decoding: try encoder.encode(entry), as: UTF8.self)
                try execute("INSERT OR REPLACE INTO entries_v1 VALUES (?,?)", [entry.id.uuidString, value])
            }
            for term in next.imported.subtracting(data.imported) {
                try execute("INSERT INTO maimemo VALUES (?)", [term])
            }
            for term in data.imported.subtracting(next.imported) {
                try execute("DELETE FROM maimemo WHERE term=?", [term])
            }
            try execute("COMMIT")
            data = next
        } catch {
            try? execute("ROLLBACK")
            throw error
        }
    }
    func save(_ item: NotebookEntry) throws {
        guard !entries.contains(where: { $0.key == item.key && $0.id != item.id }) else { throw Issue("这个原句中已经收藏过该表达。") }
        try change { snapshot in
            if let index = snapshot.entries.firstIndex(where: { $0.id == item.id }) {
                snapshot.entries[index] = item
            } else {
                snapshot.entries.insert(item, at: 0)
            }
        }
    }
    func remove(_ ids: Set<UUID>) throws {
        try change { $0.entries.removeAll { ids.contains($0.id) } }
    }
    func mark(_ terms: [String], imported: Bool) throws {
        let keys = terms.map { $0.lowercased() }
        try change {
            if imported { $0.imported.formUnion(keys) }
            else { $0.imported.subtract(keys) }
        }
    }
    func complete(_ item: NotebookEntry) {
        guard var saved = entries.first(where: { $0.pending && $0.key == item.key }) else { return }
        saved.sections = item.sections
        saved.meaning = item.meaning
        saved.translation = item.translation
        saved.pending = false
        perform { try save(saved) }
    }
    func backup() throws -> Data { try encoder.encode(data) }
    func restore(_ bytes: Data) throws -> Int {
        let backup = try decoder.decode(NotebookData.self, from: bytes)
        guard backup.version == 1 else { throw Issue("无法识别这个备份版本。") }
        var ids = Set(entries.map(\.id))
        var keys = Set(entries.map(\.key))
        let additions = backup.entries.filter { ids.insert($0.id).inserted && keys.insert($0.key).inserted }
        try change {
            $0.entries.append(contentsOf: additions)
            $0.entries.sort { $0.created > $1.created }
            $0.imported.formUnion(backup.imported)
        }
        return additions.count
    }
}

enum NotebookExport {
    static func anki(_ entries: [NotebookEntry]) -> String {
        func html(_ text: String) -> String {
            text.replacingOccurrences(of: "&", with: "&amp;")
                .replacingOccurrences(of: "<", with: "&lt;")
                .replacingOccurrences(of: ">", with: "&gt;")
                .replacingOccurrences(of: "\"", with: "&quot;")
                .replacingOccurrences(of: "\t", with: " ")
                .components(separatedBy: .newlines).joined(separator: "<br>")
        }
        let header = "#separator:Tab\n#html:true\n#tags column:3\n#columns:Front\tBack\tTags\n"
        return header + entries.map { item in
            let front = "<b>" + html(item.expression) + "</b><br><br>" + html(item.sentence)
            let back = [item.meaning, item.translation, item.note, item.details].filter { !$0.isEmpty }.map(html).joined(separator: "<br><br>")
            return [front, back, "LineLens " + html(item.kind)].joined(separator: "\t")
        }.joined(separator: "\n") + "\n"
    }
    static func csv(_ entries: [NotebookEntry]) -> String {
        func field(_ value: String) -> String {
            "\"" + value.replacingOccurrences(of: "\"", with: "\"\"") + "\""
        }
        return "\u{feff}类型,表达,释义,台词,翻译,笔记,详解\r\n" + entries.map { item in
            [item.kind, item.expression, item.meaning, item.sentence, item.translation, item.note, item.details]
                .map(field).joined(separator: ",")
        }.joined(separator: "\r\n")
    }
}
