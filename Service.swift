import Foundation
import Security

struct Provider: Decodable, Hashable {
    enum ProtocolKind: String, Decodable { case chat, responses }
    let id: String
    let name: String
    let address: String
    let `protocol`: ProtocolKind
    let local: Bool
    let models: [String]
    var dashboard: URL?
    var hint: String?

    // Keep pre-catalog defaults and Keychain names stable across label changes.
    var storageID: String {
        switch id {
        case "deepseek": return "DeepSeek"
        case "openai": return "OpenAI"
        case "custom": return "自定义"
        case "magpie": return "Magpie"
        default: return id
        }
    }
    static let magpie = Provider(id: "magpie", name: "Magpie", address: Tutor.base, protocol: .responses, local: true, models: [])
    static let custom = Provider(id: "custom", name: "自定义", address: "", protocol: .chat, local: false, models: [])
    static let presets: [Provider] = {
        #if LINELENS_TOOLS
        let url = URL(fileURLWithPath: "shared/models.json")
        #else
        guard let url = Bundle.main.url(forResource: "models", withExtension: "json") else { return [] }
        #endif
        guard let data = try? Data(contentsOf: url) else { return [] }
        return (try? JSONDecoder().decode([Provider].self, from: data)) ?? []
    }()
    static var allCases: [Provider] { presets + [.magpie, .custom] }
    var editable: Bool { self == .magpie || self == .custom }
    var requiresKey: Bool { !local && self != .custom }

    func preferred(in available: [String]) -> String? {
        if let match = models.first(where: available.contains) { return match }
        return local && !editable ? available.first : nil
    }
}

typealias StudyEvent = @MainActor (_ stage: String, _ partial: String?) -> Void

struct ModelLimit: LocalizedError {
    let reason: String
    let retryAfter: TimeInterval?
    var errorDescription: String? { reason + "，请稍后重试。" }

    static func failure(_ body: Data, retryAfter: String?, now: Date = Date()) -> Error {
        let json = try? JSONSerialization.jsonObject(with: body) as? [String: Any]
        let fields = json?["error"] as? [String: Any] ?? json ?? [:]
        // Never display provider messages: they may include account or request details.
        let detail = ["type", "code", "message"].compactMap { fields[$0] as? String }.joined(separator: " ").lowercased()
        func mentions(_ words: String...) -> Bool { words.contains { detail.contains($0) } }
        if mentions("insufficient_quota", "exceeded_current_quota", "insufficient balance", "insufficient_balance", "exceeded your current quota", "余额不足", "额度不足", "billing_hard_limit") {
            return Issue("服务商提示额度不足，请检查余额和用量上限。")
        }
        let reason: String
        if mentions("concurrent", "concurrency", "并发") { reason = "模型并发请求已达上限" }
        else if mentions("tpm", "tokens per minute", "tokens/min") { reason = "模型每分钟 Token 用量已达上限" }
        else if mentions("rpm", "requests per minute", "requests/min") { reason = "模型每分钟请求已达上限" }
        else if mentions("tpd", "rpd", "per day", "每日上限") { return Issue("模型当日用量已达上限，请检查服务商用量限制。") }
        else { reason = "模型服务暂时限制请求（429）" }
        var delay: TimeInterval?
        if let value = retryAfter {
            if let seconds = Double(value), seconds.isFinite, seconds >= 0 {
                delay = seconds
            } else {
                let format = DateFormatter()
                format.locale = Locale(identifier: "en_US_POSIX")
                format.timeZone = TimeZone(secondsFromGMT: 0)
                format.dateFormat = "EEE, dd MMM yyyy HH:mm:ss zzz"
                delay = format.date(from: value)?.timeIntervalSince(now)
            }
        }
        return ModelLimit(reason: reason, retryAfter: delay)
    }
}

// Reserve one of the entry tier's three RPM for manual study after a throttle.
struct KimiWindow {
    private var starts: [ContinuousClock.Instant] = []
    private var limitedUntil: ContinuousClock.Instant?

    mutating func throttle(at now: ContinuousClock.Instant) {
        limitedUntil = now + .seconds(300)
    }

