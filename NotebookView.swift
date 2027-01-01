import SwiftUI
import UniformTypeIdentifiers

struct BookmarkButton: View {
    @ObservedObject var book: Notebook
    let entry: NotebookEntry
    let original: String?
    let still: CaptionStill?
    @State private var removing: NotebookEntry?
    var body: some View {
        let saved = book.entries.first { $0.key == entry.key } ?? book.entries.first {
            $0.kind == entry.kind && $0.sentence == entry.sentence && $0.wordIndex == entry.wordIndex && $0.term == original?.lowercased()
        }
        Button {
            if let saved, !saved.note.isEmpty {
                removing = saved
            } else {
                book.perform {
                    if let saved { try book.remove([saved.id]) }
                    else { try book.save(entry, still: still) }
                }
            }
        } label: {
            Image(systemName: saved == nil ? "star" : "star.fill")
                .font(.system(size: 17)).foregroundStyle(saved == nil ? Color.secondary : .orange)
                .frame(width: 24, height: 24).contentShape(Rectangle())
        }.buttonStyle(.plain)
            .help(saved == nil ? "加入单词本 · \(entry.expression)" : "取消收藏")
            .accessibilityLabel(saved == nil ? "加入单词本 · \(entry.expression)" : "取消收藏")
            .alert("取消收藏也会删除个人笔记", isPresented: Binding(get: { removing != nil }, set: { if !$0 { removing = nil } }), presenting: removing) { item in
                Button("取消", role: .cancel) {}
                Button("删除", role: .destructive) { book.perform { try book.remove([item.id]) } }
            }
            .notebookError(book)
    }
}

private extension View {
    func notebookError(_ book: Notebook) -> some View {
        alert("单词本", isPresented: Binding(get: { book.error != nil }, set: { if !$0 { book.error = nil } })) {
            Button("好") { book.error = nil }
        } message: { Text(book.error ?? "") }
    }
}

@MainActor private func saveFile(_ name: String, content: Data) throws -> Bool {
    let panel = NSSavePanel()
    panel.nameFieldStringValue = name
    guard panel.runModal() == .OK, let url = panel.url else { return false }
    try content.write(to: url, options: .atomic)
    return true
}

struct NotebookView: View {
    @ObservedObject var book: Notebook
    @ObservedObject var sync: MaiMemoSync
    @State private var query = ""
    @State private var kind = "全部"
    @State private var detail: NotebookEntry?
    @State private var selecting = false
    @State private var selection = Set<UUID>()
    @State private var deleting = false
    @State private var showConnection = false
    @State private var feedback = ""

