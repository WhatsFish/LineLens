import SwiftUI

struct StudyScene: Decodable {
    let line, translation, phrase, meaning, word: String
    let detail, definition: [String]
    let words: [String: [String]]
    let history: [[String]]

    static func load(_ resource: String = "lesson") throws -> StudyScene {
        #if LINELENS_TOOLS
        let url = URL(fileURLWithPath: "design/\(resource).json")
        #else
        guard let url = Bundle.main.url(forResource: resource, withExtension: "json") else {
            throw Issue("无法打开离线示例。")
        }
        #endif
        return try JSONDecoder().decode(Self.self, from: Data(contentsOf: url))
    }

    var answer: String {
        ([translation, "短语｜" + phrase + "｜" + meaning] + detail).joined(separator: "\n")
    }

    struct Highlight: Decodable {
        let heading: String
        let detail: [String]
    }
    let highlights: [Highlight]?

    func definition(for token: String) -> [String]? {
        token == word ? definition : words[token]
    }
}

enum SetupStep: String {
    case model, local, memo, screen, ready

    var index: Int {
        switch self {
        case .model, .local: return 1
        case .memo: return 2
        case .screen: return 3
        case .ready: return 4
        }
    }
}

private struct SetupButton: ButtonStyle {
    @Environment(\.isEnabled) private var enabled
    func makeBody(configuration: Configuration) -> some View {
        configuration.label.font(.headline).foregroundStyle(.white).fixedSize()
            .padding(.horizontal, 24).frame(minWidth: 114, minHeight: 38)
            .background(Color(red: 0.01, green: 0.43, blue: 0.41), in: Capsule())
            .contentShape(Capsule()).opacity(enabled ? (configuration.isPressed ? 0.7 : 1) : 0.45)
    }
}

struct FirstRunView: View {
    @ObservedObject var state: Controller
    let page: Controller.SetupPage

    var body: some View {
        switch page {
        case .welcome: welcome
        case .sample(let lesson): StudyView(state: lesson, sampleOwner: state)
        case .services: ServiceChoices(state: state)
        case .connect(let provider, let models):
            ScrollView {
                VStack(alignment: .leading, spacing: 26) {
                    Button { state.setupPage = .services } label: {
                        Label("选择其他服务", systemImage: "chevron.left")
                    }.buttonStyle(.plain).foregroundStyle(.tint).keyboardShortcut(.cancelAction)
                    ServiceEditor(state: state, provider: provider, discovered: models).id(provider.id)
                }.padding(32)
            }
        case .tour, .tourConnect, .verified:
            if let step = page.step {
                SetupFlow(state: state, sync: state.maiMemo, step: step, page: page).id(step)
            }
        }
    }

    private var welcome: some View {
        VStack(spacing: 0) {
            Spacer()
            Image(nsImage: NSApplication.shared.applicationIconImage).resizable().frame(width: 78, height: 78)
            Text("欢迎使用 LineLens").font(.system(size: 26, weight: .bold)).padding(.top, 12)
            Text("把喜欢的台词，变成学得会的英语。").font(.title3).foregroundStyle(.secondary).padding(.top, 8)
            VStack(alignment: .leading, spacing: 21) {
                feature("sparkles", "AI 精读", "结合上下文，读懂台词里的词义和语气。")
                feature("captions.bubble", "字幕跟看", "边看边积累，自动挑出值得学的表达。")
                feature("star", "收藏与复习", "保存单词和原句，也可以同步到墨墨。")
            }.padding(.vertical, 34)
            Button("开始设置") { state.advanceSetup(.model) }
                .buttonStyle(SetupButton()).keyboardShortcut(.defaultAction)
            Button(state.localMode ? "稍后设置" : "返回主页") { state.finishSetup() }.buttonStyle(.plain).foregroundStyle(.secondary).padding(.top, 14)
            Spacer()
        }.frame(maxWidth: .infinity).padding(24)
    }

    private func feature(_ icon: String, _ title: String, _ detail: String) -> some View {
        HStack(spacing: 15) {
            Image(systemName: icon).font(.title2).foregroundStyle(.tint).frame(width: 26)
            VStack(alignment: .leading, spacing: 4) {
                Text(title).font(.headline)
                Text(detail).foregroundStyle(.secondary)
            }
        }
    }
}