    mutating func reserve(background: Bool, at now: ContinuousClock.Instant) -> ContinuousClock.Instant? {
        starts.removeAll { $0 + .seconds(60) <= now }
        let budget = background ? 2 : 3
        if let until = limitedUntil, now < until, starts.count >= budget {
            return min(until, starts[starts.count - budget] + .seconds(60))
        }
        starts.append(now)
        if starts.count > 3 { starts.removeFirst() }
        return nil
    }
}

actor StudyScheduler {
    static let shared = StudyScheduler()
    private var foreground: [String: Int] = [:]
    private var resumeAt: [String: ContinuousClock.Instant] = [:]

    private var kimiWindows: [String: KimiWindow] = [:]
    private var activeKimi: Set<String> = []

    func run(account: String, kimi: Bool, background: Bool, event: StudyEvent, send: () async throws -> String) async throws -> String {
        if !background { foreground[account, default: 0] += 1 }
        defer { if !background { foreground[account, default: 0] -= 1 } }
        let backoff = background ? [3, 9, 27] : [2]
        var retries = 0
        var queued = false
        while true {
            try Task.checkCancellation()
            if (background && foreground[account, default: 0] > 0) || (kimi && activeKimi.contains(account)) {
                if background && !queued {
                    await event("等待精读完成…", nil)
                    queued = true
                }
                try await Task.sleep(for: .milliseconds(100))
                continue
            }
            queued = false
            let now = ContinuousClock.now
            var deadline = resumeAt[account] ?? now
            if deadline <= now, kimi {
                deadline = kimiWindows[account, default: KimiWindow()].reserve(background: background, at: now) ?? now
            }
            if deadline > now {
                let remaining = now.duration(to: deadline)
                let parts = remaining.components
                let seconds = parts.seconds + (parts.attoseconds > 0 ? 1 : 0)
                guard remaining <= .seconds(65) else {
                    throw Issue("模型限流，请在约 \(seconds) 秒后重试。")
                }
                await event("模型限流，\(seconds) 秒后自动继续", nil)
                try await Task.sleep(until: min(deadline, now + .seconds(1)), clock: .continuous)
                continue
            }
            do {
                if kimi { activeKimi.insert(account) }
                defer { if kimi { activeKimi.remove(account) } }
                return try await send()
            } catch let limit as ModelLimit {
                if kimi { kimiWindows[account, default: KimiWindow()].throttle(at: .now) }
                let fallback = retries < backoff.count ? backoff[retries] : 2
                let delay = max(1, limit.retryAfter ?? Double(fallback))
                guard delay <= 86400 else { throw limit }
                // Only provider-specified waits should block the foreground for long.
                let sharedDelay = limit.retryAfter == nil ? min(delay, 2) : delay
                let deadline = ContinuousClock.now.advanced(by: .seconds(sharedDelay))
                resumeAt[account] = max(resumeAt[account] ?? deadline, deadline)
                await event(limit.reason, nil)
                guard retries < backoff.count else { throw limit }
                if delay > sharedDelay { try await Task.sleep(for: .seconds(delay)) }
                retries += 1
            }
        }
    }
}

struct Service: Equatable, Identifiable {
    var id: String { account }
    var displayName: String {
        guard provider == .custom, let url = try? url(), let host = url.host else { return provider.name }
        return host + (url.port.map { ":" + String($0) } ?? "") + (url.path == "/" ? "" : url.path)
    }

    struct AccessDenied: LocalizedError {
        var errorDescription: String? { "请检查 API Key 和模型访问权限。" }
    }

    enum ConnectionStatus: String {
        case checking = "检测中"
        case connected = "已连接"
        case unlisted = "模型未列出"
        case unavailable = "待验证"
        case needsKey = "需密钥"
        case locked = "需授权"
        case denied = "访问受限"
        case offline = "未连接"

        var hint: String {
            switch self {
            case .connected: return "已读取模型列表并找到所选模型。可在编辑中测试精读。"
            case .unlisted: return "服务有响应，但列表中没有这个模型。可在编辑中测试精读。"
            case .unavailable: return "请打开编辑测试精读，部分接口不提供模型列表。"
            case .needsKey, .locked, .denied: return "点击检查 API Key 和钥匙串授权。"
            case .offline: return "请检查本机服务是否已启动。"
            case .checking: return "正在读取模型列表。"
            }
        }
    }

