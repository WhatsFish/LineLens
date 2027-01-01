import SwiftUI

struct ProviderIcon: View {
    let provider: Provider
    var size: CGFloat = 30

    private static let images: [String: NSImage] = {
        #if LINELENS_TOOLS
        let folder = URL(fileURLWithPath: "shared/provider-icons", isDirectory: true)
        #else
        guard let folder = Bundle.main.resourceURL?.appendingPathComponent("provider-icons") else { return [:] }
        #endif
        var result: [String: NSImage] = [:]
        for provider in Provider.presets {
            result[provider.id] = NSImage(contentsOf: folder.appendingPathComponent(provider.id + ".svg"))
        }
        if let app = NSWorkspace.shared.urlForApplication(withBundleIdentifier: "com.yetone.magpie") {
            result[Provider.magpie.id] = NSWorkspace.shared.icon(forFile: app.path)
        }
        return result
    }()

    var body: some View {
        Group {
            if let image = Self.images[provider.id] {
                Image(nsImage: image).resizable().scaledToFit()
                    .padding(provider == .magpie ? 0 : size * 0.15)
                    .background(provider == .magpie ? Color.clear : Color.white,
                                in: RoundedRectangle(cornerRadius: size * 0.25))
            } else {
                Image(systemName: provider == .magpie ? "bird.fill" : "network")
                    .font(.system(size: size * 0.55)).foregroundStyle(.tint)
                    .frame(width: size, height: size)
                    .background(.quaternary, in: RoundedRectangle(cornerRadius: size * 0.25))
            }
        }.frame(width: size, height: size).accessibilityHidden(true)
    }
}

struct SettingsView: View {
    @ObservedObject var state: Controller

    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            ModelConnections(state: state)
            preferences
        }.textFieldStyle(.roundedBorder).controlSize(.large)
    }

    @ViewBuilder private var preferences: some View {
        Divider()
        ScreenPermissionControls(state: state)
        Divider()
        VStack(alignment: .leading, spacing: 8) {
            Text("视频快捷键").font(.headline)
            ForEach(VideoAction.allCases, id: \.self) { action in
                ShortcutRow(state: state, action: action)
            }
            if !state.shortcutError.isEmpty { Text(state.shortcutError).foregroundStyle(.orange) }
        }.controlSize(.regular)
        Divider()
        VStack(alignment: .leading, spacing: 6) {
            Toggle("收藏时保存台词画面", isOn: $state.saveStills).toggleStyle(.switch).controlSize(.small)
            Text("保存视频窗口画面和标题，可能包含网页内容。仅存本机，文字备份不含图片。")
                .font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
        }
        Divider()
        MaiMemoSettings(sync: state.maiMemo, book: state.notebook)
        Divider()
        MenuBarPreference(state: state)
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
}

private struct ModelConnections: View {
    @ObservedObject var state: Controller
    @State private var editing: Service?
    @State private var revision = 0
    @State private var local: [Provider: [String]] = [:]
    @State private var services: [Service]

