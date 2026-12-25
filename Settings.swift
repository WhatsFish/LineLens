import SwiftUI

struct SettingsView: View {
    @ObservedObject var state: Controller
    @State private var draft: Service
    @AppStorage("standardReasoning") private var standardReasoning = false
    @State private var key = ""
    @State private var models: [String] = []
    @State private var message = ""
    @State private var loading = false
    @State private var request: Task<Void, Never>?
    @State private var keyReady = false
    @State private var loadedAccount = ""
    @State private var originalKey = ""

    init(state: Controller) {
        self.state = state
        _draft = State(initialValue: state.onboarding ? Service.load(.openAI) : state.service)
    }
    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            Text(state.onboarding ? "连接你的第一个模型" : "模型与连接").font(.title2.bold())
            Picker("服务", selection: Binding(get: { draft.provider }, set: { draft = Service.load($0) })) {
                ForEach(Provider.allCases, id: \.self) { Text($0.rawValue).tag($0) }
            }.pickerStyle(.segmented).labelsHidden()
            if draft.provider.dashboard == nil {
                TextField("API 基础地址，如 http://localhost:11434/v1", text: $draft.address)
                Picker("接口协议", selection: $draft.chat) {
                    Text("Responses").tag(false)
                    Text("Chat Completions").tag(true)
                }
            }
            VStack(alignment: .leading, spacing: 7) {
                HStack {
                    Text("API Key").font(.headline)
                    Spacer()
                    if let url = draft.provider.dashboard { Link("前往服务商创建密钥 ↗", destination: url) }
                }
                SecureField(draft.provider.dashboard == nil ? "按服务要求填写，可留空" : "粘贴服务商提供的 API Key", text: $key)
                    .disabled(!keyReady || loadedAccount != draft.account)
                Text("密钥保存在这台 Mac 的钥匙串。获取列表和测试时会使用当前输入的密钥。").font(.caption).foregroundStyle(.secondary)
                if !originalKey.isEmpty {
                    Button("删除已保存的密钥") {
                        do {
                            try Secrets.store("", account: draft.account)
                            key = ""; originalKey = ""; models = []; message = "密钥已删除"
                        } catch { message = error.localizedDescription }
                    }.disabled(loadedAccount != draft.account || loading)
                }
            }
            VStack(alignment: .leading, spacing: 8) {
                Text("模型").font(.headline)
                HStack {
                    TextField("输入模型 ID", text: $draft.model)
                    Menu("选择模型") {
                        ForEach(models, id: \.self) { id in Button(id) { draft.model = id } }
                    }.fixedSize().disabled(models.isEmpty)
                    Button("获取列表") { fetch() }.disabled(loading || !ready)
                }
                if loading {
                    ProgressView(message).progressViewStyle(.circular).controlSize(.small)
                } else if !message.isEmpty {
                    Text(message).font(.callout).foregroundStyle(.secondary).textSelection(.enabled)
                }
            }
            HStack {
                Button("测试连接") { fetch(test: true) }.disabled(!valid || loading)
                Spacer()
                Button(state.onboarding ? "保存并开始" : "保存设置") { save() }
                    .buttonStyle(.borderedProminent).disabled(!valid)
            }
            if draft.supportsFastStudy {
                Toggle("快速精读与查词（低推理强度）", isOn: Binding(
                    get: { !standardReasoning }, set: { standardReasoning = !$0 }
                )).toggleStyle(.switch).controlSize(.small)
            }
            Text("测试连接和精读可能消耗 API 额度。精读时，截图留在本机，台词和前文交给所选服务处理。若首个重点缺少讲解，会自动补问一次。").font(.caption).foregroundStyle(.secondary)
            Divider()
            MaiMemoSettings(sync: state.maiMemo)
            Divider()
            Toggle("在菜单栏显示字幕气泡图标", isOn: $state.menuVisible).toggleStyle(.switch)
            Text("可从 Dock 或 ⌘ Tab 返回。跟看视频时，菜单栏会临时显示 ON。").font(.caption).foregroundStyle(.secondary)
            HStack {
                if state.checkingAccess {
                    ProgressView("正在检查屏幕录制权限…").progressViewStyle(.circular)
                } else {
                    Button("检测屏幕权限") { Task { await state.checkAccess() } }
                }
                Button("屏幕录制设置…") {
                    if let url = URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_ScreenCapture") { NSWorkspace.shared.open(url) }
                }
                if state.accessDenied { Button("在 Finder 中显示") { NSWorkspace.shared.activateFileViewerSelecting([Bundle.main.bundleURL]) } }
            }.controlSize(.small)
            if !state.notice.isEmpty { Text(state.notice).font(.callout) }
            Divider()
            #if !LINELENS_TOOLS
            HStack {
                Text("LineLens \(Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "") (Build \(Bundle.main.object(forInfoDictionaryKey: "CFBundleVersion") as? String ?? ""))").font(.headline)
                Spacer()
                Button("检查更新…") { state.checkUpdates() }.controlSize(.regular)
            }
            Toggle("自动检查新版本", isOn: Binding(get: { state.automaticChecks }, set: { state.automaticChecks = $0 }))
                .toggleStyle(.switch).controlSize(.small)
            Divider()
            #endif
            DisclosureGroup("性能诊断 · 最近 \(state.timings.count) 次") {
                VStack(alignment: .leading, spacing: 12) {
                    Text("累计时间 / 上一阶段耗时 · 仅保存在本次运行内存中").foregroundStyle(.secondary)
                    ForEach(state.timings) { run in
                        Text(run.date.formatted(date: .omitted, time: .standard) + " · " + run.label).bold()
                        Text(run.stages.joined(separator: "\n")).font(.system(size: 12, design: .monospaced)).textSelection(.enabled)
                    }
                }.frame(maxWidth: .infinity, alignment: .leading).padding(.top, 8)
            }.controlSize(.regular)
        }.textFieldStyle(.roundedBorder).controlSize(.large)
        .task(id: draft.account) {
            request?.cancel(); key = ""; originalKey = ""; keyReady = false; loading = false
            models = draft.cached; message = ""
            guard (try? draft.url()) != nil else { message = "请填写完整地址，远程服务使用 HTTPS。"; return }
            do {
                key = try Secrets.read(draft.account)
                originalKey = key; loadedAccount = draft.account; keyReady = true
                if ready && (draft.address == state.service.address || draft.address == draft.provider.address) { fetch() }
            } catch { message = error.localizedDescription }
        }
        .onDisappear { request?.cancel() }
        .onChange(of: draft.model) { _, _ in if !loading { message = "" } }
        .onChange(of: key) { _, _ in if key != originalKey { request?.cancel(); loading = false; message = "" } }
    }
    var cleanKey: String { key.trimmingCharacters(in: .whitespacesAndNewlines) }
    var ready: Bool { keyReady && loadedAccount == draft.account && (draft.provider.dashboard == nil || !cleanKey.isEmpty) }
    var valid: Bool { ready && !draft.model.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty }
    func fetch(test: Bool = false) {
        request?.cancel()
        loading = true
        message = test ? "正在测试与 \(draft.model) 的连接…" : "正在获取模型列表…"
        let config = draft
        let token = cleanKey
        request = Task {
            defer { if !Task.isCancelled { loading = false } }
            do {
                if test {
                    _ = try await config.complete("Reply OK", key: token)
                    try Task.checkCancellation()
                    message = config == draft ? "连接成功 · 模型已响应" : "模型已更改，请重新测试。"
                } else {
                    let ids = try await config.models(key: token)
                    try Task.checkCancellation()
                    models = ids; message = "已获取 \(ids.count) 个模型"
                }
            } catch {
                if !Task.isCancelled { message = error.localizedDescription + (test ? "" : " 也可以手动填写模型 ID。") }
            }
        }
    }
    func save() {
        do {
            _ = try draft.url()
            draft.model = draft.model.trimmingCharacters(in: .whitespacesAndNewlines)
            if cleanKey != originalKey { try Secrets.store(cleanKey, account: draft.account) }
            if draft != state.service || cleanKey != originalKey { state.follow.setExtraction(false) }
            draft.save(); state.service = draft
            state.settings = false; state.onboarding = false; state.notice = ""
        } catch { message = error.localizedDescription }
    }
}