    @MainActor func connectionStatus(
        readKey: @MainActor (String) throws -> String = { try Secrets.read($0, interactive: false) },
        list: (Service, String) async throws -> [String] = { try await $0.models(key: $1, cache: false, timeout: 5) }
    ) async -> ConnectionStatus {
        guard (try? url()) != nil, !model.isEmpty else { return .unavailable }
        // Custom endpoints are contacted only after an explicit action in the editor.
        guard provider != .custom else { return .unavailable }
        guard let key = try? readKey(account) else { return .locked }
        if key.isEmpty && provider.requiresKey { return .needsKey }
        do {
            let models = try await list(self, key)
            return models.contains(model) ? .connected : .unlisted
        } catch is AccessDenied {
            return .denied
        } catch is URLError {
            return provider.local ? .offline : .unavailable
        } catch { return .unavailable }
    }

    var supportsFastStudy: Bool {
        if chat { return provider.id == "moonshotai-cn" && model == "kimi-k3.2-flash" }
        return provider == .magpie && model == "copilot/gpt-6.1-terra"
    }
    var fastStudy: Bool { supportsFastStudy && !UserDefaults.standard.bool(forKey: "standardReasoning") }
    var provider: Provider
    var address: String
    var model: String
    var chat: Bool
    var streaming = true

    static func load(_ provider: Provider, defaults: UserDefaults = .standard) -> Service {
        let saved = defaults.dictionary(forKey: "service." + provider.storageID)
        return profile(provider, saved: saved, defaults: defaults)
    }
    private static func profile(_ provider: Provider, saved: [String: Any]?, defaults: UserDefaults) -> Service {
        var address = provider.address
        var model = provider.models.first ?? ""
        if provider == .magpie {
            address = defaults.string(forKey: "endpoint") ?? Tutor.base
            model = defaults.string(forKey: "model") ?? Tutor.defaultModel
        }
        if provider.editable { address = saved?["address"] as? String ?? address }
        let chat = provider.editable ? saved?["chat"] as? Bool : nil
        return Service(provider: provider, address: address, model: saved?["model"] as? String ?? model,
                       chat: chat ?? (provider.protocol == .chat), streaming: saved?["streaming"] as? Bool ?? true)
    }
    static var active: Service {
        let name = UserDefaults.standard.string(forKey: "provider") ?? ""
        return load(Provider.allCases.first { $0.storageID == name } ?? .magpie)
    }
    var account: String { provider.storageID + "|" + address }
    private static let customProfilesKey = "customServiceProfiles"

    static func saved(defaults: UserDefaults = .standard) -> [Service] {
        let activeID = defaults.string(forKey: "provider")
        let legacy = defaults.string(forKey: "model") != nil || defaults.string(forKey: "endpoint") != nil
        var services = Provider.allCases.compactMap { provider -> Service? in
            guard activeID == provider.storageID || (provider == .magpie && legacy) ||
                    defaults.dictionary(forKey: "service." + provider.storageID) != nil else { return nil }
            return load(provider, defaults: defaults)
        }
        let custom = defaults.array(forKey: customProfilesKey) as? [[String: Any]] ?? []
        for record in custom {
            let service = profile(.custom, saved: record, defaults: defaults)
            if !services.contains(where: { $0.account == service.account }) { services.append(service) }
        }
        return services
    }

    private var record: [String: Any] {
        ["model": model, "address": address, "chat": chat, "streaming": streaming]
    }

