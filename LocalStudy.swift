import SwiftUI
import SQLite3
import Translation

@MainActor final class OfflineDictionary {
    static let shared = OfflineDictionary()
    private var database: OpaquePointer?

    private init() {
        #if LINELENS_TOOLS
        let path = "shared/ECDICT.sqlite"
        #else
        guard let path = Bundle.main.path(forResource: "ECDICT", ofType: "sqlite") else { return }
        #endif
        sqlite3_open_v2(path, &database, SQLITE_OPEN_READONLY, nil)
    }

    deinit { sqlite3_close(database) }

    private func find(_ term: String) -> (phonetic: String, senses: [String])? {
        let key = term.lowercased().replacingOccurrences(of: "’", with: "'")
        var statement: OpaquePointer?
        let sql = "SELECT phonetic, meaning FROM entries WHERE term = ?"
        guard let database, sqlite3_prepare_v2(database, sql, -1, &statement, nil) == SQLITE_OK else { return nil }
        defer { sqlite3_finalize(statement) }
        return key.withCString { bytes in
            sqlite3_bind_text(statement, 1, bytes, -1, nil)
            guard sqlite3_step(statement) == SQLITE_ROW else { return nil }
            let pronunciation = String(cString: sqlite3_column_text(statement, 0))
            let meanings = String(cString: sqlite3_column_text(statement, 1))
            return (pronunciation, meanings.components(separatedBy: "\n"))
        }
    }

    func lookup(_ target: LookupWords.Target, in line: String) -> LearningCard? {
        let lemma = LearningCard.Topic.headword(target.word, in: line, selection: target)
        let exact = find(target.word)
        guard let entry = exact ?? find(lemma) else { return nil }
        let topic = LearningCard.Topic(kind: "词汇", expression: target.word, meaning: entry.senses[0])
        var sections: [LearningCard.Section] = []
        if !entry.phonetic.isEmpty {
            let prefix = lemma.lowercased() != target.word.lowercased() && exact == nil ? lemma + "  " : ""
            sections.append(.init(title: "音标与词性", rows: [prefix + "/" + entry.phonetic + "/"]))
        }
        if entry.senses.count > 1 {
            sections.append(.init(title: "其他释义", rows: Array(entry.senses.dropFirst())))
        }
        return LearningCard(translation: "", topics: [topic], sections: sections)
    }

    func phrase(_ target: LookupWords.Target, in line: String, translation: String) -> NotebookEntry? {
        let tokens = LookupWords.tokens(in: line)
        guard let index = tokens.firstIndex(of: target) else { return nil }
        let source = line as NSString
        for length in stride(from: min(6, tokens.count), through: 2, by: -1) {
            for start in max(0, index - length + 1)...min(index, tokens.count - length) {
                let span = NSUnionRange(tokens[start].range, tokens[start + length - 1].range)
                let phrase = source.substring(with: span).lowercased()
                if let entry = find(phrase) {
                    return NotebookEntry(kind: "短语", expression: phrase, meaning: entry.senses[0],
                                         sentence: line, translation: translation, sections: [])
                }
            }
        }
        return nil
    }
}

// A nil request prepares the language pair without submitting a subtitle.
@available(macOS 15, *)
struct LocalTranslation: View {
    @ObservedObject var state: Controller
    var request: UUID? = nil
    @State private var configuration: TranslationSession.Configuration?
    #if LINELENS_SCREENSHOTS
    @State private var status: LanguageAvailability.Status? = .supported
    #else
    @State private var status: LanguageAvailability.Status?
    #endif
    @State private var failed = false
    @State private var awaitingDownload = false
    @State private var revision = 0
    private let source = Locale.Language(identifier: "en")
    private let target = Locale.Language(identifier: "zh-Hans")

    var body: some View {
        HStack(spacing: 8) {
            if request == nil {
                Label("整句翻译", systemImage: "translate").font(.callout.weight(.medium))
                Spacer()
            }
            if configuration != nil || status == nil {
                ProgressView().controlSize(.small)
                Text(configuration == nil ? "检查语言包…" : request == nil ? "准备语言包…" : "正在本机翻译…")
            } else if status == .installed && (request == nil || !failed) {
                Label("英译中已就绪", systemImage: "checkmark.circle")
            } else if status == .unsupported {
                Text("此设备暂不支持英译中")
            } else if failed && request != nil {
                Button("重试离线翻译") { start() }
            } else {
                if request == nil { Text("英语和简体中文") }
                Button(request == nil ? "下载语言包…" : "下载整句翻译语言包…") { start() }
                    .foregroundStyle(.tint)
            }
        }
        .font(.callout).foregroundStyle(.secondary).controlSize(.small)
        .task(id: awaitingDownload && status == .supported && configuration == nil) {
            // System downloads can continue after the download sheet closes.
            guard awaitingDownload, status == .supported, configuration == nil else { return }
            for _ in 0..<36 {
                do { try await Task.sleep(for: .seconds(5)) } catch { return }
                guard !Task.isCancelled else { return }
                revision += 1
            }
        }
        .onReceive(NotificationCenter.default.publisher(for: NSApplication.didBecomeActiveNotification)) { _ in
            if configuration == nil { revision += 1 }
        }
        .task(id: revision) {
            #if !LINELENS_SCREENSHOTS
            let available = await LanguageAvailability().status(from: source, to: target)
            guard !Task.isCancelled, configuration == nil else { return }
            if available == .installed && status == .supported { failed = false }
            status = available
            if let request {
                if available == .installed && !failed { start() }
                if available == .unsupported { state.translationUnavailable(request) }
            }
            #endif
        }
        .translationTask(configuration) { session in
            do {
                if let request {
                    guard state.translationRequest == request else { return }
                    let result = try await session.translate(state.line)
                    guard !Task.isCancelled else { return }
                    state.finishTranslation(result.targetText, request: request)
                } else {
                    try await session.prepareTranslation()
                    revision += 1
                }
            } catch {
                failed = true
                if request == nil { revision += 1 }
            }
            configuration = nil
        }
    }

    private func start() {
        awaitingDownload = status == .supported
        failed = false
        configuration = .init(source: source, target: target)
    }
}