    private var results: [NotebookEntry] {
        book.entries.filter { (kind == "全部" || $0.kind == kind) && $0.matches(query) }
    }
    private var scope: [NotebookEntry] {
        selecting ? results.filter { selection.contains($0.id) } : results
    }
    var body: some View {
        VStack(spacing: 12) {
            HStack {
                Text("单词本").font(.title2.bold())
                Text("\(results.count) 项").foregroundStyle(.secondary)
                Spacer()
                Button(selecting ? "完成" : "选择") {
                    selecting.toggle()
                    selection.removeAll()
                }.disabled(!selecting && results.isEmpty)
                Menu {
                    Button("导出 Anki 文本…") { export("Anki.txt", NotebookExport.anki(scope)) }.disabled(scope.isEmpty)
                    Button("导出 CSV…") { export("Notebook.csv", NotebookExport.csv(scope)) }.disabled(scope.isEmpty)
                    Divider()
                    Button("备份单词本文字…") {
                        book.perform { _ = try saveFile("LineLens-Backup.json", content: book.backup()) }
                    }.disabled(book.entries.isEmpty)
                    Button("合并本地备份…") { restore() }
                } label: { Image(systemName: "ellipsis.circle") }.menuStyle(.borderlessButton).fixedSize().help("导出与备份")
            }
            HStack {
                Image(systemName: "magnifyingglass").foregroundStyle(.secondary)
                TextField("搜索表达、释义、台词或笔记", text: $query).textFieldStyle(.plain)
                if !query.isEmpty {
                    Button { query = "" } label: { Image(systemName: "xmark.circle.fill") }.buttonStyle(.plain)
                }
            }.padding(9).background(.quaternary, in: RoundedRectangle(cornerRadius: 9))
            Picker("类型", selection: $kind) {
                ForEach(["全部", "词汇", "短语", "搭配", "句式", "语境"], id: \.self) { Text($0) }
            }.pickerStyle(.segmented).labelsHidden()
            if results.isEmpty {
                Group {
                    if book.entries.isEmpty {
                        ContentUnavailableView("还没有收藏", systemImage: "star", description: Text("点台词中的单词，再点释义旁的 ☆，就能把它和原句一起保存在这里。"))
                    } else {
                        ContentUnavailableView("没有匹配的收藏", systemImage: "magnifyingglass", description: Text("换个关键词或类型试试。"))
                    }
                }.frame(maxWidth: .infinity, maxHeight: .infinity)
            } else {
                ScrollView {
                    LazyVStack(spacing: 0) {
                        ForEach(results) { item in
                            row(item)
                            Divider()
                        }
                    }
                }
            }
            if !feedback.isEmpty { Text(feedback).font(.callout).foregroundStyle(.secondary) }
            HStack {
                if selecting {
                    Button("全选") { selection = Set(results.map(\.id)) }
                    Button("删除 \(scope.count)", role: .destructive) { deleting = true }.disabled(scope.isEmpty)
                } else if !sync.connected && !sync.verifying && sync.message.isEmpty && !book.entries.isEmpty {
                    Text("连接墨墨，将收藏的生词加入学习计划。")
                        .font(.callout).foregroundStyle(.secondary).lineLimit(2)
                } else if sync.needsUnlock && !sync.busy {
                    Label("同步已暂停", systemImage: "lock.fill").font(.callout).foregroundStyle(.orange)
                    Button("授权钥匙串") { sync.authorizeKeychain() }
                        .buttonStyle(.link).fixedSize()
                        .help("允许 LineLens 读取墨墨令牌")
                } else {
                    Text(sync.verifying ? "正在验证令牌…" : sync.busy ? "正在同步墨墨…" : sync.message.isEmpty ? "已收藏 \(book.entries.count) 项" : sync.message)
                        .font(.callout).foregroundStyle(.secondary).lineLimit(2).help(sync.message)
                }
                Spacer()
                Button { showConnection = true } label: {
                    Label(sync.needsRenewal ? "更新墨墨令牌" : sync.connected ? "墨墨背单词" : "连接墨墨", systemImage: sync.connected ? "arrow.triangle.2.circlepath" : "link")
                }.buttonStyle(.borderedProminent)
            }
        }.padding(18)
            .onChange(of: query) { selection.removeAll() }
            .onChange(of: kind) { selection.removeAll() }
            .sheet(item: $detail) { item in EntryDetail(book: book, item: item) }
            .sheet(isPresented: $showConnection) {
                MaiMemoSettings(sync: sync, book: book, close: { showConnection = false })
                    .padding(22).frame(width: 424)
            }
            .alert("删除所选的 \(scope.count) 条收藏？", isPresented: $deleting) {
                Button("取消", role: .cancel) {}
                Button("删除", role: .destructive) {
                    if book.perform({ try book.remove(Set(scope.map(\.id))) }) {
                        selection.removeAll()
                        selecting = false
                    }
                }
            }
            .notebookError(book)
    }