    func save(defaults: UserDefaults = .standard, replacing previous: Service? = nil) {
        if provider == .custom {
            // Keep the old single-profile slot as the active gateway for older builds.
            var gateways = Self.saved(defaults: defaults).filter { $0.provider == .custom }
            gateways.removeAll { $0.account == account || $0.account == previous?.account }
            gateways.append(self)
            defaults.set(gateways.map(\.record), forKey: Self.customProfilesKey)
        }
        defaults.set(record, forKey: "service." + provider.storageID)
        defaults.set(provider.storageID, forKey: "provider")
    }
    func url() throws -> URL {
        if !provider.editable && address != provider.address { throw Issue("服务地址与预设不符，请重新选择服务。") }
        guard let url = URL(string: address), let host = url.host, !host.isEmpty,
              url.user == nil, url.password == nil, url.query == nil, url.fragment == nil else {
            throw Issue("请输入完整的 API 基础地址，密钥请填入单独的输入框。")
        }
        let local = ["localhost", "127.0.0.1", "[::1]"].contains(host.lowercased())
        guard url.scheme == "https" || (local && url.scheme == "http") else { throw Issue("远程服务请使用 HTTPS。") }
        if provider.local && !local { throw Issue("本机模型请使用回环地址。远程服务请选择自定义。") }
        return url
    }
    var cached: [String] {
        let cache = UserDefaults.standard.dictionary(forKey: "modelCache")
        return cache?["address"] as? String == address ? (cache?["ids"] as? [String] ?? []) : []
    }
    static func textModels(_ ids: [String]) -> [String] {
        let excluded = #/(?:^|[-_./:])(embeddings?|rerank(?:er)?|whisper|tts|dall-e|image|moderation|transcribe|audio|realtime|ocr|video)(?:$|[-_./:])/#.ignoresCase()
        let cleaned = ids.map { $0.trimmingCharacters(in: .whitespacesAndNewlines) }
        return Set(cleaned.filter { !$0.isEmpty && !$0.contains(excluded) }).sorted()
    }
    // Only probe shipped loopback endpoints. Never use a saved address, credential or subtitle.
    static func discoverLocal(excluding configured: Set<Provider> = [], probe: @escaping @Sendable (Service) async throws -> [String] = {
        try await $0.models(key: "", cache: false, timeout: 2)
    }) async -> [Provider: [String]] {
        await withTaskGroup(of: (Provider, [String]).self) { group in
            for provider in Provider.allCases where provider.local && !configured.contains(provider) {
                let service = Service(provider: provider, address: provider.address, model: "", chat: provider.protocol == .chat)
                guard (try? service.url()) != nil else { continue }
                group.addTask { (provider, (try? await probe(service)) ?? []) }
            }
            var found: [Provider: [String]] = [:]
            for await (provider, models) in group where !models.isEmpty { found[provider] = models }
            return found
        }
    }

    func models(key: String, cache: Bool = true, timeout: TimeInterval = 12) async throws -> [String] {
        var request = try makeRequest("models", key: key, body: nil)
        request.timeoutInterval = timeout
        let (data, response) = try await Self.session.data(for: request)
        try validate(response, body: data)
        guard let result = try JSONSerialization.jsonObject(with: data) as? [String: Any] else { throw Issue("无法读取模型响应。") }
        guard let rows = result["data"] as? [[String: Any]] else { throw Issue("请手动输入模型 ID。") }
        let ids = Self.textModels(rows.compactMap { $0["id"] as? String })
        guard !ids.isEmpty else { throw Issue("列表为空，请手动输入模型 ID。") }
        try Task.checkCancellation()
        if cache { UserDefaults.standard.set(["address":address, "ids":ids], forKey:"modelCache") }
        return ids
    }
    private func makeRequest(_ path: String, key: String, body: [String: Any]?) throws -> URLRequest {
        if key.contains(where: { $0.isWhitespace }) { throw Issue("API Key 中包含空格或换行。") }
        if provider.requiresKey && key.isEmpty { throw Issue("请填写服务商的 API Key。") }
        var request = URLRequest(url: try url().appendingPathComponent(path), timeoutInterval: body == nil ? 12 : 75)
        if !key.isEmpty { request.setValue("Bearer " + key, forHTTPHeaderField: "Authorization") }
        if let body {
            request.httpMethod = "POST"
            request.setValue("application/json", forHTTPHeaderField: "Content-Type")
            request.httpBody = try JSONSerialization.data(withJSONObject: body)
        }
        return request
    }
    private func validate(_ response: URLResponse, body: Data) throws {
        let code = (response as? HTTPURLResponse)?.statusCode ?? 0
        switch code {
        case 200..<300: break
        case 401, 403: throw AccessDenied()
        case 402: throw Issue("账户额度不足，请在服务商控制台检查余额。")
        case 429: throw ModelLimit.failure(body, retryAfter: (response as? HTTPURLResponse)?.value(forHTTPHeaderField: "Retry-After"))
        default: throw Issue("HTTP \(code) · 请检查服务地址、协议和模型 ID。")
        }
    }
    private final class NoRedirect: NSObject, URLSessionTaskDelegate {
        func urlSession(_ session: URLSession, task: URLSessionTask, willPerformHTTPRedirection response: HTTPURLResponse,
                        newRequest request: URLRequest, completionHandler: @escaping (URLRequest?) -> Void) {
            completionHandler(nil)
        }
    }
    private static let session = URLSession(configuration: .ephemeral, delegate: NoRedirect(), delegateQueue: nil)

