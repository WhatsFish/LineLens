import SwiftUI
import UniformTypeIdentifiers

struct BookmarkButton: View {
    @ObservedObject var book: Notebook
    let entry: NotebookEntry
    let original: String?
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
                    else { try book.save(entry) }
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
                    Button("备份整个单词本…") {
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
                    Text("钥匙串未授权").font(.callout).foregroundStyle(.secondary)
                    Button("立即同步") { sync.syncNow() }
                        .buttonStyle(.link).fixedSize()
                        .help("重新请求钥匙串授权并同步待确认的收藏")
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
                VStack(alignment: .leading, spacing: 16) {
                    MaiMemoSettings(sync: sync)
                    HStack {
                        Spacer()
                        Button("完成") { showConnection = false }.keyboardShortcut(.cancelAction)
                    }
                }.padding(20).frame(width: 424)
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
            HStack(spacing: 10) {
                if selecting { Image(systemName: selection.contains(item.id) ? "checkmark.circle.fill" : "circle").foregroundStyle(.tint) }
                VStack(alignment: .leading, spacing: 5) {
                    HStack {
                        Text(item.expression).font(.system(size: 17, weight: .semibold, design: .serif))
                        Text(LearningCard.formatted(item.meaning)).foregroundStyle(.secondary).lineLimit(1)
                        Spacer()
                        Text(item.kind).font(.caption.bold()).foregroundStyle(.tint)
                    }
                    Text(item.sentence).foregroundStyle(.secondary).lineLimit(2)
                    if item.eligible && sync.connected {
                        Group {
                            if book.data.imported.contains(item.term) {
                                Label("已在墨墨学习计划", systemImage: "checkmark.circle").foregroundStyle(.tint)
                            } else if sync.unmatched.contains(item.term) {
                                Label("仅本地 · 墨墨词库未匹配", systemImage: "internaldrive").foregroundStyle(.secondary)
                            } else {
                                Label("已收藏 · 墨墨待确认", systemImage: "clock").foregroundStyle(.secondary)
                            }
                        }.font(.caption)
                    }
                }
                if !selecting { Image(systemName: "chevron.right").font(.caption).foregroundStyle(.tertiary) }
            }.padding(.vertical, 12).contentShape(Rectangle())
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

private struct EntryDetail: View {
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
                }
            }
        }.padding(20).frame(width: 420, height: 460)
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
    @State private var token = ""
    @State private var automatic = true
    @State private var replacing = false

    private var editing: Bool { !sync.connected || sync.needsRenewal || replacing }

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack {
                Text("墨墨背单词").font(.headline)
                Spacer()
                if editing {
                    Link("获取个人令牌 ↗", destination: Self.tokenURL)
                } else {
                    Button("更新令牌") { replacing = true }.buttonStyle(.link)
                }
            }
            if editing {
                SecureField("粘贴墨墨开放 API 令牌", text: $token).disabled(sync.verifying)
                Text(sync.connected ? "请使用同一墨墨账号的新令牌。切换账号请先断开连接。" : "请在墨墨 App 开启自动同步。令牌保存在这台 Mac 的钥匙串。")
                    .font(.caption).foregroundStyle(.secondary)
            }
            Toggle("自动同步收藏到墨墨学习计划", isOn: sync.connected ? Binding(get: { sync.automatic }, set: sync.setAutomatic) : $automatic)
                .toggleStyle(.switch).controlSize(.small).disabled(sync.verifying)
            Text("同步会查重并添加已有和新收藏的词汇、短语及搭配，仅发送表达。取消收藏仅影响本机。墨墨学习接口处于公测期。")
                .font(.caption).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
            HStack {
                if !editing {
                    Button("核对学习计划") { sync.syncNow(checkOnly: true) }.disabled(sync.busy)
                    Button("立即同步") { sync.syncNow() }.disabled(sync.busy)
                } else {
                    Button(sync.connected ? "验证并更新" : "验证并连接") {
                        Task {
                            if await sync.connect(token, automatically: sync.connected ? sync.automatic : automatic) {
                                token = ""
                                replacing = false
                            }
                        }
                    }.disabled(token.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty || sync.busy)
                }
                if replacing && sync.connected && !sync.needsRenewal {
                    Button("取消") { replacing = false; token = "" }.disabled(sync.verifying)
                }
                if sync.connected {
                    Button("断开连接") {
                        sync.disconnect()
                        replacing = false
                        token = ""
                    }.disabled(sync.verifying)
                }
                if sync.busy { ProgressView().controlSize(.small) }
            }
            if !sync.message.isEmpty {
                Text(sync.message).font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
            }
        }
    }
}