private struct SetupFlow: View {
    @ObservedObject var state: Controller
    @ObservedObject var sync: MaiMemoSync
    let step: SetupStep
    let page: Controller.SetupPage
    @State private var token = ""
    @State private var automatic = true
    @State private var changing = false
    @State private var compact = false
    @State private var verification: Task<Void, Never>?
    private var connected: Bool { sync.connected && !sync.needsRenewal && !sync.needsUnlock }
    private var choosing: Bool { state.localMode || changing }

    var body: some View {
        VStack(spacing: 0) {
            HStack(spacing: 8) {
                ForEach(Array(["欢迎", "AI 精读", "墨墨", "屏幕录制", "完成"].enumerated()), id: \.offset) { i, title in
                    if i > 0 { Rectangle().fill(.secondary.opacity(0.2)).frame(height: 1) }
                    HStack(spacing: 4) {
                        if i == step.index { Circle().fill(.tint).frame(width: 7, height: 7) }
                        Text(title).font(.callout.weight(i == step.index ? .bold : .regular))
                    }.fixedSize().foregroundStyle(i == step.index ? Color.primary : .secondary)
                }
            }.padding(.horizontal, 30).padding(.top, 38).padding(.bottom, 18)
            Divider()
            ScrollView {
                VStack(alignment: .leading, spacing: compact ? 12 : 20) {
                    content
                }.frame(maxWidth: 470, alignment: .leading)
                    .padding(.horizontal, 30).padding(.vertical, compact ? 14 : 30).frame(maxWidth: .infinity)
            }.id(contentID)
            Divider()
            HStack(spacing: 18) {
                Button(action: back) { Label("上一步", systemImage: "chevron.left") }
                    .buttonStyle(.plain).keyboardShortcut(.cancelAction)
                Spacer()
                actions
            }.padding(.horizontal, 30).frame(height: 76).disabled(sync.verifying || state.checkingAccess)
        }
        .onGeometryChange(for: Bool.self) { $0.size.height < 625 } action: { compact = $0 }
        .onDisappear { verification?.cancel() }
        .environment(\.openURL, OpenURLAction { url in
            state.openSetupLink(url)
            return .handled
        })
        .onAppear {
            if step == .memo { sync.checkKeychainAccess() }
            refresh()
        }
        .onReceive(NotificationCenter.default.publisher(for: NSApplication.didBecomeActiveNotification)) { _ in refresh() }
    }

    private func refresh() {
        if step == .screen || step == .ready { state.refreshScreenAccess() }
    }

    private var contentID: String {
        switch page {
        case .tourConnect(let provider, _): return provider.id
        case .verified: return "verified"
        default: return step.rawValue
        }
    }

    private func heading(_ icon: String, _ title: String, _ subtitle: String) -> some View {
        VStack(alignment: .leading, spacing: compact ? 6 : 10) {
            if compact {
                Label(title, systemImage: icon).font(.title2.bold())
            } else {
                Image(systemName: icon).font(.system(size: 30, weight: .medium)).foregroundStyle(.tint)
                Text(title).font(.system(size: 24, weight: .bold))
            }
            Text(subtitle).font(.body).foregroundStyle(.secondary).lineSpacing(3).fixedSize(horizontal: false, vertical: true)
        }
    }

