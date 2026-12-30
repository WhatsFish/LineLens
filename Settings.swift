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
    @State private var manualModel = false

    private let guided: Bool
    private let discovered: [String]
    @State private var advanced = false

    init(state: Controller, provider: Provider? = nil, discovered: [String] = []) {
        self.state = state
        self.guided = provider != nil
        self.discovered = discovered
        var service = provider.map(Service.load) ?? state.service
        if let provider, provider.local {
            service.address = provider.address
            if !discovered.contains(service.model) { service.model = discovered.first ?? "" }
        }
        _draft = State(initialValue: service)
        _models = State(initialValue: discovered)
    }

    @ViewBuilder private var addressFields: some View {
        if draft.provider.editable {
            TextField("API 基础地址，如 http://localhost:11434/v1", text: $draft.address)
            Picker("接口协议", selection: $draft.chat) {
                Text("Responses").tag(false)
                Text("Chat Completions").tag(true)
            }
        }
    }

    @ViewBuilder private var keyField: some View {
        VStack(alignment: .leading, spacing: 7) {
            HStack {
                Text("API Key").font(.headline)
                Spacer()
                if let url = draft.provider.dashboard { Link("前往服务商创建密钥 ↗", destination: url).foregroundStyle(.tint) }
            }
            SecureField(!draft.provider.requiresKey ? "按服务要求填写，可留空" : "粘贴服务商提供的 API Key", text: Binding(get: { key }, set: updateKey))
                .disabled(!keyReady || loadedAccount != draft.account)
            Text("密钥保存在这台 Mac 的钥匙串。").font(.caption).foregroundStyle(.secondary)
            if !guided && !originalKey.isEmpty {
                Button("删除已保存的密钥") {
                    do {
                        try Secrets.store("", account: draft.account)
                        originalKey = ""; updateKey(""); message = "密钥已删除"
                    } catch { message = error.localizedDescription }
                }.disabled(loadedAccount != draft.account || loading)
            }
        }
    }

    @ViewBuilder private var modelFields: some View {
        VStack(alignment: .leading, spacing: 8) {
            Text("模型").font(.headline)
            HStack {
                TextField("输入模型 ID", text: Binding(get: { draft.model }, set: {
                    manualModel = true
                    draft.model = $0
                }))
                Menu("选择模型") {
                    ForEach(models, id: \.self) { id in Button(id) { manualModel = true; draft.model = id } }
                }.fixedSize().disabled(models.isEmpty)
                Button("获取列表") { fetch() }.disabled(loading || !ready)
            }
            if let first = draft.provider.models.first, draft.model == first {
                Text("预设模型，可按需更换。实际权限以服务商为准。").font(.caption).foregroundStyle(.secondary)
            }
        }
    }

    @ViewBuilder private var status: some View {
        if loading {
            ProgressView(message).progressViewStyle(.circular).controlSize(.small)
        } else if !message.isEmpty {
            Text(message).font(.callout).foregroundStyle(.secondary).textSelection(.enabled)
        }
    }

    @ViewBuilder private var options: some View {
        if draft.provider.editable {
            Toggle("流式输出", isOn: $draft.streaming).toggleStyle(.switch).controlSize(.small)
                .help("如果接口拒绝流式请求，可关闭后再试。")
        }
        if draft.supportsFastStudy {
            Toggle("快速精读与查词（低推理强度）", isOn: Binding(
                get: { !standardReasoning }, set: { standardReasoning = !$0 }
            )).toggleStyle(.switch).controlSize(.small)
        }
    }

    @ViewBuilder private var preferences: some View {
        Divider()
        VStack(alignment: .leading, spacing: 8) {
            Text("视频快捷键").font(.headline)
            ForEach(VideoAction.allCases, id: \.self) { action in
                ShortcutRow(state: state, action: action)
            }
            if !state.shortcutError.isEmpty { Text(state.shortcutError).foregroundStyle(.orange) }
        }.controlSize(.regular)
        Divider()
        MaiMemoSettings(sync: state.maiMemo)
        Divider()
        Toggle("在菜单栏显示字幕气泡图标", isOn: $state.menuVisible).toggleStyle(.switch)
        Text("可从 Dock 或 ⌘ Tab 返回。跟看视频时，菜单栏会临时显示 ON。").font(.caption).foregroundStyle(.secondary)
        ScreenPermissionControls(state: state)
        Text(Bundle.main.bundlePath).font(.caption).foregroundStyle(.secondary).textSelection(.enabled)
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
    }

    @ViewBuilder private var providerPicker: some View {
        HStack {
            Text("模型与连接").font(.title2.bold())
            Spacer()
            Button("检测本机服务") { state.browseServices() }
                .buttonStyle(.plain).foregroundStyle(.tint).controlSize(.regular).disabled(loading)
        }
        Picker("服务", selection: Binding(get: { draft.provider }, set: { draft = Service.load($0) })) {
            ForEach(Provider.allCases, id: \.self) { provider in
                Text(provider.editable ? provider.name : provider.name + " · Beta").tag(provider)
            }
        }.pickerStyle(.menu)
    }

    private var guidedFields: some View {
        VStack(alignment: .leading, spacing: 18) {
            Text(draft.provider.name).font(.title.bold())
            if let hint = draft.provider.hint {
                Text(hint).font(.callout).foregroundStyle(.secondary)
            }
            if draft.provider == .custom { addressFields }
            if draft.provider.local {
                if models.isEmpty || advanced {
                    if models.isEmpty {
                        Text("请启动本机服务并加载文本模型，然后获取列表。").foregroundStyle(.secondary)
                    }
                    modelFields
                } else {
                    Picker("模型", selection: $draft.model) {
                        if !models.contains(draft.model) { Text(draft.model).tag(draft.model) }
                        ForEach(models, id: \.self) { Text($0).tag($0) }
                    }.disabled(loading)
                }
            } else {
                keyField
                if draft.provider == .custom { modelFields }
            }
            DisclosureGroup("高级设置", isExpanded: $advanced) {
                VStack(alignment: .leading, spacing: 12) {
                    if draft.provider == .magpie { addressFields }
                    if draft.provider.local { keyField }
                    if draft.provider.requiresKey { modelFields }
                    options
                }.padding(.top, 10)
            }.controlSize(.regular)
            status
            Button { fetch(test: true, start: true) } label: {
                Text("验证并开始").frame(maxWidth: .infinity, minHeight: 30)
            }.disabled(!valid || loading).buttonStyle(.borderedProminent).keyboardShortcut(.defaultAction)
            Text("验证会发送固定例句，可能消耗服务商额度。精读时会发送台词和相关上下文，截图留在本机。")
                .font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
        }
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            if guided {
                guidedFields
            } else {
                if state.onboarding {
                    Button("连接 AI 模型") { state.connectModel() }.buttonStyle(.borderedProminent)
                } else {
                    providerPicker
                    if let hint = draft.provider.hint { Text(hint).font(.caption).foregroundStyle(.secondary) }
                    addressFields
                    keyField
                    modelFields
                    status
                    HStack {
                        Button("测试精读") { fetch(test: true) }.disabled(!valid || loading)
                        Spacer()
                        Button("保存设置") {
                            do { try save() } catch { message = error.localizedDescription }
                        }.buttonStyle(.borderedProminent).disabled(!valid || loading)
                    }
                    options
                    Text("测试会发送固定英文例句，可能消耗服务商额度。精读时，截图留在本机，台词和前文交给所选服务处理。若首个重点缺少讲解，会自动补问一次。")
                        .font(.caption).foregroundStyle(.secondary)
                }
                preferences
            }
        }.textFieldStyle(.roundedBorder).controlSize(.large)
        #if !LINELENS_SCREENSHOTS
        .task(id: draft.account) {
            guard guided || !state.onboarding else { return }
            request?.cancel(); key = ""; originalKey = ""; keyReady = false; loading = false
            manualModel = false
            let presets = guided && draft.provider.local && draft.address == draft.provider.address ? discovered : draft.provider.models
            models = guided ? presets : presets + Service.textModels(draft.cached).filter { !presets.contains($0) }
            message = ""
            guard (try? draft.url()) != nil else { message = "请填写完整地址，远程服务使用 HTTPS。"; return }
            do {
                key = try Secrets.read(draft.account)
                originalKey = key; loadedAccount = draft.account; keyReady = true
                if ready && !guided && (draft.address == state.service.address || draft.address == draft.provider.address) {
                    fetch()
                }
            } catch { message = error.localizedDescription }
        }
        .onDisappear { request?.cancel() }
        #endif
        .onChange(of: draft.model) { _, _ in if manualModel { message = "" } }
        .onChange(of: draft.streaming) { _, _ in message = "" }
        .onChange(of: draft.chat) { _, _ in message = "" }
    }
    private func updateKey(_ value: String) {
        request?.cancel()
        loading = false
        key = value
        models = draft.provider.models
        message = ""
    }
    var cleanKey: String { key.trimmingCharacters(in: .whitespacesAndNewlines) }
    var ready: Bool { keyReady && loadedAccount == draft.account && (!draft.provider.requiresKey || !cleanKey.isEmpty) }
    var valid: Bool { ready && !draft.model.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty }
    func fetch(test: Bool = false, start: Bool = false) {
        request?.cancel()
        loading = true
        message = test ? "正在测试与 \(draft.model) 的连接…" : "正在获取模型列表…"
        draft.model = draft.model.trimmingCharacters(in: .whitespacesAndNewlines)
        let initial = draft
        let token = cleanKey
        request = Task {
            defer { if !Task.isCancelled { loading = false } }
            do {
                if !test {
                    let ids = try await initial.models(key: token, cache: !guided && !state.onboarding)
                    try Task.checkCancellation()
                    guard initial.account == draft.account, token == cleanKey else { return }
                    models = ids
                    if !manualModel && initial.provider.local && (draft.model.isEmpty || (guided && !ids.contains(draft.model))) {
                        draft.model = ids.first ?? ""
                    }
                    message = "已获取 \(ids.count) 个模型"
                    return
                }
                let autoSelect = start && !manualModel && initial.provider.requiresKey && initial.model == initial.provider.models.first
                // A missing list endpoint must not block compatible chat services.
                let available = autoSelect ? try? await initial.models(key: token, cache: false) : nil
                try Task.checkCancellation()
                guard initial == draft, token == cleanKey else { return }
                if let available {
                    models = available
                    guard let match = initial.provider.preferred(in: available) else {
                        advanced = true
                        message = "未找到预设模型，请从列表选择可用的文本模型。"
                        return
                    }
                    draft.model = match
                }
                let selected = draft
                let sample = "I like lukewarm coffee."
                let reply = try await Tutor.explainWithKey(sample, context: "", service: selected, key: token)
                try Task.checkCancellation()
                guard selected == draft, token == cleanKey else {
                    message = "配置已更改，请重新测试。"
                    return
                }
                let card = try Tutor.validatedSample(reply, source: sample)
                message = "精读通过 · " + card.translation
                if start {
                    try save()
                    state.showValidatedLesson(line: sample, reply: reply, card: card)
                }
            } catch {
                guard !Task.isCancelled else { return }
                if let failure = error as? URLError, initial.provider.local {
                    message = failure.code == .timedOut ? "本机服务响应超时，请检查模型是否已加载。" : "请启动本机服务，检查端口后再试。"
                } else {
                    message = error.localizedDescription + (test ? "" : " 也可以手动填写模型 ID。")
                }
            }
        }
    }
    private func save() throws {
        _ = try draft.url()
        draft.model = draft.model.trimmingCharacters(in: .whitespacesAndNewlines)
        if cleanKey != originalKey { try Secrets.store(cleanKey, account: draft.account) }
        if draft != state.service || cleanKey != originalKey { state.follow.setExtraction(false) }
        draft.save()
        state.service = draft
        state.settings = false
        state.onboarding = false
        state.setupPage = nil
        state.notice = ""
    }
}