    func studyBody(_ input: String, lowReasoning: Bool, background: Bool = false) -> [String: Any] {
        var body: [String: Any] = ["model": model, "stream": streaming]
        if chat {
            body["messages"] = [["role": "user", "content": input]]
            // Streaming can start with reasoning only. Request visible text first for interactive DeepSeek Chat.
            if !background, provider.id == "deepseek", address == provider.address,
               ["deepseek-flash", "deepseek-v4-pro", "deepseek-v4-flash", "deepseek-v4-flash-vision-exp"].contains(model) {
                body["thinking"] = ["type": "disabled"]
            }
            if lowReasoning && supportsFastStudy { body["reasoning_effort"] = "low" }
        } else {
            body["input"] = input
            if lowReasoning && supportsFastStudy { body["reasoning"] = ["effort": "low"] }
        }
        return body
    }

    enum StreamEvent: Equatable {
        case text(String)
        case reasoning
        case finished(String)
        case ignored
    }

    func streamEvent(_ payload: String, accumulated: String) throws -> StreamEvent {
        if payload == "[DONE]" {
            guard chat else { throw Issue("流式响应提前中断，请重试。") }
            return .finished(accumulated)
        }
        guard let packet = try JSONSerialization.jsonObject(with: Data(payload.utf8)) as? [String: Any] else {
            throw Issue("流式响应格式异常。")
        }
        if let error = packet["error"], !(error is NSNull) { throw Issue("模型未完成回答，请重试。") }
        switch packet["type"] as? String {
        case "response.output_text.delta":
            return .text(packet["delta"] as? String ?? "")
        case "response.reasoning_text.delta", "response.reasoning_summary_text.delta": return .reasoning
        case "response.completed":
            if let result = packet["response"] as? [String: Any] { return .finished((try? outputText(result)) ?? accumulated) }
            return .finished(accumulated)
        case "error", "response.failed", "response.incomplete":
            throw Issue("模型未完成回答，请重试。")
        default: break
        }
        guard chat, let choices = packet["choices"] as? [[String: Any]],
              let choice = choices.first(where: { ($0["index"] as? Int ?? 0) == 0 }) else { return .ignored }
        let reason = choice["finish_reason"] as? String ?? ""
        if !reason.isEmpty && reason != "stop" {
            throw Issue("模型未完成回答，请重试。")
        }
        let delta = choice["delta"] as? [String: Any]
        let content = delta?["content"] as? String ?? ""
        if reason == "stop" { return .finished(accumulated + content) }
        if !content.isEmpty { return .text(content) }
        let reasoning = delta?["reasoning_content"] as? String ?? delta?["reasoning"] as? String
        if reasoning?.isEmpty == false { return .reasoning }
        return .ignored
    }

    func study(_ input: String, key: String, focus: String, background: Bool = false, event: StudyEvent) async throws -> String {
        guard !model.isEmpty else { throw Issue("请先选择模型。") }
        let body = studyBody(input, lowReasoning: fastStudy, background: background)
        let request = try makeRequest(chat ? "chat/completions" : "responses", key: key, body: body)
        return try await StudyScheduler.shared.run(account: account, kimi: provider.id == "moonshotai-cn", background: background, event: event) {
            try await sendStudy(request, focus: focus, event: event)
        }
    }

