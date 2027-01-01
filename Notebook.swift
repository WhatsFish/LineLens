import SwiftUI
import SQLite3
import NaturalLanguage
import ImageIO
import UniformTypeIdentifiers

struct SceneInput: Sendable {
    let image: CGImage
    let app: String
    let title: String
    let browser: Bool
    let anchor: CGRect?

    func encode() -> Data? {
        var frame = image
        if browser {
            // Keep the picture above the OCR anchor and avoid browser chrome and sidebars.
            guard let anchor else { return nil }
            let width = CGFloat(image.width), height = CGFloat(image.height)
            let bottom = min(height, height * (1 - anchor.minY + 0.07))
            let available = bottom - height * 0.15
            let cropWidth = min(width * 0.96, available * 16 / 9)
            guard cropWidth >= 240 else { return nil }
            let x = min(width - cropWidth, max(0, anchor.midX * width - cropWidth / 2))
            let h = cropWidth * 9 / 16
            guard let crop = image.cropping(to: CGRect(x: x, y: bottom - h, width: cropWidth, height: h).integral) else { return nil }
            frame = crop
        }
        let scale = min(1, 960 / CGFloat(max(frame.width, frame.height)))
        let w = Int(CGFloat(frame.width) * scale), h = Int(CGFloat(frame.height) * scale)
        guard w > 0, h > 0, let context = CGContext(data: nil, width: w, height: h, bitsPerComponent: 8,
            bytesPerRow: 0, space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGImageAlphaInfo.noneSkipLast.rawValue) else { return nil }
        context.interpolationQuality = .medium
        context.draw(frame, in: CGRect(x: 0, y: 0, width: w, height: h))
        guard let resized = context.makeImage(), let pixels = context.data?.assumingMemoryBound(to: UInt8.self) else { return nil }
        // Ignore black video surfaces even when subtitles or controls are visible at the edges.
        var visible = 0
        for y in 0..<12 {
            for x in 0..<16 {
                let offset = (h * (y + 4) / 20) * context.bytesPerRow + (w * (x + 2) / 20) * 4
                if max(pixels[offset], pixels[offset + 1], pixels[offset + 2]) > 12 { visible += 1 }
            }
        }
        guard visible >= 5 else { return nil }
        let bytes = NSMutableData()
        guard let output = CGImageDestinationCreateWithData(bytes, UTType.jpeg.identifier as CFString, 1, nil) else { return nil }
        CGImageDestinationAddImage(output, resized, [kCGImageDestinationLossyCompressionQuality: 0.76] as CFDictionary)
        guard CGImageDestinationFinalize(output) else { return nil }
        return bytes as Data
    }
}

struct CaptionStill {
    let id = UUID()
    let source: String
    let jpeg: Task<Data?, Never>

    init(_ input: SceneInput) {
        let title = input.title.trimmingCharacters(in: .whitespacesAndNewlines)
        source = title.isEmpty || title.contains("://") || title.hasPrefix("/") ? input.app : String(title.prefix(140))
        jpeg = Task.detached(priority: .utility) { input.encode() }
    }
}

extension LearningCard.Topic {
    var bookmarkExpression: String { bookmarkExpression(in: expression) }

    func bookmarkExpression(in sentence: String, selection: LookupWords.Target? = nil) -> String {
        if pattern != nil { return label }
        if kind == "词汇" { return Self.headword(label, in: sentence, selection: selection) }
        guard kind == "短语" || kind == "搭配" else { return label }
        let words = label.lowercased().split(separator: " ")
        guard words.count >= 2, words[0].allSatisfy(\.isLetter) else { return label }
        let particles = "up down in out on off over through into to at with for away back after around across along from about of".split(separator: " ")
        let hasObject = words.count >= 3 && ["a", "an", "the"].contains(words[1])
        guard particles.contains(words[1]) || hasObject || words.last == "of" else { return label }
        // Some participles and fixed expressions change meaning when lemmatized.
        let fixed = "used interested fed based supposed related known born tired according".split(separator: " ")
        guard !fixed.contains(words[0]) else { return label }

        let prefix = "They "
        let text = prefix + words.joined(separator: " ") + " something."
        let tagger = NLTagger(tagSchemes: [.lexicalClass, .lemma])
        tagger.string = text
        tagger.setLanguage(.english, range: text.startIndex..<text.endIndex)
        let start = text.index(text.startIndex, offsetBy: prefix.count)
        guard tagger.tag(at: start, unit: .word, scheme: .lexicalClass).0 == .verb,
              let verb = tagger.tag(at: start, unit: .word, scheme: .lemma).0?.rawValue,
              !verb.isEmpty, verb.allSatisfy(\.isLetter), verb != words[0] else { return label }
        return verb + label.dropFirst(words[0].count)
    }

