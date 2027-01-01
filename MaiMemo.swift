import SwiftUI
import Combine

// https://open.maimemo.com/api_bundle.yaml — 墨墨背单词 / 学习数据（公测）
struct MaiMemoAPI {
    struct Word: Decodable {
        let id: String
        let spelling: String
    }
    struct Record: Decodable { let voc_id: String }
    struct Plan {
        let existing: [String]
        let missing: [Word]
        let unmatched: [String]
    }
    private struct Vocabulary: Decodable { let voc: [Word] }
    private struct Records: Decodable { let records: [Record] }
    private struct Addition: Decodable { let added_count: Int }
    private struct Envelope<Value: Decodable>: Decodable {
        let success: Bool?
        let data: Value?
    }
    enum Failure: LocalizedError {
        case authorization, limited, invalid
        case rejected(String, Int, String)
        var errorDescription: String? {
            switch self {
            case .authorization: return "墨墨授权失效，请重新连接。"
            case .limited: return "墨墨请求频繁，稍后自动重试。"
            case .invalid: return "墨墨返回的数据格式有变化，请稍后重试。"
            case let .rejected(stage, status, reason): return "\(stage)失败（HTTP \(status)）\(reason)"
            }
        }
    }
    let token: String
    let session: URLSession

    private func post<Value: Decodable>(_ path: String, _ body: [String: Any]) async throws -> Value {
        try Task.checkCancellation()
        let url = URL(string: "https://open.maimemo.com/open/api/v1/memo/" + path)!
        var request = URLRequest(url: url, cachePolicy: .reloadIgnoringLocalCacheData, timeoutInterval: 18)
        request.httpMethod = "POST"
        request.setValue("Bearer " + token, forHTTPHeaderField: "Authorization")
        request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        request.setValue("application/json", forHTTPHeaderField: "Accept")
        request.httpBody = try JSONSerialization.data(withJSONObject: body)
        let (bytes, response) = try await session.data(for: request)
        try Task.checkCancellation()
        let status = (response as? HTTPURLResponse)?.statusCode ?? 0
        if status == 401 { throw Failure.authorization }
        if status == 429 { throw Failure.limited }
        let decoder = JSONDecoder()
        let json = (try? JSONSerialization.jsonObject(with: bytes)) as? [String: Any]
        if status != 200 || json?["success"] as? Bool == false {
            let stage: String
            switch path {
            case "study/add_words": stage = "添加单词"
            case "study/query_study_records": stage = "查询学习记录"
            default: stage = "匹配词库"
            }
            let first = (json?["errors"] as? [[String: Any]])?.first
            let error = first ?? json?["error"] as? [String: Any] ?? json ?? [:]
            let reason = ["message", "msg", "detail", "code"].compactMap { error[$0] as? String }.first ?? ""
            let clean = reason.replacingOccurrences(of: token, with: "***").prefix(100)
            throw Failure.rejected(stage, status, String(clean))
        }
        guard let envelope = try? decoder.decode(Envelope<Value>.self, from: bytes) else { throw Failure.invalid }
        if let value = envelope.data { return value }
        guard let direct = try? decoder.decode(Value.self, from: bytes) else { throw Failure.invalid }
        return direct
    }

    func verify() async throws {
        struct Count: Decodable { let count: Int }
        let _: Count = try await post("study/query_study_records", ["as_count": true])
    }
    func recorded(_ words: [Word]) async throws -> Set<String> {
        guard !words.isEmpty else { return [] }
        let result: Records = try await post("study/query_study_records", ["voc_ids": words.map(\.id), "limit": 1000])
        return Set(result.records.map(\.voc_id))
    }
    func plan(_ terms: [String]) async throws -> Plan {
        let vocabulary: Vocabulary = try await post("vocabulary/query", ["spellings": terms])
        let requested = Set(terms)
        var ids = Set<String>()
        let matched = vocabulary.voc.filter {
            !$0.id.isEmpty && requested.contains($0.spelling.lowercased()) && ids.insert($0.id).inserted
        }
        let existing = try await recorded(matched)
        let found = Set(matched.map { $0.spelling.lowercased() })
        return Plan(existing: matched.filter { existing.contains($0.id) }.map(\.spelling),
                    missing: matched.filter { !existing.contains($0.id) }, unmatched: terms.filter { !found.contains($0) })
    }
    func add(_ words: [Word]) async throws -> [String] {
        guard !words.isEmpty else { return [] }
        let result: Addition = try await post("study/add_words", ["words": words.map { ["id": $0.id] }, "advance": false])
        guard (0...words.count).contains(result.added_count) else { throw Failure.invalid }
        // A partial count cannot identify which words were added or already existed.
        let confirmed = try await recorded(words)
        return words.filter { confirmed.contains($0.id) }.map(\.spelling)
    }
}

