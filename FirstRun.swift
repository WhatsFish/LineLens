import SwiftUI

struct StudyScene: Decodable {
    let line, translation, phrase, meaning, word: String
    let detail, definition: [String]
    let words: [String: [String]]
    let history: [[String]]

    static func load() throws -> StudyScene {
        #if LINELENS_TOOLS
        let url = URL(fileURLWithPath: "design/scene.json")
        #else
        guard let url = Bundle.main.url(forResource: "scene", withExtension: "json") else {
            throw Issue("无法打开离线示例。")
        }
        #endif
        return try JSONDecoder().decode(Self.self, from: Data(contentsOf: url))
    }

    var answer: String {
        ([translation, "短语｜" + phrase + "｜" + meaning] + detail).joined(separator: "\n")
    }

    func definition(for token: String) -> [String]? {
        token == word ? definition : words[token]
    }
}

struct FirstRunView: View {
    @ObservedObject var state: Controller
    let page: Controller.SetupPage

    var body: some View {
        switch page {
        case .welcome:
            welcome
        case .sample(let lesson):
            StudyView(state: lesson, sampleOwner: state)
        case .services:
            ServiceChoices(state: state)
        case .connect(let provider, let models):
            ScrollView {
                VStack(alignment: .leading, spacing: 26) {
                    Button { state.setupPage = .services } label: {
                        Label("选择其他服务", systemImage: "chevron.left")
                    }.buttonStyle(.plain).foregroundStyle(.tint).keyboardShortcut(.cancelAction)
                    ServiceEditor(state: state, provider: provider, discovered: models).id(provider.id)
                }.padding(32)
            }
        }
    }

    private var welcome: some View {
        VStack(spacing: 0) {
            Spacer()
            Image(nsImage: NSApplication.shared.applicationIconImage).resizable().frame(width: 76, height: 76)
            Text("LineLens").font(.system(size: 30, weight: .bold, design: .rounded))
            Text("看剧时遇到生词，点一下就能查。")
                .font(.title3).foregroundStyle(.secondary).padding(.top, 6)
            VStack(spacing: 14) {
                Button {
                    if state.localMode {
                        state.useLocalMode()
                        state.startLocalExample()
                    }
                    else { state.setupPage = nil }
                } label: {
                    Label(state.localMode ? "开始本地查词" : "返回主页", systemImage: "book")
                        .font(.headline).frame(maxWidth: .infinity, minHeight: 44).foregroundStyle(.white)
                        .background(Color(red: 0.02, green: 0.43, blue: 0.41), in: Capsule())
                }.buttonStyle(.plain).keyboardShortcut(.defaultAction)
                if state.localMode {
                    Text("直接查词、听发音，收藏后可连接墨墨复习")
                        .font(.callout).foregroundStyle(.secondary)
                }
                Divider().padding(.vertical, 6)
                Button(action: state.previewAI) {
                    HStack(spacing: 12) {
                        Image(systemName: "sparkles").font(.title2).foregroundStyle(.tint)
                        VStack(alignment: .leading, spacing: 5) {
                            Text("体验 AI 精读").font(.headline)
                            Text("结合前文讲解台词，跟看时自动提取重点。")
                                .font(.callout).foregroundStyle(.secondary)
                        }
                        Spacer()
                        Image(systemName: "chevron.right").foregroundStyle(.secondary)
                    }.padding(14).background(.primary.opacity(0.05), in: RoundedRectangle(cornerRadius: 12))
                }.buttonStyle(.plain)
                Button(state.localMode ? "已有模型？连接 AI" : "管理模型") { state.connectModel() }
                    .buttonStyle(.plain).foregroundStyle(.tint)
                if !state.notice.isEmpty { Text(state.notice).foregroundStyle(.orange).lineLimit(2) }
            }.padding(.top, 28).frame(maxWidth: 342)
            Spacer()
        }.frame(maxWidth: .infinity)
            .onExitCommand { state.setupPage = nil }
    }
}

private struct ServiceChoices: View {
    @ObservedObject var state: Controller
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
        ScrollView {
            VStack(alignment: .leading, spacing: 18) {
                Button { state.setupPage = state.returnToWelcome ? .welcome : nil } label: {
                    Label("返回", systemImage: "chevron.left")
                }.buttonStyle(.plain).foregroundStyle(.tint).keyboardShortcut(.cancelAction)
                Text(state.settings ? "添加服务" : "连接 AI 模型").font(.title.bold())
                if state.localMode {
                    Text("精读会把台词和前文发给所选模型。跟看时也可以自动提取值得学的表达。")
                        .font(.callout).foregroundStyle(.secondary)
                }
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
                Button { state.setupPage = .connect(.custom, []) } label: {
                    HStack(spacing: 10) {
                        ProviderIcon(provider: .custom, size: 24)
                        Text("自定义接口")
                    }.padding(.leading, 14)
                }.buttonStyle(.plain).foregroundStyle(.tint)
            }.frame(maxWidth: 480, alignment: .leading).padding(28).frame(maxWidth: .infinity)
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

    private func choices(_ providers: [Provider]) -> some View {
        VStack(spacing: 0) {
            ForEach(providers, id: \.id) { provider in
                if provider != providers.first { Divider().padding(.horizontal, 14) }
                Button { state.setupPage = .connect(provider, found[provider] ?? []) } label: {
                    HStack(spacing: 10) {
                        ProviderIcon(provider: provider, size: 24)
                        Text(provider.name).font(.body.weight(.medium))
                        Spacer()
                        if let models = found[provider] {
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
