import Foundation
import Security

enum Provider: String, CaseIterable {
    case magpie = "Magpie"
    case openAI = "OpenAI"
    case deepSeek = "DeepSeek"
    case custom = "自定义"

    var address: String {
        switch self {
        case .magpie: return Tutor.base
        case .openAI: return "https://api.openai.com/v1"
        case .deepSeek: return "https://api.deepseek.com"
        case .custom: return ""
        }
    }
    var dashboard: URL? {
        switch self {
        case .openAI: return URL(string: "https://platform.openai.com/api-keys")
        case .deepSeek: return URL(string: "https://platform.deepseek.com/api_keys")
        default: return nil
        }
    }
}

struct Service: Equatable {
    var provider: Provider
    var address: String
    var model: String
    var chat: Bool

    static func load(_ provider: Provider) -> Service {
        let defaults = UserDefaults.standard
        let saved = defaults.dictionary(forKey: "service." + provider.rawValue)
        var address = provider.address
        var model = ""
        if provider == .magpie {
            address = defaults.string(forKey: "endpoint") ?? Tutor.base
            model = defaults.string(forKey: "model") ?? Tutor.defaultModel
        }
        if provider.dashboard == nil { address = saved?["address"] as? String ?? address }
        return Service(provider: provider, address: address, model: saved?["model"] as? String ?? model,
                       chat: saved?["chat"] as? Bool ?? (provider == .deepSeek || provider == .custom))
    }
    static var active: Service {
        let name = UserDefaults.standard.string(forKey: "provider") ?? ""
        return load(Provider(rawValue: name) ?? .magpie)
    }
    var account: String { provider.rawValue + "|" + address }
    func save() {
        let defaults = UserDefaults.standard
        defaults.set(["model": model, "address": address, "chat": chat], forKey: "service." + provider.rawValue)
        defaults.set(provider.rawValue, forKey: "provider")
    }
    func url() throws -> URL {
        guard let url = URL(string: address), let host = url.host, !host.isEmpty,
              url.user == nil, url.password == nil, url.query == nil, url.fragment == nil else {
            throw Issue("请输入完整的 API 基础地址，密钥请填入单独的输入框。")
        }
        let local = ["localhost", "127.0.0.1", "[::1]"].contains(host.lowercased())
        guard url.scheme == "https" || (local && url.scheme == "http") else { throw Issue("远程服务请使用 HTTPS。") }
        if provider == .magpie && !local { throw Issue("Magpie 请使用本机地址。远程服务请选择自定义。") }
        return url
    }
    var cached: [String] {
        let cache = UserDefaults.standard.dictionary(forKey: "modelCache")
        return cache?["address"] as? String == address ? (cache?["ids"] as? [String] ?? []) : []
    }
    func models(key: String) async throws -> [String] {
        let result = try await call("models", key: key)
        guard let rows = result["data"] as? [[String: Any]] else { throw Issue("请手动输入模型 ID。") }
        let ids = Set(rows.compactMap { $0["id"] as? String }.filter { !$0.isEmpty }).sorted()
        guard !ids.isEmpty else { throw Issue("列表为空，请手动输入模型 ID。") }
        try Task.checkCancellation()
        UserDefaults.standard.set(["address":address, "ids":ids], forKey:"modelCache")
        return ids
    }
    func call(_ path: String, key: String, body: [String: Any]? = nil) async throws -> [String: Any] {
        var request = URLRequest(url: try url().appendingPathComponent(path), timeoutInterval: body == nil ? 12 : 75)
        if !key.isEmpty { request.setValue("Bearer " + key, forHTTPHeaderField: "Authorization") }
        if let body {
            request.httpMethod = "POST"
            request.setValue("application/json", forHTTPHeaderField: "Content-Type")
            request.httpBody = try JSONSerialization.data(withJSONObject: body)
        }
        let (data, response) = try await Self.session.data(for: request)
        let code = (response as? HTTPURLResponse)?.statusCode ?? 0
        switch code {
        case 200..<300: break
        case 401, 403: throw Issue("请检查 API Key 和模型访问权限。")
        case 429: throw Issue("请求受限，请检查额度或稍后重试。")
        default: throw Issue("HTTP \(code) · 请检查服务地址、协议和模型 ID。")
        }
        guard let json = try JSONSerialization.jsonObject(with: data) as? [String: Any] else { throw Issue("无法读取模型响应。") }
        return json
    }
    private final class NoRedirect: NSObject, URLSessionTaskDelegate {
        func urlSession(_ session: URLSession, task: URLSessionTask, willPerformHTTPRedirection response: HTTPURLResponse,
                        newRequest request: URLRequest, completionHandler: @escaping (URLRequest?) -> Void) {
            completionHandler(nil)
        }
    }
    private static let session = URLSession(configuration: .ephemeral, delegate: NoRedirect(), delegateQueue: nil)

    func complete(_ input: String, key: String) async throws -> String {
        guard !model.isEmpty else { throw Issue("请先选择或输入模型。") }
        var body: [String: Any] = ["model": model, "stream": false]
        if chat { body["messages"] = [["role": "user", "content": input]] }
        else { body["input"] = input }
        let json = try await call(chat ? "chat/completions" : "responses", key: key, body: body)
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

enum Secrets {
    private static func query(_ account: String) -> [String:Any] {
        [kSecClass as String:kSecClassGenericPassword, kSecAttrService as String:"studio.linelens.mac.api",
         kSecAttrAccount as String:account]
    }
    static func read(_ account: String) throws -> String {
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