    @ViewBuilder private var content: some View {
        switch page {
        case .tourConnect(let provider, let models):
            ServiceEditor(state: state, provider: provider, discovered: models).id(provider.id)
        case .verified(let sentence, let card):
            heading("checkmark.circle.fill", "AI 已连接", "以下是 \(state.service.model) 对测试台词的解读。")
            Text(sentence.replacingOccurrences(of: ", but ", with: ",\nbut ")).font(.system(size: 19, weight: .semibold, design: .serif)).fixedSize(horizontal: false, vertical: true)
            Text(card.translation).font(.title3.weight(.medium))
            Divider()
            VStack(alignment: .leading, spacing: compact ? 7 : 12) {
                ForEach(card.topics) { topic in
                    HStack(alignment: .firstTextBaseline, spacing: 12) {
                        Text(topic.label).font(.headline).foregroundStyle(.tint)
                        Text(topic.meaning)
                    }
                    if topic.id == card.topics.first?.id,
                       let section = card.sections.first(where: { $0.title == "本句用法" }) ?? card.sections.first {
                        ForEach(section.rows.indices, id: \.self) { index in
                            Text(LearningCard.formatted(section.rows[index])).lineSpacing(3).foregroundStyle(.secondary)
                        }
                    }
                }
            }
        default:
            switch step {
            case .model:
                if choosing {
                    heading("sparkles", "连接 AI 模型", "优先使用本机已运行的模型，或选择服务商填写 API Key。")
                    ServiceChoices(state: state, onboarding: true, compact: compact)
                } else {
                    heading("checkmark.circle.fill", "已选择 AI 精读", state.service.model)
                    Button("更换模型") { changing = true }
                }
            case .local:
                heading("book.closed", "使用本地查词", "词典已内置。点英文单词就能查释义、听发音和收藏。以后可以在设置中连接 AI，开启语境分析和自动提取。")
                if #available(macOS 15, *) {
                    LocalTranslation(state: state).padding(16).background(.primary.opacity(0.05), in: RoundedRectangle(cornerRadius: 12))
                    Text("整句翻译需要系统语言包。你可以先继续设置，稍后再下载。").foregroundStyle(.secondary)
                }
            case .memo: memo
            case .screen: screen
            case .ready: ready
            }
        }
    }

    @ViewBuilder private var memo: some View {
        if sync.needsUnlock {
            heading("lock", "墨墨同步已暂停", "LineLens 需要读取已保存的墨墨令牌。若 macOS 要求输入密码，请在系统弹窗中输入登录钥匙串密码。")
            Text(sync.automatic ? "授权后会恢复自动同步。" : "自动同步已关闭，本次仅同步待处理的收藏。")
                .foregroundStyle(.secondary)
        } else {
            memoSettings
        }
    }

    private var memoSettings: some View {
        VStack(alignment: .leading, spacing: 18) {
            heading("star", connected ? "已连接墨墨背单词" : "连接墨墨背单词", connected ? "已保存个人令牌，可以继续设置。" : "将收藏加入墨墨学习计划。跳过后，收藏仍保存在本机。")
            if !connected {
                Link(destination: MaiMemoSettings.tokenURL) {
                    Label("前往墨墨获取个人令牌", systemImage: "arrow.up.right.square")
                }
                SecureField("粘贴个人令牌（Token）", text: $token).textFieldStyle(.roundedBorder).controlSize(.large)
                    .disabled(sync.verifying)
                Text(sync.needsRenewal ? "请粘贴同一墨墨账号的新令牌。" : "令牌验证后会保存在这台 Mac 的钥匙串中。请在墨墨 App 里开启自动同步。")
                    .font(.callout).foregroundStyle(.secondary)
            }
            Toggle("自动同步收藏到墨墨", isOn: sync.connected ? Binding(get: { sync.automatic }, set: sync.setAutomatic) : $automatic)
                .toggleStyle(.switch).disabled(sync.verifying)
            Text("同步会发送已有和新收藏的词汇、短语及搭配，原句留在本机。取消收藏只影响本机。")
                .font(.callout).foregroundStyle(.secondary)
            if !sync.message.isEmpty { Text(sync.message).foregroundStyle(.secondary) }
        }
    }

    private var screen: some View {
        VStack(alignment: .leading, spacing: 18) {
            if state.screenAuthorized {
                heading("checkmark.circle.fill", "屏幕录制已开启", "现在可以从视频画面识别字幕，使用随看精读、字幕跟看和中文字幕遮挡。")
            } else {
                heading("macwindow", "允许识别视频字幕", "LineLens 需要屏幕录制权限来读取视频字幕。截图在本机处理。")
                VStack(alignment: .leading, spacing: 12) {
                    Text("1.  打开「系统设置」→「隐私与安全性」→「屏幕与系统音频录制」。")
                    VStack(alignment: .leading, spacing: 5) {
                        Text("2.  开启 LineLens，按系统提示退出并重新打开。")
                        Text("设置已保存，重新打开后会回到这一步。")
                            .font(.footnote).foregroundStyle(.secondary).padding(.leading, 19)
                    }
                    Button("未列出？点「＋」添加，在 Finder 中显示 LineLens") { state.revealApplication() }.buttonStyle(.link)
                }
                Button("重新检测权限") { Task { await state.checkAccess() } }.disabled(state.checkingAccess)
                if !state.notice.isEmpty { Text(state.notice).foregroundStyle(.secondary) }
            }
        }.lineSpacing(3)
    }

    private var ready: some View {
        VStack(alignment: .leading, spacing: 18) {
            heading("checkmark.circle.fill", "准备就绪", state.screenAuthorized ? "打开视频，暂停在想学的台词上，试试下面的快捷键。" : "先从一句英文开始。你可以随时在设置里开启屏幕录制，直接从视频识别字幕。")
            if state.screenAuthorized {
                ForEach(VideoAction.allCases, id: \.self) { action in
                    HStack {
                        Text(state.localMode && action == .read ? "暂停查词" : action.title)
                        Spacer()
                        Text(state.shortcut(action).label).font(.headline).padding(.horizontal, 10).padding(.vertical, 6)
                            .background(.primary.opacity(0.06), in: RoundedRectangle(cornerRadius: 6))
                    }
                }
                if !state.shortcutError.isEmpty { Text(state.shortcutError).foregroundStyle(.orange) }
            } else {
                Label("在主页粘贴英文台词", systemImage: "doc.on.clipboard")
                Label(state.localMode ? "点单词查释义、听发音" : "点「精读整句」查看语境讲解", systemImage: state.localMode ? "book" : "sparkles")
                Label(connected ? "收藏生词，在单词本里同步到墨墨" : "收藏生词，在单词本里复习", systemImage: "star")
            }
        }
    }

    private func back() {
        switch page {
        case .tourConnect: state.advanceSetup(.model)
        case .verified:
            changing = false
            state.advanceSetup(.model)
        default:
            switch step {
            case .model:
                if changing { changing = false } else { state.backToWelcome() }
            case .local: state.advanceSetup(.model)
            case .memo: state.advanceSetup(state.localMode ? .local : .model)
            case .screen: state.advanceSetup(.memo)
            case .ready: state.advanceSetup(.screen)
            }
        }
    }

    @ViewBuilder private var actions: some View {
        switch page {
        case .verified: next(.memo)
        case .tourConnect: skipAI
        default:
            switch step {
            case .model:
                if choosing { skipAI } else { next(.memo) }
            case .local: next(.memo)
            case .memo:
                if sync.needsUnlock {
                    Button("稍后处理") { state.advanceSetup(.screen) }.buttonStyle(.plain)
                    Button("授权并同步") { sync.syncNow() }.buttonStyle(SetupButton()).disabled(sync.busy)
                } else if connected { next(.screen) }
                else {
                    Button("跳过") { state.advanceSetup(.screen) }.buttonStyle(.plain)
                    Button(sync.verifying ? "正在验证…" : "验证并继续") {
                        verification = Task {
                            if await sync.connect(token, automatically: sync.connected ? sync.automatic : automatic),
                               !Task.isCancelled, state.setupPage?.step == .memo {
                                token = ""
                                state.advanceSetup(.screen)
                            }
                        }
                    }.buttonStyle(SetupButton()).keyboardShortcut(.defaultAction)
                        .disabled(token.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty || sync.busy)
                }
            case .screen:
                if state.screenAuthorized { next(.ready) }
                else {
                    Button("跳过") { state.advanceSetup(.ready) }.buttonStyle(.plain)
                    Button("打开系统设置…") { state.openScreenPermissions() }.buttonStyle(SetupButton())
                }
            case .ready:
                Button("开始使用") { state.finishSetup() }.buttonStyle(SetupButton()).keyboardShortcut(.defaultAction)
            }
        }
    }

    private var skipAI: some View {
        Button("跳过 AI，使用本地查词") {
            state.chooseLocalSetup()
        }.buttonStyle(.plain).foregroundStyle(.secondary)
    }

    private func next(_ target: SetupStep) -> some View {
        Button("下一步") { state.advanceSetup(target) }.buttonStyle(SetupButton()).keyboardShortcut(.defaultAction)
    }
}