@MainActor final class MaiMemoSync: ObservableObject {
    private static let account = "maimemo.openapi.v1"
    private let session: URLSession
    private let readToken: (Bool) throws -> String
    private let storeToken: (String) throws -> Void
    private let book: Notebook
    private let defaults: UserDefaults
    private let enabledKey = "maimemo.connected"
    private let automaticKey = "maimemo.automatic"
    private let renewalKey = "maimemo.needsRenewal"
    @Published private(set) var needsRenewal: Bool
    @Published private(set) var verifying = false
    @Published private(set) var connected: Bool
    @Published private(set) var automatic: Bool
    @Published private(set) var busy = false
    @Published private(set) var message = "" {
        didSet {
            if CommandLine.arguments.contains("--check-maimemo") {
                FileHandle.standardOutput.write(Data((message + "\n").utf8))
            }
        }
    }
    @Published private(set) var unmatched = Set<String>()
    private var task: Task<Void, Never>?
    private var observation: AnyCancellable?
    private var launchCheck = false
    private var cachedToken: String?
    private var accessRetry: Task<Void, Never>?
    @Published private(set) var needsUnlock = false
    private var retryDelay = 60
    private var nextRun = Date.distantPast
    private var rerun = false

    convenience init(book: Notebook) {
        self.init(book: book, defaults: .standard, session: URLSession(configuration: .ephemeral),
                  readToken: { try Secrets.read(MaiMemoSync.account, interactive: $0) },
                  storeToken: { try Secrets.store($0, account: MaiMemoSync.account) })
    }
    init(book: Notebook, defaults: UserDefaults, session: URLSession,
         readToken: @escaping (Bool) throws -> String, storeToken: @escaping (String) throws -> Void) {
        self.session = session
        self.readToken = readToken
        self.storeToken = storeToken
        self.book = book
        self.defaults = defaults
        let enabled = defaults.bool(forKey: enabledKey)
        needsRenewal = enabled && defaults.bool(forKey: renewalKey)
        connected = enabled
        automatic = enabled && defaults.bool(forKey: automaticKey)
        if needsRenewal { message = Self.expiredMessage }
        observation = book.$data.map { Set($0.entries.filter(\.eligible).map(\.term)) }
            .removeDuplicates().dropFirst().sink { [weak self] _ in self?.schedule() }
        if CommandLine.arguments.contains("--check-maimemo"), connected {
            launchCheck = true
            syncNow(checkOnly: true)
        } else {
            schedule()
        }
    }
    private var pending: [String] {
        pendingTerms(in: book.data)
    }
    func pendingTerms(in data: NotebookData) -> [String] {
        data.terms(data.entries, newOnly: true).map { $0.lowercased() }.filter { !unmatched.contains($0) }
    }
    var settingsMessage: String {
        message == Self.emptyMessage ? "" : message
    }
    private static let emptyMessage = "当前没有待同步的词条。"
    private static let expiredMessage = "墨墨授权已失效，收藏已保存在本地。请更新令牌。"

    @discardableResult
    func connect(_ raw: String, automatically: Bool) async -> Bool {
        let token = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !busy, !token.isEmpty else { return false }
        guard !token.contains(where: \.isWhitespace) else { message = "请仅粘贴墨墨提供的令牌。"; return false }
        busy = true
        verifying = true
        defer {
            verifying = false
            busy = false
            if rerun { schedule() }
        }
        do {
            try await MaiMemoAPI(token: token, session: session).verify()
            try Task.checkCancellation()
            if !connected { try book.clearSyncState() }
            try storeToken(token)
            accessRetry?.cancel()
            needsRenewal = false
            defaults.removeObject(forKey: renewalKey)
            retryDelay = 60
            unmatched.removeAll()
            cachedToken = token
            needsUnlock = false
            connected = true
            defaults.set(true, forKey: enabledKey)
            message = "已验证墨墨学习接口。"
            setAutomatic(automatically)
            return true
        } catch MaiMemoAPI.Failure.authorization {
            message = "令牌验证失败，请重新获取并粘贴。"
        } catch { message = error.localizedDescription }
        return false
    }
    func disconnect() {
        accessRetry?.cancel()
        setAutomatic(false)
        cachedToken = nil
        do {
            try storeToken("")
            defaults.removeObject(forKey: enabledKey)
            needsRenewal = false
            defaults.removeObject(forKey: renewalKey)
            connected = false
            needsUnlock = false
            unmatched.removeAll()
            try book.clearSyncState()
            message = "已断开连接，已移除本机令牌。"
        } catch { message = error.localizedDescription }
    }
    func setAutomatic(_ value: Bool) {
        launchCheck = false
        automatic = value && connected
        if !automatic { accessRetry?.cancel() }
        defaults.set(automatic, forKey: automaticKey)
        task?.cancel()
        task = nil
        busy = false
        rerun = false
        if automatic && needsUnlock { retryKeychainAccess() }
        else { schedule() }
    }

    func checkKeychainAccess() {
        guard connected, !needsRenewal, !busy, cachedToken == nil else { return }
        if needsUnlock { retryKeychainAccess() }
        else { _ = loadToken(interactive: false) }
    }

    func retryKeychainAccess(interactive: Bool = false) {
        guard connected, needsUnlock, !needsRenewal, !busy else { return }
        guard loadToken(interactive: interactive) else { return }
        accessRetry?.cancel()
        message = ""
        if automatic && !pending.isEmpty { schedule(delay: 0) }
    }

