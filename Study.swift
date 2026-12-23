import SwiftUI

struct StudyView: View {
    @ObservedObject var state: Controller
    @State private var expanded = false
    let headings = ["语境与译意", "词形与用法", "构词与词源", "近义与反义", "同根词", "其他难词", "搭配与用法", "关键结构"]
    let accent = Color(red: 0.04, green: 0.53, blue: 0.49)
    var body: some View {
        VStack(spacing: 0) {
            HStack(spacing: 8) {
                Image(nsImage: NSApplication.shared.applicationIconImage).resizable().frame(width: 40, height: 40)
                Text("LineLens").font(.system(size: 21, weight: .bold, design: .rounded))
                Spacer()
                Button { state.settings.toggle() } label: {
                    Label(state.settings ? "返回精读" : "设置", systemImage: state.settings ? "chevron.left" : "gearshape")
                }.disabled(state.busy)
            }.padding(.horizontal, 20).padding(.vertical, 10)
            Divider()
            ScrollView {
                if state.settings {
                    SettingsView(state: state).padding(24)
                } else {
                VStack(alignment: .leading, spacing: 16) {
                    HStack {
                        Text("英文台词").font(.headline)
                        Spacer()
                        Button { state.settings = true } label: {
                            HStack {
                                Text(state.onboarding ? "连接模型" : state.service.model).lineLimit(1)
                                Image(systemName: "chevron.down")
                            }
                        }.buttonStyle(.plain).foregroundStyle(accent).disabled(state.busy)
                    }
                    TextField("粘贴英文台词，或在视频窗口按 ⌥⌘L", text: $state.line, axis: .vertical)
                        .font(.system(size: 18, weight: .medium, design: .serif)).lineLimit(2...6)
                        .textFieldStyle(.plain).padding(14).background(accent.opacity(0.09), in: RoundedRectangle(cornerRadius: 12))
                        .disabled(state.busy)
                    DisclosureGroup(state.context.isEmpty ? "补充前文" : "查看前文", isExpanded: $expanded) {
                        TextField("可选，填入前几句对白", text: $state.context, axis: .vertical).lineLimit(2...6).disabled(state.busy)
                    }
                    HStack {
                        if state.busy {
                            ProgressView().controlSize(.small)
                            Text("正在精读…")
                            Button("停止") { state.cancel() }
                        } else {
                            Button("自动精读") { state.submit() }.buttonStyle(.borderedProminent).tint(accent).keyboardShortcut(.return, modifiers: .command).disabled(state.line.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
                        }
                        let words = LookupWords.candidates(in: state.line)
                        if !words.isEmpty {
                            Menu("指定查词") {
                                ForEach(words, id: \.self) { word in
                                    Button(word) { state.submit(focus: word) }
                                }
                            }.fixedSize().disabled(state.busy)
                        }
                        Spacer()
                        if state.line.isEmpty && !state.busy {
                            Button("试一句") { state.line = "His reluctance was palpable."; state.context = "" }
                                .buttonStyle(.plain).foregroundStyle(accent)
                        }
                    }
                    if !state.shortcutError.isEmpty { Text(state.shortcutError).foregroundStyle(.orange) }
                    if !state.notice.isEmpty { Text(state.notice).foregroundStyle(.orange).textSelection(.enabled) }
                    if state.accessDenied { Button("管理屏幕权限") { state.settings = true } }
                    Divider()
                    if state.answer.isEmpty && !state.busy {
                        Text("看视频时").font(.headline)
                        shortcut("暂停后精读英文字幕", "⌥⌘L")
                        shortcut("指向字幕识别", "⇧⌥⌘L")
                        shortcut("开始或停止采集前文", "⌥⌘K")
                        Text("前文采集仅保留最近 18 秒，取句时附带最多四句。切换应用或取句后自动停止。")
                            .font(.callout).foregroundStyle(.secondary).lineSpacing(3)
                    } else {
                        explanation
                    }
                }.frame(maxWidth: .infinity, alignment: .leading).padding(20)
                }
            }.id(state.settings || state.busy)
            Divider()
            HStack {
                Button(state.settings ? "取消   Esc" : "返回视频   Esc") {
                    if state.settings { state.settings = false } else { state.dismiss() }
                }.keyboardShortcut(.cancelAction)
                Spacer()
                if !state.answer.isEmpty && !state.settings {
                    Button("复制笔记") {
                        NSPasteboard.general.clearContents()
                        NSPasteboard.general.setString(state.line + "\n\n" + state.answer, forType: .string)
                    }
                }
                Button("退出") { NSApp.terminate(nil) }
            }.padding(14)
        }.onChange(of: state.line) { _, _ in state.answer = "" }
        .onChange(of: state.context) { _, _ in state.answer = "" }
        .frame(minWidth: 465, idealWidth: 520, minHeight: 540, idealHeight: 680).tint(accent)
    }
    func shortcut(_ label: String, _ keys: String) -> some View {
        HStack {
            Text(label)
            Spacer()
            Text(keys).font(.system(size: 14, weight: .medium, design: .monospaced))
                .padding(.horizontal, 9).padding(.vertical, 5).background(.quaternary, in: RoundedRectangle(cornerRadius: 6))
        }
    }
    var explanation: some View {
        let lines = state.answer.components(separatedBy: "\n").map {
            $0.trimmingCharacters(in: .whitespaces).trimmingCharacters(in: CharacterSet(charactersIn: "*# "))
        }.filter { !$0.isEmpty }
        let end = lines.firstIndex { $0.hasPrefix("延伸学习") } ?? lines.count
        return VStack(alignment: .leading, spacing: 9) {
            ForEach(0..<end, id: \.self) { index in
                let line = lines[index]
                let title = line.trimmingCharacters(in: CharacterSet(charactersIn: "：:"))
                let parts = line.components(separatedBy: CharacterSet(charactersIn: "｜|"))
                if index == 0 && parts.count == 2 {
                    Text(parts[0]).font(.headline).foregroundStyle(accent)
                    Text(parts[1]).font(.system(size: 25, weight: .semibold, design: .serif))
                } else if headings.contains(title) {
                    Text(title).font(.headline).foregroundStyle(accent).padding(.top, 8)
                } else { Text(line).lineSpacing(4) }
            }
            if end < lines.count {
                DisclosureGroup("延伸学习") {
                    Text(lines[end...].joined(separator: "\n").dropFirst(4)).lineSpacing(4)
                }.padding(.top, 10)
            }
        }.textSelection(.enabled)
    }
}