    private func sendStudy(_ request: URLRequest, focus: String, event: StudyEvent) async throws -> String {
        await event("发出请求", nil)
        try Task.checkCancellation()
        let (bytes, response) = try await Self.session.bytes(for: request)
        await event(response.mimeType == "text/event-stream" ? "收到响应头 · 流式" : "收到响应头 · 整包", nil)
        var errorBody = Data()
        if (response as? HTTPURLResponse)?.statusCode == 429 {
            for try await byte in bytes.prefix(8192) { errorBody.append(byte) }
        }
        try validate(response, body: errorBody)
        guard response.mimeType == "text/event-stream" else {
            var data = Data()
            for try await byte in bytes { data.append(byte) }
            await event("收到完整响应", nil)
            guard let json = try JSONSerialization.jsonObject(with: data) as? [String: Any] else { throw Issue("响应格式异常。") }
            return try outputText(json)
        }
        var text = ""
        var sawReasoning = false
        var hasLine = false
        var preview = ""
        var lastUpdate = ContinuousClock.now
        for try await row in bytes.lines {
            try Task.checkCancellation()
            guard row.hasPrefix("data:") else { continue }
            let payload = row.dropFirst(5).trimmingCharacters(in: .whitespaces)
            guard !payload.isEmpty else { continue }
            switch try streamEvent(payload, accumulated: text) {
            case .ignored: continue
            case .reasoning:
                if !sawReasoning {
                    sawReasoning = true
                    await event("收到首段推理", nil)
                }
            case .text(let delta):
                guard !delta.isEmpty else { continue }
                let first = text.isEmpty
                text += delta
                if !focus.isEmpty {
                    if first { await event("词条流开始", nil) }
                    guard !hasLine || lastUpdate.duration(to: .now) >= .milliseconds(100) else { continue }
                    lastUpdate = .now
                    if let entry = Tutor.wordPreview(text, focus: focus), entry != preview {
                        let stage = !hasLine ? "首个词义可用" : ""
                        await event(stage, entry)
                        hasLine = true
                        preview = entry
                    }
                    continue
                }
                let firstLine = !hasLine && text.contains("\n")
                if first { await event("首段正文", text) }
                if firstLine {
                    hasLine = true
                    await event("首行完整", text)
                } else if !first && lastUpdate.duration(to: .now) > .milliseconds(100) {
                    await event("", text)
                    lastUpdate = .now
                }
            case .finished(let result):
                guard !result.isEmpty else { throw Issue("模型没有返回文本。") }
                await event("收到完整响应", nil)
                return result
            }
        }
        try Task.checkCancellation()
        throw Issue("流式响应提前中断，请重试。")
    }
    private func outputText(_ json: [String: Any]) throws -> String {
        if let choices = json["choices"] as? [[String: Any]], let message = choices.first?["message"] as? [String: Any],
           let text = message["content"] as? String, !text.isEmpty { return text }
        let output = json["output"] as? [[String: Any]] ?? []
        let text = output.filter { $0["type"] as? String == "message" }
            .flatMap { $0["content"] as? [[String: Any]] ?? [] }
            .compactMap { $0["text"] as? String }.joined(separator: "\n")
        guard !text.isEmpty else { throw Issue("模型没有返回文本，请检查协议或切换模型。") }
        return text
    }
}

@MainActor enum Secrets {
    private static func query(_ account: String) -> [String:Any] {
        [kSecClass as String:kSecClassGenericPassword, kSecAttrService as String:"studio.linelens.mac.api",
         kSecAttrAccount as String:account]
    }
    static func read(_ account: String, interactive: Bool = true) throws -> String {
        if interactive { return try readItem(account) }
        // Existing file-based login keychain items ignore LAContext interaction policy.
        // Scope the legacy flag to one synchronous lookup, serialized with other app reads.
        var previous = DarwinBoolean(true)
        guard SecKeychainGetUserInteractionAllowed(&previous) == errSecSuccess,
              SecKeychainSetUserInteractionAllowed(false) == errSecSuccess else {
            throw Issue("暂时无法读取钥匙串。")
        }
        defer { SecKeychainSetUserInteractionAllowed(previous.boolValue) }
        return try readItem(account)
    }

    private static func readItem(_ account: String) throws -> String {
        var search = query(account)
        search[kSecReturnData as String] = true
        var item: CFTypeRef?
        let status = SecItemCopyMatching(search as CFDictionary, &item)
        if status == errSecItemNotFound { return "" }
        guard status == errSecSuccess, let data = item as? Data else { throw Issue("钥匙串读取失败（\(status)）。") }
        return String(decoding: data, as: UTF8.self)
    }
    static func store(_ key: String, account: String) throws {
        let search = query(account)
        if key.isEmpty {
            let status = SecItemDelete(search as CFDictionary)
            guard status == errSecSuccess || status == errSecItemNotFound else { throw Issue("钥匙串删除失败。") }
            return
        }
        let value = [kSecValueData as String: Data(key.utf8)]
        var status = SecItemUpdate(search as CFDictionary, value as CFDictionary)
        if status == errSecItemNotFound {
            status = SecItemAdd(search.merging(value) { _, new in new } as CFDictionary, nil)
        }
        guard status == errSecSuccess else { throw Issue("钥匙串写入失败（\(status)）。") }
    }
}