    func authorizeKeychain() {
        retryKeychainAccess(interactive: true)
    }

    private func loadToken(interactive: Bool) -> Bool {
        if cachedToken != nil { return true }
        if interactive { accessRetry?.cancel() }
        do {
            let token = try readToken(interactive)
            needsUnlock = false
            guard !token.isEmpty else {
                requireRenewal()
                return false
            }
            cachedToken = token
            return true
        } catch {
            // A relaunch can race the login keychain. Only retry the first silent failure.
            if !interactive && !needsUnlock && automatic {
                accessRetry = Task { [weak self] in
                    do { try await Task.sleep(for: .seconds(3)) } catch { return }
                    self?.accessRetry = nil
                    self?.retryKeychainAccess()
                }
            }
            needsUnlock = true
            message = "无法读取钥匙串，墨墨同步已暂停。"
            return false
        }
    }

    private func requireRenewal() {
        cachedToken = nil
        needsRenewal = true
        defaults.set(true, forKey: renewalKey)
        message = Self.expiredMessage
    }

    func syncNow(checkOnly: Bool = false) {
        guard connected, !needsRenewal, !busy else { return }
        // Retry access on the user's click, even if the pending list has since emptied.
        if needsUnlock {
            guard loadToken(interactive: true) else { return }
            message = "已读取墨墨令牌。"
        }
        unmatched.removeAll()
        schedule(manual: true, checkOnly: checkOnly)
    }
    private func schedule(manual: Bool = false, delay: Int = 2, checkOnly: Bool = false) {
        guard connected, !needsRenewal, !needsUnlock, automatic || manual else { return }
        if busy { rerun = true; return }
        task?.cancel()
        let wait = max(manual ? 0 : Double(delay), nextRun.timeIntervalSinceNow)
        if manual && wait > 0 { message = "稍后将自动同步…" }
        let interactive = manual && !launchCheck
        task = Task { [weak self] in
            try? await Task.sleep(for: .seconds(wait))
            guard !Task.isCancelled else { return }
            await self?.run(checkOnly: checkOnly, interactive: interactive)
        }
    }
    private func run(checkOnly: Bool, interactive: Bool) async {
        guard connected, !needsRenewal, !busy else { return }
        busy = true
        rerun = false
        var delay = 2
        var retry = false
        defer {
            if !Task.isCancelled {
                busy = false
                if launchCheck {
                    launchCheck = false
                    if !needsUnlock && !pending.isEmpty { schedule(delay: 7) }
                } else if retry || rerun { schedule(delay: delay) }
            }
        }
        do {
            var remaining = checkOnly ? book.data.terms(book.entries, newOnly: false).map { $0.lowercased() } : pending
            guard !remaining.isEmpty else {
                if unmatched.isEmpty { message = Self.emptyMessage }
                return
            }
            guard loadToken(interactive: interactive), let token = cachedToken else { return }
            let api = MaiMemoAPI(token: token, session: session)
            var failed = 0
            while !remaining.isEmpty {
                try Task.checkCancellation()
                let batch = Array(remaining.prefix(500))
                remaining.removeFirst(batch.count)
                nextRun = Date().addingTimeInterval(7)
                let plan = try await api.plan(batch)
                try Task.checkCancellation()
                unmatched.formUnion(plan.unmatched)
                if checkOnly {
                    try book.reconcile(batch, confirmed: plan.existing)
                    if !remaining.isEmpty { try await Task.sleep(for: .seconds(7)) }
                    continue
                }
                if !plan.existing.isEmpty { try book.markSynced(plan.existing) }
                let active = Set(pending)
                let words = plan.missing.filter { active.contains($0.spelling.lowercased()) }
                let added = try await api.add(words)
                try Task.checkCancellation()
                if !added.isEmpty { try book.markSynced(added) }
                failed += words.count - added.count
                if !remaining.isEmpty { try await Task.sleep(for: .seconds(7)) }
            }
            retryDelay = 60
            let unknown = unmatched.intersection(book.entries.filter(\.eligible).map(\.term)).count
            let terms = Set(book.entries.filter(\.eligible).map(\.term))
            let confirmed = terms.intersection(book.data.imported).count
            var status = ["墨墨学习计划已确认 \(confirmed)/\(terms.count)"]
            if unknown > 0 { status.append("\(unknown) 个词条未匹配，保留在本地") }
            if failed > 0 { status.append("\(failed) 个待确认，请检查墨墨单词上限") }
            message = status.joined(separator: "。")
            if failed > 0 { retry = true; delay = 1800 }
        } catch {
            guard !Task.isCancelled else { return }
            message = error.localizedDescription
            if case MaiMemoAPI.Failure.authorization = error {
                requireRenewal()
            } else if checkOnly {
                return
            } else if case MaiMemoAPI.Failure.rejected(_, let code, _) = error, code < 500 {
                return
            } else if automatic {
                retry = true
                delay = retryDelay
                retryDelay = min(1800, retryDelay * 2)
            }
        }
    }
}