    // Tag the original sentence so “lives” can be either live or life.
    static func headword(_ word: String, in sentence: String, selection: LookupWords.Target? = nil) -> String {
        guard word.wholeMatch(of: #/[a-zA-Z]+/#) != nil,
              word != word.uppercased(),
              !["news", "logistics", "physics", "politics", "economics", "series", "species", "goods", "clothes", "scissors", "trousers"].contains(word.lowercased()),
              let range = selection.flatMap({ Range($0.range, in: sentence) }) ?? sentence.range(of: "\\b" + word + "\\b", options: [.regularExpression, .caseInsensitive]) else { return word }
        let tagger = NLTagger(tagSchemes: [.lexicalClass, .lemma, .nameType])
        tagger.string = sentence
        tagger.setLanguage(.english, range: sentence.startIndex..<sentence.endIndex)
        let start = range.lowerBound
        let (role, token) = tagger.tag(at: start, unit: .word, scheme: .lexicalClass)
        guard token == range, role == .noun || role == .verb else { return word }
        if sentence[start].isUppercase {
            let name = tagger.tag(at: start, unit: .word, scheme: .nameType).0
            if name == .personalName || name == .placeName || name == .organizationName { return word }
        }
        guard let lemma = tagger.tag(at: start, unit: .word, scheme: .lemma).0?.rawValue,
              !lemma.isEmpty, lemma.allSatisfy(\.isLetter) else { return word }
        return lemma.lowercased()
    }
}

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
    var originalWord: String?
    // v1 backups omit the first occurrence. Later positions use UTF-16 offsets on both platforms.
    var wordIndex: Int?

