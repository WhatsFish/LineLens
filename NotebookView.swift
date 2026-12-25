import SwiftUI
import UniformTypeIdentifiers

struct BookmarkButton: View {
    @ObservedObject var book: Notebook
    let entry: NotebookEntry
    @State private var removing: NotebookEntry?
    var body: some View {
        let saved = book.entries.first { $0.key == entry.key }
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
            .help(saved == nil ? "加入单词本" : "取消收藏")
            .accessibilityLabel(saved == nil ? "加入单词本" : "取消收藏")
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
    @State private var query = ""
    @State private var kind = "全部"
    @State private var detail: NotebookEntry?
    @State private var selecting = false
    @State private var selection = Set<UUID>()
    @State private var deleting = false
    @State private var exporting = false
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
                if book.entries.isEmpty {
                    ContentUnavailableView("还没有收藏", systemImage: "star", description: Text("精读或查词时，点释义旁的 ☆ 保存当前知识点和原句。"))
                } else {
                    ContentUnavailableView("没有匹配的收藏", systemImage: "magnifyingglass", description: Text("换个关键词或类型试试。"))
                }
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
                } else {
                    let count = book.data.terms(scope, newOnly: true).count
                    Text("\(count) 个待导入词条").foregroundStyle(.secondary)
                }
                Spacer()
                Button { exporting = true } label: {
                    Label("导入墨墨…", systemImage: "square.and.arrow.up")
                }.buttonStyle(.borderedProminent).disabled(!scope.contains(where: \.eligible))
            }
        }.padding(18)
            .onChange(of: query) { selection.removeAll() }
            .onChange(of: kind) { selection.removeAll() }
            .sheet(item: $detail) { item in EntryDetail(book: book, item: item) }
            .sheet(isPresented: $exporting) { MaiMemoSheet(book: book, items: scope) }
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
                        Text(item.meaning).foregroundStyle(.secondary).lineLimit(1)
                        Spacer()
                        if item.eligible && book.data.imported.contains(item.term) {
                            Image(systemName: "checkmark.circle").help("已标记导入墨墨").foregroundStyle(.secondary)
                        }
                        Text(item.kind).font(.caption.bold()).foregroundStyle(.tint)
                    }
                    Text(item.sentence).foregroundStyle(.secondary).lineLimit(2)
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
                        Text(item.expression).font(.system(size: 25, weight: .semibold, design: .serif))
                        Text(item.meaning).font(.title3.bold())
                        VStack(alignment: .leading, spacing: 6) {
                            Text(item.sentence).font(.body.bold())
                            if !item.translation.isEmpty { Text(item.translation).foregroundStyle(.secondary) }
                        }.frame(maxWidth: .infinity, alignment: .leading).padding(12)
                            .background(.quaternary, in: RoundedRectangle(cornerRadius: 10))
                        if !item.note.isEmpty { Text(item.note) }
                        if item.pending { Text("已保存当时的内容，详解尚未完成。").foregroundStyle(.secondary) }
                        ForEach(item.sections.indices, id: \.self) { index in
                            Text(item.sections[index].title).foregroundStyle(.tint).bold()
                            Text(item.sections[index].rows.joined(separator: "\n")).lineSpacing(4)
                        }
                    }
                }.frame(maxWidth: .infinity, alignment: .leading).textSelection(.enabled)
            }
            if !editing {
                HStack {
                    Button("删除收藏", role: .destructive) { deleting = true }
                    Spacer()
                    if item.eligible && book.data.imported.contains(item.term) {
                        Button("重新列为待导入") { book.perform { try book.mark([item.term], imported: false) } }
                    }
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

private struct MaiMemoSheet: View {
    @ObservedObject var book: Notebook
    let items: [NotebookEntry]
    @Environment(\.dismiss) private var dismiss
    @State private var newOnly = true
    @State private var excluded = Set<String>()
    @State private var sent: [String] = []
    @State private var feedback = ""
    var body: some View {
        let terms = book.data.terms(items, newOnly: newOnly)
        let selected = terms.filter { !excluded.contains($0) }
        let text = selected.joined(separator: "\n")
        VStack(alignment: .leading, spacing: 13) {
            HStack {
                Text("墨墨云词本").font(.title2.bold())
                Spacer()
                Button("关闭") { dismiss() }.keyboardShortcut(.cancelAction)
            }
            Text("复制后粘贴到墨墨的云词本，核对匹配结果。取消勾选未匹配的词，再标记已导入。句式和语境保留在本机。")
                .foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
            Picker("范围", selection: $newOnly) {
                Text("待导入").tag(true)
                Text("全部词条").tag(false)
            }.pickerStyle(.segmented).labelsHidden()
            if terms.isEmpty {
                ContentUnavailableView("已全部标记导入", systemImage: "checkmark.circle")
            } else {
                List(terms, id: \.self) { word in
                    Toggle(word, isOn: Binding(get: { !excluded.contains(word) }, set: { checked in
                        if checked { excluded.remove(word) } else { excluded.insert(word) }
                    }))
                }
            }
            if !feedback.isEmpty { Text(feedback).foregroundStyle(.secondary) }
            HStack {
                Button("保存 TXT…") {
                    book.perform {
                        if try saveFile("LineLens-MaiMemo.txt", content: Data(text.utf8)) {
                            sent = selected
                            feedback = "已保存词表。导入墨墨后请确认。"
                        }
                    }
                }.disabled(selected.isEmpty)
                Button("复制 \(selected.count) 个词条") {
                    NSPasteboard.general.clearContents()
                    if NSPasteboard.general.setString(text, forType: .string) {
                        sent = selected
                        feedback = "已复制。请到墨墨云词本粘贴。"
                    } else { feedback = "复制失败，请重试。" }
                }.buttonStyle(.borderedProminent).disabled(selected.isEmpty)
                Spacer()
                Button("标记已导入") {
                    if book.perform({ try book.mark(selected, imported: true) }) { dismiss() }
                }.disabled(selected.isEmpty || !Set(selected).isSubset(of: sent))
            }
        }.padding(20).frame(width: 430, height: 460).notebookError(book)
    }
}