    init(state: Controller) {
        self.state = state
        _services = State(initialValue: Self.profiles(state))
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack(spacing: 12) {
                Text("学习方式").font(.title2.bold())
                Spacer()
                Button { revision += 1 } label: {
                    Image(systemName: "arrow.clockwise")
                }.help("刷新连接状态并检测本机服务").accessibilityLabel("刷新连接状态")
                if !services.isEmpty {
                    Button { state.browseServices() } label: {
                        Label("添加服务", systemImage: "plus")
                    }.foregroundStyle(.tint)
                }
            }.buttonStyle(.plain)
            Button {
                revision = 0
                local = [:]
                state.useLocalMode()
            } label: {
                HStack(spacing: 10) {
                    Image(systemName: "book.closed").font(.title2).frame(width: 34)
                    VStack(alignment: .leading, spacing: 4) {
                        Text("本地查词").font(.headline)
                        Text("词典已内置 · 点词、发音、收藏和墨墨同步").font(.callout).foregroundStyle(.secondary)
                    }
                    Spacer()
                    if state.localMode { Image(systemName: "checkmark.circle.fill").foregroundStyle(.tint) }
                }.padding(12).background(Color.teal.opacity(state.localMode ? 0.12 : 0.03), in: RoundedRectangle(cornerRadius: 12))
            }.buttonStyle(.plain).accessibilityAddTraits(state.localMode ? .isSelected : [])
            if state.localMode, #available(macOS 15, *) {
                LocalTranslation(state: state).padding(.horizontal, 12)
            }
            if services.isEmpty {
                HStack {
                    Label("AI 精读与跟看重点", systemImage: "sparkles").font(.headline)
                    Spacer()
                    Button("连接模型") { state.browseServices() }
                }
            } else {
                VStack(spacing: 0) {
                    ForEach(services) { service in
                        if service.id != services.first?.id { Divider().padding(.leading, 55) }
                        ConnectionRow(service: service, active: !state.localMode && state.service.id == service.id,
                                      refresh: revision, checkStatus: !state.localMode || revision > 0, select: { select(service) }, edit: { editing = service })
                    }
                }
                .background(.primary.opacity(0.045), in: RoundedRectangle(cornerRadius: 14))
            }
            ForEach(Provider.allCases.filter { local[$0] != nil }, id: \.id) { provider in
                Button {
                    state.browseServices()
                    state.setupPage = .connect(provider, local[provider] ?? [])
                } label: {
                    Label("连接检测到的 \(provider.name)", systemImage: "plus.circle")
                }.buttonStyle(.plain).foregroundStyle(.tint)
            }
        }
        .controlSize(.regular)
        .sheet(item: $editing, onDismiss: {
            services = Self.profiles(state)
            if !state.localMode { revision += 1 }
        }) { service in
            ScrollView {
                ServiceEditor(state: state, editing: service).padding(24)
            }.frame(width: 470, height: 490)
        }
        #if !LINELENS_SCREENSHOTS
        .task(id: state.localMode && revision == 0 ? -1 : revision) {
            guard !state.localMode || revision > 0 else { return }
            let configured = Set(services.map(\.provider))
            let discovered = await Service.discoverLocal(excluding: configured)
            if !Task.isCancelled { local = discovered }
        }
        #endif
    }

    private static func profiles(_ state: Controller) -> [Service] {
        #if LINELENS_SCREENSHOTS
        guard let kimi = Provider.presets.first(where: { $0.id == "moonshotai-cn" }) else { return [state.service] }
        return [Service(provider: kimi, address: kimi.address, model: "kimi-k3.2-flash", chat: true), state.service]
        #else
        var services = Service.saved()
        guard !state.localMode else { return services }
        if !services.contains(where: { $0.id == state.service.id }) {
            services.insert(state.service, at: 0)
        }
        return services
        #endif
    }

    private func select(_ service: Service) {
        guard state.localMode || service != state.service else { return }
        state.activate(service)
    }
}

private struct ConnectionRow: View {
    let service: Service
    let active: Bool
    let refresh: Int
    let checkStatus: Bool
    let select: () -> Void
    let edit: () -> Void
    #if LINELENS_SCREENSHOTS
    @State private var status: Service.ConnectionStatus = .connected
    #else
    @State private var status: Service.ConnectionStatus = .checking
    #endif
    @State private var hovered = false

    var body: some View {
        HStack(spacing: 10) {
            Button {
                if checkStatus && (status == .needsKey || status == .locked || status == .denied) { edit() }
                else { select() }
            } label: {
                HStack(spacing: 10) {
                    ProviderIcon(provider: service.provider, size: 34)
                        .overlay(alignment: .bottomTrailing) {
                            if active {
                                Image(systemName: "checkmark.circle.fill").font(.system(size: 14, weight: .bold))
                                    .symbolRenderingMode(.palette).foregroundStyle(.white, Color.teal)
                                    .background(.background, in: Circle()).offset(x: 3, y: 3)
                            }
                        }
                    VStack(alignment: .leading, spacing: 4) {
                        Text(service.displayName).font(.headline).lineLimit(1).truncationMode(.middle)
                        Text(service.model).font(.callout).foregroundStyle(.secondary).lineLimit(1)
                            .truncationMode(.middle).help(service.model)
                    }
                    Spacer(minLength: 0)
                    HStack(spacing: 5) {
                        if !checkStatus { Text("已保存").font(.caption).foregroundStyle(.secondary) }
                        else if status == .checking { ProgressView().controlSize(.mini) }
                        else { Circle().fill(status == .connected ? Color.green : Color.secondary).frame(width: 6, height: 6) }
                        if checkStatus { Text(status.rawValue).font(.caption).foregroundStyle(.secondary) }
                    }.fixedSize().help(status.hint)
                }.contentShape(Rectangle())
            }.buttonStyle(.plain).accessibilityAddTraits(active ? .isSelected : [])
            Button(action: edit) {
                Image(systemName: "slider.horizontal.3").frame(width: 26, height: 28).contentShape(Rectangle())
            }.buttonStyle(.plain).foregroundStyle(.secondary)
                .accessibilityLabel("编辑 \(service.displayName)").help("编辑连接或测试精读")
        }
        .padding(.horizontal, 13).padding(.vertical, 11)
        .background(active ? Color.teal.opacity(0.12) : Color.primary.opacity(hovered ? 0.04 : 0),
                    in: RoundedRectangle(cornerRadius: 12))
        .onHover { hovered = $0 }
        .task(id: checkStatus ? refresh : -1) {
            guard checkStatus else { return }
            #if !LINELENS_SCREENSHOTS
            status = .checking
            let result = await service.connectionStatus()
            if !Task.isCancelled { status = result }
            #endif
        }
    }
}