    private func row(_ item: NotebookEntry) -> some View {
        Button {
            if selecting {
                if !selection.insert(item.id).inserted { selection.remove(item.id) }
            } else { detail = item }
        } label: {
            HStack(spacing: 14) {
                if selecting {
                    Image(systemName: selection.contains(item.id) ? "checkmark.circle.fill" : "circle").foregroundStyle(.tint)
                }
                VStack(alignment: .leading, spacing: 6) {
                    Text(item.expression)
                        .font(.system(size: 18, weight: .semibold, design: .serif))
                        .fixedSize(horizontal: false, vertical: true)
                    HStack(alignment: .firstTextBaseline, spacing: 8) {
                        Text(item.kind).font(.caption.weight(.medium)).foregroundStyle(.tint).fixedSize()
                        Text(LearningCard.formatted(item.meaning)).lineLimit(2)
                        if item.eligible && sync.connected && book.data.imported.contains(item.term) && book.data.matchedSpellings[item.term] == nil {
                            Image(systemName: "checkmark.circle").font(.caption).foregroundStyle(.secondary)
                                .help("已在墨墨学习计划").accessibilityLabel("已在墨墨学习计划")
                        }
                    }
                    Text(item.sentence).font(.callout).foregroundStyle(.secondary).lineSpacing(2).lineLimit(2)
                    if item.eligible && sync.connected {
                        Group {
                            if let spelling = book.data.matchedSpellings[item.term] {
                                Label("墨墨已收录 · " + spelling, systemImage: "checkmark.circle").foregroundStyle(.secondary)
                            } else if sync.unmatched.contains(item.term) {
                                Label("仅本地 · 墨墨词库未匹配", systemImage: "internaldrive").foregroundStyle(.secondary)
                            } else if !book.data.imported.contains(item.term) {
                                Label("已收藏 · 墨墨待确认", systemImage: "clock").foregroundStyle(.secondary)
                            }
                        }.font(.caption)
                    }
                }.frame(maxWidth: .infinity, alignment: .leading)
                if let id = book.data.stills[item.id] {
                    StillView(book: book, id: id, compact: true)
                }
            }.padding(.vertical, 14).contentShape(Rectangle())
        }.buttonStyle(.plain)
    }
    private func export(_ name: String, _ text: String) {
        book.perform { _ = try saveFile("LineLens-" + name, content: Data(text.utf8)) }
    }
    private func restore() {
        let panel = NSOpenPanel()
        panel.allowedContentTypes = [.json]
        guard panel.runModal() == .OK, let url = panel.url else { return }
        book.perform {
            let count = try book.restore(Data(contentsOf: url))
            feedback = "已合并 \(count) 条新收藏，保留已有内容。"
        }
    }
}

private struct StillView: View {
    let book: Notebook
    let id: UUID
    let compact: Bool
    @State private var image: NSImage?
    @State private var title = ""

    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            if let image {
                if compact {
                    Image(nsImage: image).resizable().scaledToFill().frame(width: 112, height: 63)
                        .clipShape(RoundedRectangle(cornerRadius: 7)).help(title)
                } else {
                    Image(nsImage: image).resizable().scaledToFit().frame(maxHeight: 196)
                        .clipShape(RoundedRectangle(cornerRadius: 9))
                    Text(title).font(.caption).foregroundStyle(.secondary).lineLimit(1).help(title)
                }
            }
        }
        .frame(width: compact ? 112 : nil, height: compact ? 63 : nil)
        .onAppear { load() }
        .onChange(of: id) { _, _ in load() }
    }

    private func load() {
        image = nil
        guard let saved = book.still(id) else { return }
        title = saved.source
        if compact, let source = CGImageSourceCreateWithData(saved.jpeg as CFData, nil),
           let thumbnail = CGImageSourceCreateThumbnailAtIndex(source, 0, [
               kCGImageSourceCreateThumbnailFromImageAlways: true,
               kCGImageSourceThumbnailMaxPixelSize: 224
           ] as CFDictionary) {
            image = NSImage(cgImage: thumbnail, size: .zero)
        } else { image = NSImage(data: saved.jpeg) }
    }
}