private struct ServiceChoices: View {
    @ObservedObject var state: Controller
    var onboarding = false
    var compact = false
    #if LINELENS_SCREENSHOTS
    @State private var found: [Provider: [String]] = [.magpie: ["English"]]
    #else
    @State private var found: [Provider: [String]] = [:]
    #endif
    @State private var scanning = false
    @State private var revision = 0
    private var local: [Provider] {
        let providers = Provider.allCases.filter(\.local)
        return providers.filter { found[$0] != nil } + providers.filter { found[$0] == nil }
    }

    var body: some View {
        Group {
            if onboarding { onboardingList }
            else {
                ScrollView {
                    VStack(alignment: .leading, spacing: 18) {
                        Button { state.setupPage = nil } label: {
                            Label("返回", systemImage: "chevron.left")
                        }.buttonStyle(.plain).foregroundStyle(.tint).keyboardShortcut(.cancelAction)
                        Text(state.settings ? "添加服务" : "连接 AI 模型").font(.title.bold())
                        if state.localMode { Text("精读会把台词和前文发给所选模型。").foregroundStyle(.secondary) }
                        list
                    }.frame(maxWidth: 480, alignment: .leading).padding(28).frame(maxWidth: .infinity)
                }
            }
        }
        #if !LINELENS_SCREENSHOTS
        .task(id: revision) {
            scanning = true
            let result = await Service.discoverLocal()
            guard !Task.isCancelled else { return }
            found = result
            scanning = false
        }
        #endif
    }