struct ServiceEditor: View {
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
    @State private var previewTranslation = ""

    @Environment(\.dismiss) private var dismiss
    private let editing: Service?
    private var guided: Bool { editing == nil }
    private let discovered: [String]
    @State private var advanced = false

    init(state: Controller, provider: Provider, discovered: [String]) {
        self.state = state
        self.editing = nil
        self.discovered = discovered
        var service = provider == .custom ? Service(provider: .custom, address: "", model: "", chat: true) : Service.load(provider)
        if provider.local {
            service.address = provider.address
            if !discovered.contains(service.model) { service.model = discovered.first ?? "" }
        }
        _draft = State(initialValue: service)
        _models = State(initialValue: discovered)
        #if LINELENS_SCREENSHOTS
        _keyReady = State(initialValue: true)
        _loadedAccount = State(initialValue: service.account)
        #endif
    }

    init(state: Controller, editing: Service) {
        self.state = state
        self.editing = editing
        self.discovered = []
        _draft = State(initialValue: editing)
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
            if !previewTranslation.isEmpty { Text(previewTranslation).font(.headline) }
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

    private var guidedFields: some View {
        VStack(alignment: .leading, spacing: 18) {
            HStack {
                ProviderIcon(provider: draft.provider, size: 36)
                Text(draft.provider.name).font(.title.bold())
            }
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
                Text(state.setupPage?.step == .model ? "验证并连接" : "验证并开始").frame(maxWidth: .infinity, minHeight: 30)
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
                HStack {
                    ProviderIcon(provider: draft.provider)
                    Text(draft.provider.name).font(.title2.bold())
                    Spacer()
                    Button("取消") { dismiss() }.keyboardShortcut(.cancelAction)
                }
                if let hint = draft.provider.hint { Text(hint).font(.caption).foregroundStyle(.secondary) }
                addressFields
                keyField
                modelFields
                options
                status
                HStack {
                    Button("测试精读") { fetch(test: true) }.disabled(!valid || loading)
                    Spacer()
                    Button(!state.localMode && editing?.account == state.service.account ? "保存设置" : "保存并使用") {
                        do { try save() } catch { message = error.localizedDescription }
                    }.buttonStyle(.borderedProminent).disabled(!valid || loading)
                }
                Text("测试会发送固定英文例句，可能消耗服务商额度。截图留在本机。")
                    .font(.caption).foregroundStyle(.secondary)
            }
        }.textFieldStyle(.roundedBorder).controlSize(.large)
        #if !LINELENS_SCREENSHOTS
        .task(id: draft.account) {
            request?.cancel(); key = ""; originalKey = ""; keyReady = false; loading = false
            manualModel = false
            let presets = guided && draft.provider.local && draft.address == draft.provider.address ? discovered : draft.provider.models
            models = guided ? presets : presets + Service.textModels(draft.cached).filter { !presets.contains($0) }
            message = ""
            guard (try? draft.url()) != nil else { message = "请填写完整地址，远程服务使用 HTTPS。"; return }
            if draft.provider == .custom, editing?.account != draft.account,
               Service.saved().contains(where: { $0.account == draft.account }) {
                message = "这个接口已添加，请在学习方式中编辑。"
                return
            }
            do {
                key = try Secrets.read(draft.account)
                originalKey = key; loadedAccount = draft.account; keyReady = true
                if ready && !guided && draft.provider != .custom && draft.account == editing?.account {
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
        previewTranslation = ""
        message = test ? "正在测试与 \(draft.model) 的连接…" : "正在获取模型列表…"
        draft.model = draft.model.trimmingCharacters(in: .whitespacesAndNewlines)
        let initial = draft
        let token = cleanKey
        request = Task {
            defer { if !Task.isCancelled { loading = false } }
            do {
                if !test {
                    let ids = try await initial.models(key: token, cache: !guided && !state.localMode)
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
                let onboarding = start && state.setupPage?.step == .model
                let sample = onboarding ? try StudyScene.load().line : "I like lukewarm coffee."
                let reply = try await Tutor.explainWithKey(sample, context: "", service: selected, key: token) { _, partial in
                    guard onboarding, !Task.isCancelled, let partial, selected == draft, token == cleanKey else { return }
                    previewTranslation = String(partial.prefix(while: { !$0.isNewline }))
                }
                try Task.checkCancellation()
                if onboarding {
                    guard case .tourConnect(let provider, _) = state.setupPage, provider == selected.provider else { return }
                }
                guard selected == draft, token == cleanKey else {
                    message = "配置已更改，请重新测试。"
                    return
                }
                let card = try Tutor.validatedSample(reply, source: sample)
                message = "精读通过 · " + card.translation
                if start {
                    try save()
                    if onboarding { state.setupPage = .verified(sample, card) }
                    else if !state.settings { state.showValidatedLesson(line: sample, reply: reply, card: card) }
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
        guard ready else { throw Issue("请重新确认服务地址和密钥。") }
        if cleanKey != originalKey { try Secrets.store(cleanKey, account: draft.account) }
        state.activate(draft, replacing: editing, keyChanged: cleanKey != originalKey)
        if !guided { dismiss() }
        else if state.setupPage?.step == nil { state.setupPage = nil }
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
            Text(state.localMode && action == .read ? "暂停查词" : action.title)
            Spacer()
            Button(state.shortcut(action).label) {
                error = ""
                draft = state.shortcut(action)
                editing = true
            }.frame(minWidth: 80, alignment: .trailing)
            .help("更改快捷键")
            .popover(isPresented: $editing) {
                VStack(alignment: .leading, spacing: 12) {
                    Text(state.localMode && action == .read ? "暂停查词" : action.title).font(.headline)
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

struct MenuBarPreference: View {
    @ObservedObject var state: Controller

    var body: some View {
        HStack {
            Text("在菜单栏显示 LineLens 图标")
            Spacer()
            Toggle("在菜单栏显示 LineLens 图标", isOn: $state.menuVisible)
                .labelsHidden().toggleStyle(.switch).controlSize(.small)
        }.help("跟看或遮挡字幕时会临时显示图标。也可以从 Dock 或 ⌘ Tab 返回。")
    }
}

struct ScreenPermissionControls: View {
    @ObservedObject var state: Controller

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack(spacing: 8) {
                Text("屏幕录制权限").font(.headline)
                if state.checkingAccess {
                    ProgressView().controlSize(.small)
                } else if state.screenAuthorized {
                    Label("已开启", systemImage: "checkmark.circle.fill").foregroundStyle(.tint).font(.callout)
                } else {
                    Text("未开启").foregroundStyle(.secondary).font(.callout)
                }
                Spacer()
                if !state.screenAuthorized {
                    Button("打开系统设置…") { state.openScreenPermissions() }.buttonStyle(.borderedProminent)
                }
                Button("重新检测") { Task { await state.checkAccess() } }.disabled(state.checkingAccess)
            }.controlSize(.regular)
            if !state.screenAuthorized {
                Text("开启后，可从视频画面识别台词、跟看字幕和自动遮挡中文。")
                    .font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
            }
            if state.settings && !state.screenAccessError.isEmpty {
                Text(state.screenAccessError).font(.callout).foregroundStyle(.secondary)
            }
            DisclosureGroup("权限排查") {
                VStack(alignment: .leading, spacing: 8) {
                    Text("在系统设置的「隐私与安全性」中打开「屏幕与系统音频录制」，点「＋」添加下方应用，按系统提示重新打开。")
                        .fixedSize(horizontal: false, vertical: true)
                    Text("当前运行位置：\(Bundle.main.bundlePath)").textSelection(.enabled)
                    HStack {
                        Button("在 Finder 中显示") { state.revealApplication() }
                        if state.screenAuthorized {
                            Button("打开系统设置…") { state.openScreenPermissions() }
                        }
                    }
                }.frame(maxWidth: .infinity, alignment: .leading).padding(.top, 6)
            }.font(.callout).foregroundStyle(.secondary).controlSize(.small)
        }
        .onAppear { state.refreshScreenAccess() }
        .onReceive(NotificationCenter.default.publisher(for: NSApplication.didBecomeActiveNotification)) { _ in
            state.refreshScreenAccess()
        }
    }
}