    var term: String { expression.lowercased() }
    var key: [String] { [kind, term, sentence, wordIndex.map(String.init) ?? ""] }
    var eligible: Bool { ["词汇", "短语", "搭配"].contains(kind) }
    var details: String { sections.flatMap { [$0.title] + $0.rows }.joined(separator: "\n") }
    func matches(_ query: String) -> Bool {
        query.isEmpty || [expression, meaning, sentence, translation, note].contains { $0.localizedCaseInsensitiveContains(query) }
    }
    func validate() throws {
        if let wordIndex {
            guard kind == "词汇", let originalWord,
                  LookupWords.tokens(in: sentence).filter({ $0.word.lowercased() == originalWord.lowercased() })
                    .dropFirst().contains(where: { $0.range.location == wordIndex }) else {
                throw Issue("收藏的单词位置与英文原句不符。")
            }
        }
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
    var matchedSpellings: [String: String] = [:]
    var stills: [UUID: UUID] = [:]

    // Remote spellings and stills are local. Keep v1 backups portable.
    enum CodingKeys: String, CodingKey { case version, entries, imported }

    // Leave confirmed spellings and explicit edits alone. Keep both notes
    // if a legacy pair would acquire the same key after normalization.
    mutating func resolveLegacyEntries(confirmed: Set<String>, existing: Set<[String]> = []) {
        var keys = existing.union(entries.map(\.key))
        for index in entries.indices {
            var item = entries[index]
            guard item.eligible, item.originalWord == nil, !confirmed.contains(item.term), !existing.contains(item.key) else { continue }
            let topic = LearningCard.Topic(kind: item.kind, expression: item.expression, meaning: item.meaning)
            item.originalWord = item.expression
            if item.kind == "词汇" {
                item.expression = topic.bookmarkExpression(in: item.sentence)
            } else {
                // Only upgrade a literal quote with the same name in its gloss.
                guard let pattern = topic.pattern, topic.meaning != item.meaning,
                      item.sentence.localizedCaseInsensitiveContains(item.expression) else { continue }
                item.expression = pattern
                item.meaning = topic.meaning
            }
            if item.key == entries[index].key || keys.insert(item.key).inserted { entries[index] = item }
        }
    }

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

    init(url: URL? = URL.applicationSupportDirectory.appending(path: "LineLens/Notebook.sqlite")) {
        encoder.dateEncodingStrategy = .iso8601
        decoder.dateDecodingStrategy = .iso8601
        do {
            if let url {
                try FileManager.default.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
            }
            guard sqlite3_open(url?.path ?? ":memory:", &db) == SQLITE_OK else { throw databaseError }
            sqlite3_busy_timeout(db, 500)
            try execute("CREATE TABLE IF NOT EXISTS entries_v1 (id TEXT PRIMARY KEY, payload TEXT NOT NULL)")
            try execute("CREATE TABLE IF NOT EXISTS maimemo (term TEXT PRIMARY KEY)")
            try execute("CREATE TABLE IF NOT EXISTS stills (id TEXT PRIMARY KEY, source TEXT NOT NULL, jpeg BLOB NOT NULL)")
            try execute("CREATE TABLE IF NOT EXISTS entry_stills (entry TEXT PRIMARY KEY, still TEXT NOT NULL)")
            try execute("CREATE TABLE IF NOT EXISTS maimemo_matches (term TEXT PRIMARY KEY, spelling TEXT NOT NULL)")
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
        try execute("SELECT json_array(term, spelling) FROM maimemo_matches JOIN maimemo USING (term)") { value in
            let pair = try self.decoder.decode([String].self, from: Data(value.utf8))
            snapshot.matchedSpellings[pair[0]] = pair[1]
        }
        try execute("SELECT json_array(entry, still) FROM entry_stills JOIN entries_v1 ON entry = entries_v1.id") { value in
            let pair = try self.decoder.decode([UUID].self, from: Data(value.utf8))
            snapshot.stills[pair[0]] = pair[1]
        }
        snapshot.resolveLegacyEntries(confirmed: snapshot.imported)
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
    private func change(attachment: (CaptionStill, Data)? = nil, _ edit: (inout NotebookData) throws -> Void) throws {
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
            for term in data.matchedSpellings.keys where next.matchedSpellings[term] == nil {
                try execute("DELETE FROM maimemo_matches WHERE term=?", [term])
            }
            for (term, spelling) in next.matchedSpellings where data.matchedSpellings[term] != spelling {
                try execute("INSERT OR REPLACE INTO maimemo_matches VALUES (?,?)", [term, spelling])
            }
            if let (still, jpeg) = attachment { try insertStill(still, jpeg: jpeg) }
            if data.stills != next.stills {
                for entry in data.stills.keys where next.stills[entry] == nil {
                    try execute("DELETE FROM entry_stills WHERE entry=?", [entry.uuidString])
                }
                for (entry, still) in next.stills where data.stills[entry] != still {
                    try execute("INSERT OR REPLACE INTO entry_stills VALUES (?,?)", [entry.uuidString, still.uuidString])
                }
                try execute("DELETE FROM stills WHERE id NOT IN (SELECT still FROM entry_stills)")
            }
            try execute("COMMIT")
            data = next
        } catch {
            try? execute("ROLLBACK")
            throw error
        }
    }
    private func insertStill(_ still: CaptionStill, jpeg: Data) throws {
        var statement: OpaquePointer?
        guard sqlite3_prepare_v2(db, "INSERT OR IGNORE INTO stills VALUES (?,?,?)", -1, &statement, nil) == SQLITE_OK else { throw databaseError }
        defer { sqlite3_finalize(statement) }
        let copy = unsafeBitCast(-1, to: sqlite3_destructor_type.self)
        guard sqlite3_bind_text(statement, 1, still.id.uuidString, -1, copy) == SQLITE_OK,
              sqlite3_bind_text(statement, 2, still.source, -1, copy) == SQLITE_OK,
              jpeg.withUnsafeBytes({ sqlite3_bind_blob(statement, 3, $0.baseAddress, Int32($0.count), copy) }) == SQLITE_OK,
              sqlite3_step(statement) == SQLITE_DONE else { throw databaseError }
    }

    func still(_ id: UUID) -> (source: String, jpeg: Data)? {
        var statement: OpaquePointer?
        guard sqlite3_prepare_v2(db, "SELECT source, jpeg FROM stills WHERE id=?", -1, &statement, nil) == SQLITE_OK else { return nil }
        defer { sqlite3_finalize(statement) }
        let copy = unsafeBitCast(-1, to: sqlite3_destructor_type.self)
        guard sqlite3_bind_text(statement, 1, id.uuidString, -1, copy) == SQLITE_OK,
              sqlite3_step(statement) == SQLITE_ROW, let source = sqlite3_column_text(statement, 0),
              let bytes = sqlite3_column_blob(statement, 1) else { return nil }
        return (String(cString: source), Data(bytes: bytes, count: Int(sqlite3_column_bytes(statement, 1))))
    }

    func save(_ item: NotebookEntry, still: CaptionStill? = nil) throws {
        var item = item
        if let old = entries.first(where: { $0.id == item.id }) {
            if old.sentence != item.sentence { item.wordIndex = nil }
            if item.eligible && old.expression != item.expression { item.originalWord = old.originalWord ?? old.expression }
        }
        guard !entries.contains(where: { $0.key == item.key && $0.id != item.id }) else { throw Issue("这个原句中已经收藏过该表达。") }
        try change { snapshot in
            if let index = snapshot.entries.firstIndex(where: { $0.id == item.id }) {
                snapshot.entries[index] = item
            } else {
                snapshot.entries.insert(item, at: 0)
            }
        }
        // Commit the text immediately. A late compression result must never revive a removed bookmark.
        if let still {
            Task {
                guard let jpeg = await still.jpeg.value, entries.contains(where: { $0.id == item.id }) else { return }
                perform {
                    try change(attachment: (still, jpeg)) { $0.stills[item.id] = still.id }
                }
            }
        }
    }
    func removeStill(for id: UUID) throws {
        try change { $0.stills[id] = nil }
    }
    func remove(_ ids: Set<UUID>) throws {
        try change { snapshot in
            snapshot.entries.removeAll { ids.contains($0.id) }
            for id in ids { snapshot.stills[id] = nil }
        }
    }
    func clearSyncState() throws {
        try change {
            $0.imported.removeAll()
            $0.matchedSpellings.removeAll()
        }
    }
    func recordMatches(_ confirmed: [String: String], replacing terms: [String] = []) throws {
        try change { snapshot in
            snapshot.imported.subtract(terms)
            for term in terms { snapshot.matchedSpellings[term] = nil }
            for (term, spelling) in confirmed {
                snapshot.imported.insert(term)
                snapshot.matchedSpellings[term] = spelling.lowercased() == term ? nil : spelling
            }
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
    func backup() throws -> Data {
        try encoder.encode(NotebookData(entries: entries))
    }
    func restore(_ bytes: Data) throws -> Int {
        var backup = try decoder.decode(NotebookData.self, from: bytes)
        guard backup.version == 1 else { throw Issue("无法识别这个备份版本。") }
        for entry in backup.entries { try entry.validate() }
        var ids = Set(entries.map(\.id))
        var keys = Set(entries.map(\.key))
        backup.resolveLegacyEntries(confirmed: data.imported, existing: keys)
        let additions = backup.entries.filter { ids.insert($0.id).inserted && keys.insert($0.key).inserted }
        try change {
            $0.entries.append(contentsOf: additions)
            $0.entries.sort { $0.created > $1.created }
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