    private func select(_ provider: Provider) {
        let models = found[provider] ?? []
        state.setupPage = onboarding ? .tourConnect(provider, models) : .connect(provider, models)
    }

    private var onboardingList: some View {
        VStack(alignment: .leading, spacing: compact ? 10 : 16) {
            HStack {
                Text("本机服务").font(.headline)
                Spacer()
                if scanning { ProgressView().controlSize(.small) }
                else {
                    Button("重新检测") { revision += 1 }.buttonStyle(.plain).foregroundStyle(.tint)
                }
            }
            let detected = local.filter { found[$0]?.isEmpty == false }
            if !detected.isEmpty { choices(detected) }
            else if !scanning { Text("暂未检测到运行中的本机模型").foregroundStyle(.secondary) }
            Text("使用 API Key").font(.headline).padding(.top, 4)
            LazyVGrid(columns: [GridItem(.flexible()), GridItem(.flexible())], spacing: 8) {
                ForEach(Provider.presets.filter { !$0.local }, id: \.id) { provider in
                    Button { select(provider) } label: {
                        HStack(spacing: 9) {
                            ProviderIcon(provider: provider, size: 23)
                            Text(provider.name).lineLimit(1).minimumScaleFactor(0.85)
                            Spacer(minLength: 0)
                        }.padding(.horizontal, 12).frame(height: compact ? 35 : 40)
                            .background(.primary.opacity(0.045), in: RoundedRectangle(cornerRadius: 10))
                            .contentShape(Rectangle())
                    }.buttonStyle(.plain)
                }
            }
            Menu("手动配置本机服务或自定义接口") {
                ForEach(local, id: \.id) { provider in
                    Button(provider.name) { select(provider) }
                }
                Divider()
                Button("自定义接口") { select(.custom) }
            }.menuStyle(.borderlessButton).fixedSize()
        }
    }

    private var list: some View {
        VStack(alignment: .leading, spacing: 18) {
            VStack(alignment: .leading, spacing: 8) {
                HStack {
                    Text("本机服务").font(.headline).foregroundStyle(.secondary)
                    Spacer()
                    if scanning { ProgressView().controlSize(.small) }
                    else {
                        Button { revision += 1 } label: { Label("重新检测", systemImage: "arrow.clockwise") }
                            .buttonStyle(.plain).foregroundStyle(.tint)
                    }
                }
                choices(local)
            }
            VStack(alignment: .leading, spacing: 8) {
                Text("使用服务商的 API Key").font(.headline).foregroundStyle(.secondary)
                choices(Provider.presets.filter { !$0.local })
            }
            Button { select(.custom) } label: {
                HStack(spacing: 10) {
                    ProviderIcon(provider: .custom, size: 24)
                    Text("自定义接口")
                }.padding(.leading, 14)
            }.buttonStyle(.plain).foregroundStyle(.tint)
        }
    }

    private func choices(_ providers: [Provider]) -> some View {
        VStack(spacing: 0) {
            ForEach(providers, id: \.id) { provider in
                if provider != providers.first { Divider().padding(.horizontal, 14) }
                Button { select(provider) } label: {
                    HStack(spacing: 10) {
                        ProviderIcon(provider: provider, size: 24)
                        Text(provider.name).font(.body.weight(.medium))
                        Spacer()
                        if let models = found[provider], !models.isEmpty {
                            Label("已检测到 · \(models.count) 个模型", systemImage: "checkmark.circle.fill")
                                .foregroundStyle(.tint).font(.callout)
                        } else if provider.local && !scanning {
                            Text("未检测到模型").font(.caption).foregroundStyle(.secondary)
                        }
                        Image(systemName: "chevron.right").font(.caption.bold()).foregroundStyle(.tertiary)
                    }.padding(.horizontal, 14).frame(height: 41).contentShape(Rectangle())
                }.buttonStyle(.plain)
            }
        }.background(.primary.opacity(0.045), in: RoundedRectangle(cornerRadius: 12))
    }
}