struct EntryDetail: View {
    @ObservedObject var book: Notebook
    @State var item: NotebookEntry
    @Environment(\.dismiss) private var dismiss
    @State private var editing = false
    @State private var deleting = false
    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            HStack {
                Text(item.kind).foregroundStyle(.tint).bold()
                Text(item.created, style: .date).foregroundStyle(.secondary)
                Spacer()
                Button(editing ? "保存" : "编辑") {
                    if editing {
                        item.expression = item.expression.trimmingCharacters(in: .whitespacesAndNewlines)
                        if let original = book.entries.first(where: { $0.id == item.id }),
                           original.key != item.key || original.meaning != item.meaning || original.translation != item.translation {
                            item.pending = false
                        }
                        if book.perform({ try book.save(item) }) { dismiss() }
                    } else { editing = true }
                }
                Button(editing ? "取消" : "完成") { dismiss() }.keyboardShortcut(.cancelAction)
            }
            ScrollView {
                VStack(alignment: .leading, spacing: 12) {
                    if editing {
                        field("表达", $item.expression)
                        field("直接释义", $item.meaning)
                        field("英文台词", $item.sentence)
                        field("整句译文", $item.translation)
                        field("我的笔记", $item.note)
                    } else {
                        HStack {
                            Text(item.expression).font(.system(size: 25, weight: .semibold, design: .serif))
                            if item.kind == "短语" || item.kind == "搭配" {
                                PronunciationButton(text: item.expression)
                            }
                        }
                        if item.kind == "词汇" {
                            let form = item.sections.first { $0.title == "音标与词性" }
                            PronunciationRow(text: item.expression, form: form?.rows.joined(separator: "  ") ?? "")
                        }
                        Text(LearningCard.formatted(item.meaning)).font(.title3.bold())
                        if let id = book.data.stills[item.id] {
                            StillView(book: book, id: id, compact: false)
                        }
                        VStack(alignment: .leading, spacing: 6) {
                            Text(item.sentence).font(.body.bold())
                            if !item.translation.isEmpty { Text(LearningCard.formatted(item.translation)).foregroundStyle(.secondary) }
                        }.frame(maxWidth: .infinity, alignment: .leading).padding(12)
                            .background(.quaternary, in: RoundedRectangle(cornerRadius: 10))
                        if !item.note.isEmpty { Text(item.note) }
                        if item.pending { Text("已保存当时的内容，详解尚未完成。").foregroundStyle(.secondary) }
                        ForEach(item.sections.indices, id: \.self) { index in
                            let section = item.sections[index]
                            if item.kind != "词汇" || section.title != "音标与词性" {
                                Text(section.title).foregroundStyle(.tint).bold()
                                Text(LearningCard.formatted(section.rows.joined(separator: "\n"))).lineSpacing(4)
                            }
                        }
                    }
                }.frame(maxWidth: .infinity, alignment: .leading).textSelection(.enabled)
            }
            if !editing {
                HStack {
                    Button("删除收藏", role: .destructive) { deleting = true }
                    if book.data.stills[item.id] != nil {
                        Spacer()
                        Button("移除画面") { book.perform { try book.removeStill(for: item.id) } }
                    }
                }
            }
        }.padding(20).frame(width: 420, height: book.data.stills[item.id] == nil ? 460 : 540)
            .onReceive(book.$data) { snapshot in
                guard item.pending, let updated = snapshot.entries.first(where: { $0.id == item.id }), !updated.pending else { return }
                if editing {
                    item.sections = updated.sections
                    item.pending = false
                } else {
                    item = updated
                }
            }
            .alert("删除这条收藏？", isPresented: $deleting) {
                Button("取消", role: .cancel) {}
                Button("删除", role: .destructive) { if book.perform({ try book.remove([item.id]) }) { dismiss() } }
            }.notebookError(book)
    }
    private func field(_ label: String, _ value: Binding<String>) -> some View {
        VStack(alignment: .leading) {
            Text(label).font(.caption).foregroundStyle(.secondary)
            TextField(label, text: value, axis: .vertical).lineLimit(1...5)
        }
    }
}

struct MaiMemoSettings: View {
    static let tokenURL = URL(string: "https://open.maimemo.com/open/api/v1/tokens/openapi")!
    @ObservedObject var sync: MaiMemoSync
    @ObservedObject var book: Notebook
    var close: (() -> Void)? = nil
    @State private var token = ""
    @State private var automatic = true
    @State private var replacing = false

    private var editing: Bool { !sync.connected || sync.needsRenewal || replacing }