struct ShortcutRow: View {
    @ObservedObject var state: Controller
    let action: VideoAction
    @State private var editing = false
    @State private var draft = VideoAction.read.standard
    @State private var error = ""

    var body: some View {
        HStack {
            Text(action.title)
            Spacer()
            Button(state.shortcut(action).label) {
                error = ""
                draft = state.shortcut(action)
                editing = true
            }.frame(minWidth: 80, alignment: .trailing)
            .help("更改快捷键")
            .popover(isPresented: $editing) {
                VStack(alignment: .leading, spacing: 12) {
                    Text(action.title).font(.headline)
                    HStack {
                        Picker("修饰键", selection: $draft.modifiers) {
                            ForEach(VideoShortcut.modifiersList, id: \.self) { Text(VideoShortcut.symbols($0)).tag($0) }
                        }
                        Picker("按键", selection: $draft.key) {
                            ForEach(VideoShortcut.keys, id: \.self) { Text($0).tag($0) }
                        }
                    }.labelsHidden()
                    .onChange(of: draft) { error = "" }
                    if !error.isEmpty { Text(error).foregroundStyle(.orange) }
                    HStack {
                        Button("恢复默认") { draft = action.standard }
                        Spacer()
                        Button("应用") {
                            do {
                                try state.bind(action, to: draft)
                                editing = false
                            } catch { self.error = error.localizedDescription }
                        }.buttonStyle(.borderedProminent)
                    }
                }.padding().frame(width: 252)
            }
        }
    }
}

struct ScreenPermissionControls: View {
    @ObservedObject var state: Controller

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack {
                Button("打开系统设置…") { state.openScreenPermissions() }
                Button("在 Finder 中显示") { state.revealApplication() }
                if state.checkingAccess {
                    ProgressView().controlSize(.small)
                } else {
                    Button("检测屏幕权限") { Task { await state.checkAccess() } }
                }
            }.controlSize(.small)
            if state.accessDenied {
                Text("列表里没有 LineLens？点「＋」添加 Finder 中选中的应用。若开关已开启但仍无法录屏，先点「−」移除旧记录，再重新添加。")
                    .font(.caption).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
            }
        }
    }
}