    @State private var confirmingDisconnect = false

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack {
                if let close {
                    Button(action: close) {
                        Image(systemName: "xmark.circle.fill").font(.title3).foregroundStyle(.secondary)
                    }.buttonStyle(.plain).keyboardShortcut(.cancelAction).accessibilityLabel("关闭墨墨设置")
                }
                Text("墨墨背单词").font(close == nil ? .headline : .title3.bold())
                Spacer()
                if editing { Link("获取个人令牌 ↗", destination: Self.tokenURL) }
                if sync.connected {
                    Menu {
                        if !editing {
                            Button("更新令牌…") { replacing = true }
                            Button("仅核对全部收藏的同步记录") { sync.syncNow(checkOnly: true) }
                                .disabled(sync.needsUnlock)
                            Divider()
                        }
                        Button("断开连接…", role: .destructive) { confirmingDisconnect = true }
                    } label: {
                        Image(systemName: "ellipsis.circle").font(.title3)
                    }.menuStyle(.borderlessButton).menuIndicator(.hidden).fixedSize()
                        .accessibilityLabel("管理墨墨连接").help("管理墨墨连接").disabled(sync.busy)
                }
            }
            if close != nil { Divider() }
            if editing {
                SecureField("粘贴墨墨开放 API 令牌", text: $token).disabled(sync.verifying)
                Text(sync.connected ? "请使用同一账号的新令牌。切换账号请先断开连接。" : "请在墨墨 App 开启自动同步。令牌保存在这台 Mac 的钥匙串。")
                    .font(.callout).foregroundStyle(.secondary)
            }
            Toggle("自动同步收藏到墨墨", isOn: sync.connected ? Binding(get: { sync.automatic }, set: sync.setAutomatic) : $automatic)
                .toggleStyle(.switch).controlSize(.small).disabled(sync.verifying)
            if editing {
                Text("同步时只发送收藏的词汇、短语及搭配。取消收藏只影响本机。")
                    .font(.callout).foregroundStyle(.secondary)
                HStack {
                    Button(sync.connected ? "验证并更新" : "验证并连接") {
                        Task {
                            if await sync.connect(token, automatically: sync.connected ? sync.automatic : automatic) {
                                token = ""
                                replacing = false
                            }
                        }
                    }.disabled(token.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty || sync.busy)
                    if replacing && !sync.needsRenewal {
                        Button("取消") { replacing = false; token = "" }.disabled(sync.verifying)
                    }
                    if sync.busy { ProgressView().controlSize(.small) }
                }
            } else if sync.needsUnlock {
                HStack {
                    Label("同步已暂停", systemImage: "lock.fill").foregroundStyle(.orange)
                    Spacer()
                    Button("授权钥匙串") { sync.authorizeKeychain() }
                        .buttonStyle(.borderedProminent).disabled(sync.busy)
                }
                Text(sync.automatic ? "授权后将恢复自动同步。" : "授权后可手动同步收藏。")
                    .font(.callout).foregroundStyle(.secondary)
                Text("如系统提示输入密码，请在弹窗中输入登录钥匙串密码。")
                    .font(.callout).foregroundStyle(.secondary)
            } else {
                let count = sync.pendingTerms(in: book.data).count
                HStack {
                    if sync.busy {
                        ProgressView().controlSize(.small)
                        Text("正在同步…")
                    } else {
                        Text(count > 0 ? "\(count) 个词条待同步" : "暂无待同步词条")
                    }
                    Spacer()
                    Button("立即同步") { sync.syncNow() }.disabled(sync.busy)
                        .help("先查重，再将待同步的收藏加入墨墨学习计划")
                }
            }
            if !sync.settingsMessage.isEmpty && (editing || (!sync.needsUnlock && !sync.busy)) {
                Text(sync.settingsMessage).font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
            }
        }
        .onAppear { sync.checkKeychainAccess() }
        .alert("断开墨墨连接？", isPresented: $confirmingDisconnect) {
            Button("取消", role: .cancel) {}
            Button("断开连接", role: .destructive) {
                sync.disconnect()
                replacing = false
                token = ""
            }
        } message: {
            Text("将移除本机令牌和同步记录。单词本中的收藏和墨墨学习计划都会保留。")
        }
    }
}
