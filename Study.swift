import SwiftUI

private struct PlaybackBackdrop: NSViewRepresentable {
    let radius: CGFloat

    func makeNSView(context: Context) -> NSVisualEffectView {
        let view = NSVisualEffectView()
        view.blendingMode = .behindWindow
        view.material = .hudWindow
        view.appearance = NSAppearance(named: .darkAqua)
        view.state = .active
        view.wantsLayer = true
        view.layer?.cornerRadius = radius
        view.layer?.cornerCurve = .continuous
        view.layer?.masksToBounds = true
        return view
    }

    func updateNSView(_ view: NSVisualEffectView, context: Context) {}
}

extension View {
    func playbackPanelStyle() -> some View {
        let radius: CGFloat = 18
        return self
            .tint(.mint)
            .background(PlaybackBackdrop(radius: radius).allowsHitTesting(false))
            .overlay(RoundedRectangle(cornerRadius: radius).stroke(.white.opacity(0.15)))
            .environment(\.colorScheme, .dark)
    }
}

// Measure intrinsic heights at the panel width. A window resize must never
// feed the previous scroll viewport back into the next height calculation.
struct ReadingSize: PreferenceKey {
    static let defaultValue: CGFloat = 0
    static func reduce(value: inout CGFloat, nextValue: () -> CGFloat) {
        value += nextValue()
    }
}

private extension View {
    func readingBlock() -> some View {
        fixedSize(horizontal: false, vertical: true)
            .background(GeometryReader { proxy in
                Color.clear.preference(key: ReadingSize.self, value: proxy.size.height)
            })
    }
}

private struct DragHandle: NSViewRepresentable {
    final class Grip: NSView {
        override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
        override func mouseDown(with event: NSEvent) { window?.performDrag(with: event) }
    }
    func makeNSView(context: Context) -> Grip { Grip() }
    func updateNSView(_ nsView: Grip, context: Context) {}
}

struct StandbyView: View {
    @ObservedObject var state: Controller

    var body: some View {
        HStack(spacing: 9) {
            Image(systemName: "circle.grid.2x2.fill").foregroundStyle(.secondary)
                .frame(width: 16, height: 32).overlay(DragHandle()).help("拖动浮窗")
            Button { state.show() } label: {
                HStack(spacing: 5) {
                    Circle().fill(state.shortcutError.isEmpty ? Color.mint : .orange).frame(width: 7, height: 7)
                    Text(state.shortcutError.isEmpty ? "就绪" : "冲突")
                }
            }.help(state.shortcutError.isEmpty ? "打开 LineLens" : state.shortcutError)
            Divider().frame(height: 16)
            Button(action: state.readLine) { Text("\(state.localMode ? "查词" : "精读") \(state.shortcut(.read).label)") }
            Button(action: state.toggleTracking) {
                Text("跟看 \(state.shortcut(.follow).label)")
            }.disabled(state.finding)
            HStack(spacing: 2) {
                Button(action: state.toggleSubtitleMask) {
                    Text("遮中文 \(state.shortcut(.mask).label)")
                        .foregroundStyle(state.masking ? Color.mint : .primary)
                }.help(state.masking ? "关闭中文字幕遮挡" : "开启中文字幕遮挡")
                Menu {
                    Button(action: state.useAutomaticMask) {
                        Label("自动识别中文行", systemImage: state.follow.mask == .automatic ? "checkmark" : "text.viewfinder")
                    }
                    Button(action: state.selectMaskRegion) {
                        Label(state.follow.mask.isFixed ? "重新框选固定区域…" : "框选固定区域…", systemImage: "viewfinder")
                    }
                } label: { Image(systemName: "chevron.down").frame(width: 16, height: 24) }
                .menuStyle(.borderlessButton).menuIndicator(.hidden).fixedSize()
                .accessibilityLabel("字幕遮挡方式").help("自动识别或框选固定区域")
            }
            Button(action: state.openStudy) {
                Image(systemName: "arrow.up.left.and.arrow.down.right")
                    .frame(width: 20, height: 26).contentShape(Rectangle())
            }.help("展开到主页").accessibilityLabel("展开到主页")
            Button(action: state.hideStandby) {
                Image(systemName: "xmark").frame(width: 20, height: 26)
            }.help("隐藏浮窗，快捷键继续生效").accessibilityLabel("隐藏浮窗")
        }
        .buttonStyle(.plain).font(.system(size: 12, weight: .medium)).lineLimit(1)
        .padding(.horizontal, 12)
        .frame(minWidth: 266, minHeight: 44)
        .fixedSize()
        .background(.thickMaterial, in: Capsule())
        .overlay(Capsule().stroke(.primary.opacity(0.12)).allowsHitTesting(false))
    }
}

// TextKit keeps selection, copying and line wrapping native. Only the actual
// glyphs of a single click should trigger a lookup, never trailing whitespace.
private final class LookupTextView: NSTextView {
    var hits: [LookupWords.Hit] = []
    var lookup: ((LookupWords.Target) -> Void)?
    private var tracking: NSTrackingArea?
    private var hovered: NSRange?

    override func updateTrackingAreas() {
        super.updateTrackingAreas()
        if let tracking { removeTrackingArea(tracking) }
        let area = NSTrackingArea(rect: .zero, options: [.activeInActiveApp, .inVisibleRect, .mouseMoved, .mouseEnteredAndExited, .cursorUpdate], owner: self)
        addTrackingArea(area)
        tracking = area
    }

    private func hit(_ event: NSEvent) -> LookupWords.Hit? {
        guard let manager = layoutManager, let container = textContainer else { return nil }
        var point = convert(event.locationInWindow, from: nil)
        point.x -= textContainerOrigin.x
        point.y -= textContainerOrigin.y
        let glyph = manager.glyphIndex(for: point, in: container)
        guard glyph < manager.numberOfGlyphs,
              manager.boundingRect(forGlyphRange: NSRange(location: glyph, length: 1), in: container).contains(point) else { return nil }
        let index = manager.characterIndexForGlyph(at: glyph)
        return hits.first { NSLocationInRange(index, $0.range) }
    }

    func highlight(_ range: NSRange?) {
        guard hovered != range else { return }
        if let hovered {
            layoutManager?.removeTemporaryAttribute(.underlineStyle, forCharacterRange: hovered)
            layoutManager?.removeTemporaryAttribute(.backgroundColor, forCharacterRange: hovered)
        }
        hovered = range
        if let range {
            layoutManager?.addTemporaryAttributes([.underlineStyle: NSUnderlineStyle.single.rawValue,
                                                    .backgroundColor: NSColor.systemMint.withAlphaComponent(0.2)], forCharacterRange: range)
        }
    }

    override func mouseMoved(with event: NSEvent) {
        let range = hit(event)?.range
        highlight(range)
        (range == nil ? NSCursor.iBeam : NSCursor.pointingHand).set()
    }
    override func cursorUpdate(with event: NSEvent) { mouseMoved(with: event) }
    override func mouseExited(with event: NSEvent) { highlight(nil) }
    override func cancelOperation(_ sender: Any?) {
        (NSApp.delegate as? Controller)?.dismiss()
    }
    override func mouseDown(with event: NSEvent) {
        let target = hit(event)?.target
        super.mouseDown(with: event)
        guard let target, event.clickCount == 1, selectedRange().length == 0,
              event.modifierFlags.intersection([.shift, .command, .option, .control]).isEmpty else { return }
        lookup?(target)
    }
}

private struct LookupText: NSViewRepresentable {
    let text: String
    var meaning = ""
    let hits: [LookupWords.Hit]
    let selection: LookupWords.Target?
    let lookup: (LookupWords.Target) -> Void
    @Environment(\.colorScheme) private var scheme

    func makeNSView(context: Context) -> LookupTextView {
        let view = LookupTextView()
        view.isEditable = false
        view.isSelectable = true
        view.drawsBackground = false
        view.textContainerInset = .zero
        view.textContainer?.lineFragmentPadding = 0
        view.isHorizontallyResizable = false
        view.isVerticallyResizable = false
        view.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)
        return view
    }

    func updateNSView(_ view: LookupTextView, context: Context) {
        view.lookup = lookup
        view.hits = hits
        let title = !meaning.isEmpty
        let font = NSFont.systemFont(ofSize: title ? 20 : 17, weight: title ? .semibold : .medium)
        let serif = font.fontDescriptor.withDesign(.serif).flatMap { NSFont(descriptor: $0, size: font.pointSize) }
        let value = NSMutableAttributedString(string: text, attributes: [.font: serif ?? font, .foregroundColor: NSColor.labelColor])
        if title {
            let gloss = String(LearningCard.formatted(meaning).characters)
            value.append(NSAttributedString(string: "  " + gloss, attributes: [.font: NSFont.systemFont(ofSize: 16, weight: .semibold), .foregroundColor: NSColor.labelColor]))
        }
        if let range = hits.first(where: { $0.target == selection })?.range {
            value.addAttributes([.backgroundColor: NSColor.systemMint.withAlphaComponent(0.25),
                                 .underlineStyle: NSUnderlineStyle.single.rawValue], range: range)
        }
        view.appearance = NSAppearance(named: scheme == .dark ? .darkAqua : .aqua)
        guard view.attributedString() != value else { return }
        view.highlight(nil)
        view.textStorage?.setAttributedString(value)
    }

    func sizeThatFits(_ proposal: ProposedViewSize, nsView: LookupTextView, context: Context) -> CGSize? {
        guard let width = proposal.width, width > 0, width.isFinite,
              let container = nsView.textContainer, let layout = nsView.layoutManager else { return nil }
        container.size = CGSize(width: width, height: .greatestFiniteMagnitude)
        layout.ensureLayout(for: container)
        return CGSize(width: width, height: ceil(layout.usedRect(for: container).height))
    }
}

struct StudyView: View {
    @ObservedObject var state: Controller
    @ObservedObject private var follow: FollowSession
    @ObservedObject private var book: Notebook
    @State private var reviewing = false
    @FocusState private var editingLine: Bool
    @State private var showEditor = false
    @State private var sourceHeight: CGFloat = 24
    @State private var section: String?
    @State private var previousSection: String?
    @State private var wordPage = "释义与用法"
    let compact: Bool
    private let sampleOwner: Controller?
    init(state: Controller, compact: Bool = false, sampleOwner: Controller? = nil) {
        self.sampleOwner = sampleOwner
        self.compact = compact
        self.state = state
        self.follow = state.follow
        self.book = state.notebook
    }
    let headings = ["本句用法", "搭配与例句", "语境与译意", "词形与用法", "构词与词源", "近义与反义", "同根词", "其他难词", "搭配与用法", "关键结构"]
    @Environment(\.colorScheme) private var scheme
    private var accent: Color {
        scheme == .dark ? Color(red: 0.37, green: 0.87, blue: 0.78) : Color(red: 0.02, green: 0.43, blue: 0.41)
    }
    var body: some View {
        Group {
            if compact { readingCard }
            else if let sampleOwner { sampleLesson(owner: sampleOwner) }
            else { home }
        }
        .onChange(of: state.lookupParent?.topic?.id ?? state.displayedTopic?.id) { _, _ in
            page = "释义与用法"
        }
        .onChange(of: state.selectedWord) { _, _ in wordPage = "释义与用法" }
        .onChange(of: state.busy) { _, busy in if busy { showEditor = false } }
    }

    private func lookUp(_ target: LookupWords.Target) {
        if !state.wordMode { previousSection = section }
        state.lookup(target)
    }

    private func restore() {
        state.restoreSentence()
        section = previousSection
    }

    private var backButton: some View {
        Button("返回" + (state.expressionTopic?.kind ?? "整句"), action: restore)
    }

    private var sourceText: some View {
        let hits = LookupWords.tokens(in: state.line).map { LookupWords.Hit(range: $0.range, target: $0) }
        // A space and a newline occupy the same UTF-16 offset, so word hits stay aligned.
        let text = sampleOwner == nil && state.localExample == nil ? state.line
            : state.line.replacingOccurrences(of: ", but ", with: ",\nbut ")
        return LookupText(text: text, hits: hits, selection: state.selectedWord, lookup: lookUp)
            .fixedSize(horizontal: false, vertical: true)
    }

    private var original: some View {
        ScrollView {
            sourceText
                .onGeometryChange(for: CGFloat.self) { $0.size.height } action: { sourceHeight = $0 }
        }
        .frame(height: min(sourceHeight, compact ? 66 : 132))
        .scrollBounceBehavior(.basedOnSize)
        .id(state.line)
    }

    @ViewBuilder private var lookup: some View {
        let words = LookupWords.menuTargets(in: state.line)
        if !words.isEmpty {
            Menu("指定查词") {
                ForEach(words, id: \.self) { target in
                    Button(target.word) { lookUp(target) }
                }
            }.fixedSize()
        }
    }
    private func translation(_ text: String) -> some View {
        Text(LearningCard.formatted(text)).font(.system(size: 17, weight: .semibold))
            .lineSpacing(3).lineLimit(compact ? 3 : nil).help(text).textSelection(.enabled)
    }

    @ViewBuilder private func overview(_ card: LearningCard) -> some View {
        if !card.translation.isEmpty { translation(card.translation) }
        if card.topics.count > 1 {
            let columns = Array(repeating: GridItem(.flexible(), spacing: 6), count: 2)
            LazyVGrid(columns: columns, spacing: 5) {
                ForEach(card.topics) { topic in
                    let selected = (state.lookupParent?.topic ?? state.displayedTopic)?.id == topic.id
                    Button {
                        if selected && state.wordMode { restore() }
                        else if !selected || state.needsRetry { state.choose(topic) }
                    } label: {
                        HStack(spacing: 5) {
                            Text(topic.kind).font(.system(size: 10, weight: .medium))
                                .padding(.horizontal, 4).padding(.vertical, 2).fixedSize()
                                .background(topicColor(topic.kind).opacity(0.2), in: RoundedRectangle(cornerRadius: 4))
                            Text(topic.label).font(.system(size: 13, weight: selected ? .semibold : .regular))
                                .lineLimit(2).minimumScaleFactor(0.88).multilineTextAlignment(.leading)
                        }.padding(.horizontal, 8).padding(.vertical, 3).frame(maxWidth: .infinity, minHeight: 26, alignment: .leading)
                        .background(selected ? accent.opacity(0.18) : Color.primary.opacity(0.05), in: RoundedRectangle(cornerRadius: 7))
                    }.buttonStyle(.plain).help("\(topic.kind) · \(topic.expression) · \(topic.meaning)")
                    .foregroundStyle(selected ? accent : .primary)
                    .accessibilityAddTraits(selected ? .isSelected : [])
                }
            }
        }
    }

    private func topicColor(_ kind: String) -> Color {
        switch kind {
        case "词汇": return .mint
        case "搭配": return .purple
        case "句式": return .orange
        default: return .cyan
        }
    }

    @State private var page = "释义与用法"

    private func pageTitle(_ section: LearningCard.Section) -> String {
        switch section.title {
        case "词形变化", "派生词", "词源": return "词形与词源"
        case "近义词辨析", "例句", "搭配与例句": return "辨析与例句"
        default: return "释义与用法"
        }
    }

    @ViewBuilder private var studyHeader: some View {
        if state.localSentence {
            if !state.localTranslation.isEmpty {
                translation(state.localTranslation)
            } else if #available(macOS 15, *), let request = state.translationRequest {
                if compact == state.inReadingPanel {
                    LocalTranslation(state: state, request: request).id(request)
                }
            } else if !state.wordMode {
                Text("点英文单词查看离线释义").foregroundStyle(.secondary)
            }
            if let phrase = state.localPhrase {
                HStack {
                    Text(phrase.expression).bold()
                    Text(phrase.meaning)
                    Spacer()
                    BookmarkButton(book: state.notebook, entry: phrase, original: phrase.expression, still: state.readingStill)
                }
            }
        } else if let card = state.lookupParent?.card ?? state.card { overview(card) }
        if let topic = state.expressionTopic {
            HStack(alignment: .top, spacing: 6) {
                LookupText(text: topic.label, meaning: topic.meaning, hits: topic.lookupHits(in: state.line),
                           selection: state.selectedWord, lookup: lookUp)
                if topic.kind != "句式" { PronunciationButton(text: topic.label) }
                if let entry = state.wordMode ? state.lookupParent?.entry : state.currentEntry {
                    BookmarkButton(book: state.notebook, entry: entry, original: topic.expression, still: state.readingStill)
                }
            }
            if state.wordMode && state.card != nil { Divider() }
        }
    }

    @ViewBuilder private func detail(_ card: LearningCard, through index: Int? = nil, limit: Int? = nil) -> some View {
        if let topic = state.displayedTopic {
            let sections = card.sections.prefix(index.map { $0 + 1 } ?? card.sections.count).filter { $0.title != "音标与词性" && !$0.rows.isEmpty }
            let pages = ["释义与用法", "词形与词源", "辨析与例句"].filter { name in
                sections.contains { pageTitle($0) == name }
            }
            let selection = state.wordMode ? $wordPage : $page
            let selected = pages.contains(selection.wrappedValue) ? selection.wrappedValue : (pages.first ?? "释义与用法")
            let form = card.sections.first { $0.title == "音标与词性" }?.rows.joined(separator: "  ") ?? ""
            let heading = VStack(alignment: .leading, spacing: 7) {
                if state.wordMode || state.expressionTopic == nil {
                    let term = Text(topic.label).font(.system(size: 20, weight: .semibold, design: .serif))
                    HStack(alignment: .firstTextBaseline) {
                        Text("\(term)  \(LearningCard.formatted(topic.meaning))").font(.system(size: 16, weight: .semibold))
                            .lineSpacing(3).textSelection(.enabled)
                        Spacer(minLength: 2)
                        if let entry = state.currentEntry {
                            BookmarkButton(book: state.notebook, entry: entry, original: topic.expression, still: state.readingStill)
                        }
                    }
                }
                if topic.kind == "词汇" {
                    PronunciationRow(text: topic.label, form: form)
                } else if !form.isEmpty {
                    Text(LearningCard.formatted(form)).foregroundStyle(.secondary).textSelection(.enabled)
                }
                if pages.count > 1 && topic.kind == "词汇" {
                    Picker("词汇详情", selection: Binding(get: { selected }, set: { selection.wrappedValue = $0 })) {
                        ForEach(pages, id: \.self) { name in Text(name).tag(name) }
                    }.pickerStyle(.segmented).labelsHidden().controlSize(.small)
                }
            }.frame(maxWidth: .infinity, alignment: .leading)
            let visible = sections.filter { topic.kind != "词汇" || pages.count <= 1 || pageTitle($0) == selected }
            let content = VStack(alignment: .leading, spacing: 6) {
                let first = state.wordMode ? "本句用法" : "一句话记住"
                ForEach(visible.sorted { $0.title == first && $1.title != first }) { section in
                    VStack(alignment: .leading, spacing: 6) {
                        sectionTitle(section.title)
                        rows(section, limit: section.id == sections.last?.id ? limit : nil)
                    }.id(section.id)
                }
            }.scrollTargetLayout().textSelection(.enabled).frame(maxWidth: .infinity, alignment: .leading)
            if compact {
                heading.padding(.bottom, 6).readingBlock()
                ScrollView { content.readingBlock() }
                    .scrollPosition(id: $section, anchor: .top)
                    .id(topic.id + selected)
            } else {
                if state.wordMode || state.expressionTopic == nil || topic.kind == "词汇" || !form.isEmpty {
                    heading
                }
                content
            }
        }
    }

    private func sectionTitle(_ title: String) -> some View {
        Text(title).font(.headline).foregroundStyle(accent).padding(.top, 4)
    }

    private func rows(_ section: LearningCard.Section, limit: Int? = nil) -> some View {
        var remaining = limit ?? Int.max
        let visible = section.rows.map { row in
            let text = LearningCard.formatted(row)
            if limit == nil { return text }
            let end = text.characters.prefix(remaining).endIndex
            remaining = max(0, remaining - text.characters.count)
            return AttributedString(text[..<end])
        }
        return VStack(alignment: .leading, spacing: 6) {
            ForEach(visible.indices, id: \.self) { index in
                Text(visible[index]).lineSpacing(3).fixedSize(horizontal: false, vertical: true)
            }
        }.frame(maxWidth: .infinity, alignment: .leading)
    }

    private var readingCard: some View {
        VStack(alignment: .leading, spacing: 0) {
            if !state.line.isEmpty {
                original.padding(.bottom, 9).readingBlock()
            }
            if state.readingReady {
                VStack(alignment: .leading, spacing: 9) { studyHeader }
                    .padding(.bottom, 6).readingBlock()
                if let card = state.card, !card.topics.isEmpty {
                    detail(card)
                } else if state.card == nil && !state.answer.isEmpty {
                    ScrollView {
                        explanation.frame(maxWidth: .infinity, alignment: .leading).padding(.trailing, 6).readingBlock()
                    }
                } else { Spacer(minLength: 0) }
            } else if !state.line.isEmpty { Spacer(minLength: 0) }
            readingFooter.padding(.top, state.readingReady ? 10 : 0).readingBlock()
        }
        .padding(16).frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .leading)
        .onPreferenceChange(ReadingSize.self) { height in
            guard height > 0, state.readingReady || state.line.isEmpty else { return }
            state.resizeReading(required: height + 32)
        }
        .onChange(of: state.readingReady) { _, ready in
            if !ready { state.resizeReading() }
        }
        .onChange(of: state.busy && !state.line.isEmpty) { _, _ in
            if !state.readingReady && !state.line.isEmpty { state.resizeReading() }
        }
    }

    private var readingFooter: some View {
        VStack(alignment: .leading, spacing: 10) {
            if !state.notice.isEmpty {
                Text(state.notice).foregroundStyle(.orange).lineLimit(2).help(state.notice)
            }
            if let activity = state.activity, !state.readingReady {
                StudyProgress(label: activity, waiting: false, cancel: state.cancel)
            } else {
                Divider()
            }
            if !state.busy || state.readingReady {
                HStack(spacing: 8) {
                    if state.canRestoreSentence {
                        backButton
                    }
                    if !state.busy && (state.needsRetry || (!state.localSentence && state.answer.isEmpty)) && !state.line.isEmpty {
                        Button("重试") { state.retryStudy() }
                    }
                    if state.line.isEmpty {
                        Button("粘贴台词") { state.openStudy() }
                    }
                    if let activity = state.activity {
                        ProgressView().controlSize(.mini)
                        Text(activity).font(.caption).foregroundStyle(.secondary).lineLimit(1)
                        Button(action: state.cancel) {
                            Image(systemName: "stop.circle.fill").font(.body)
                        }.buttonStyle(.plain).help("停止当前任务").accessibilityLabel("停止当前任务")
                    }
                    Spacer(minLength: 0)
                    Menu {
                        lookup
                        if state.localMode {
                            Button("打开单词本") { state.openStudy(); state.showingNotebook = true }
                        }
                        Button(state.localMode ? "在主页查看" : "查看原句与完整精读") { state.openStudy() }
                        if !state.answer.isEmpty {
                            Button("复制笔记") { copyNotes() }
                        }
                        if let previous = state.preceding.last {
                            Button("上一句") { state.study(previous) }
                            Menu("回看前文") {
                                ForEach(state.preceding.reversed()) { caption in
                                    Button(caption.text) { state.study(caption) }
                                }
                            }
                        }
                    } label: { Image(systemName: "ellipsis.circle").font(.title3) }
                    .menuStyle(.borderlessButton).menuIndicator(.hidden).fixedSize().help("查词、原句、笔记与前文")
                    Button("返回视频  Esc", action: state.dismiss)
                        .keyboardShortcut(.cancelAction).buttonStyle(.plain).foregroundStyle(.secondary)
                }.controlSize(.small).frame(height: 22)
            }
        }
    }

    private func copyNotes() {
        NSPasteboard.general.clearContents()
        let notes: String
        if let card = state.card, let topic = state.displayedTopic {
            let sections = card.sections.flatMap { [$0.title] + $0.rows }
            notes = ([state.localSentence ? state.localTranslation : state.lookupParent?.card?.translation ?? card.translation, topic.label, topic.meaning] + sections)
                .filter { !$0.isEmpty }.joined(separator: "\n")
        } else { notes = state.answer }
        NSPasteboard.general.setString(state.line + "\n\n" + notes, forType: .string)
    }
    @Environment(\.accessibilityReduceMotion) private var reduceSampleMotion

    private func sampleLesson(owner: Controller) -> some View {
        VStack(spacing: 0) {
            HStack {
                Button { owner.setupPage = nil } label: {
                    Label("返回", systemImage: "chevron.left")
                }.keyboardShortcut(.cancelAction)
                Spacer()
                Text("AI 精读示例 · 离线演示").foregroundStyle(.secondary)
            }.padding(.horizontal, 20).padding(.vertical, 16)
            Divider()
            ScrollView {
                VStack(alignment: .leading, spacing: 15) {
                    sourceText.padding(14).background(accent.opacity(0.09), in: RoundedRectangle(cornerRadius: 12))
                    if state.canRestoreSentence { backButton }
                    else { Text("点英文单词，看看它在这句话里的意思。").font(.callout).foregroundStyle(.secondary) }
                    switch state.sampleStage {
                    case .loading:
                        StudyProgress(label: "正在分析台词…", waiting: true) { state.sampleStage = .complete }
                    case .translation(let text):
                        translation(text)
                    case .detail(let index, let count):
                        studyHeader
                        if let card = state.card {
                            detail(card, through: index, limit: count)
                        }
                    case .complete:
                        studyHeader
                        if let card = state.card { detail(card) }
                    }
                }.padding(20).frame(maxWidth: .infinity, alignment: .leading)
            }
            Divider()
            HStack {
                Text("示例收藏仅在本次体验中保留").font(.caption).foregroundStyle(.secondary)
                Spacer()
                if owner.localMode {
                    Button("连接 AI") { owner.connectModel() }.buttonStyle(.borderedProminent)
                } else {
                    Button("返回主页") { owner.setupPage = nil }
                }
            }.padding(16)
        }
        .task(id: state.sampleStage != .complete) {
            if reduceSampleMotion { state.sampleStage = .complete }
            else { await state.playSample() }
        }
        .onDisappear { PronunciationPlayer.shared.stop() }
    }

    private var home: some View {
        Group {
            if let page = state.setupPage {
                FirstRunView(state: state, page: page)
            } else {
                workspace
            }
        }
        .sheet(isPresented: $state.picking, onDismiss: { state.sources = [] }) {
            WindowPicker(state: state)
        }
        .sheet(isPresented: $reviewing) { previousCaptions }
        .frame(minWidth: 465, idealWidth: 520, minHeight: 540, idealHeight: 680).tint(accent)
    }

    private var workspace: some View {
        VStack(spacing: 0) {
            HStack(spacing: 8) {
                Image(nsImage: NSApplication.shared.applicationIconImage).resizable().frame(width: 40, height: 40)
                ViewThatFits(in: .horizontal) {
                    Text("LineLens").font(.system(size: 21, weight: .bold, design: .rounded)).fixedSize()
                    Color.clear.frame(width: 0, height: 0)
                }.layoutPriority(-1)
                Spacer()
                if state.showingNotebook {
                    Button { state.showingNotebook = false } label: {
                        Label(state.localMode ? "返回查词" : "返回精读", systemImage: "chevron.left")
                    }.keyboardShortcut(.cancelAction)
                } else {
                    if !state.settings {
                        Button { state.showingNotebook = true } label: {
                            Label("单词本", systemImage: "book.closed")
                        }
                    }
                    if follow.live {
                        Button("● 跟看中") { follow.present(controller: state) }.foregroundStyle(accent)
                    } else {
                        if !follow.lines.isEmpty {
                            Button(follow.usedExtraction ? "学习小结" : "历史") { follow.expanded = true; follow.showReview = follow.usedExtraction; follow.present(controller: state) }
                        }
                        Button(state.finding ? "正在查找窗口…" : "跟看视频") { Task { await state.chooseWindow() } }
                            .disabled(state.finding || state.busy)
                    }
                    Button { state.settings.toggle() } label: {
                        Label(state.settings ? (state.localMode ? "返回查词" : "返回精读") : "设置", systemImage: state.settings ? "chevron.left" : "gearshape")
                    }.disabled(state.busy)
                }
            }.padding(.horizontal, 20).padding(.vertical, 10)
            Divider()
            if state.showingNotebook {
                NotebookView(book: state.notebook, sync: state.maiMemo)
            } else {
                studyBody
            }
        }
    }

    @ViewBuilder private var studyBody: some View {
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
                                Text(state.localMode ? "本地查词" : state.service.model).lineLimit(1)
                                Image(systemName: "chevron.down")
                            }
                        }.buttonStyle(.plain).foregroundStyle(accent).disabled(state.busy)
                    }
                    Group {
                        if showEditor || (!state.busy && !state.wordMode && !state.localSentence && state.answer.isEmpty) {
                            TextField("粘贴英文台词，或在视频窗口按 \(state.shortcut(.read).label)", text: $state.line, axis: .vertical)
                                .font(.system(size: 18, weight: .medium, design: .serif)).lineLimit(2...6)
                                .textFieldStyle(.plain).disabled(state.busy).focused($editingLine)
                                .onChange(of: editingLine) { _, editing in if !editing { showEditor = false } }
                        } else {
                            HStack(alignment: .top) {
                                original
                                Button {
                                    showEditor = true
                                    DispatchQueue.main.async { editingLine = true }
                                } label: { Image(systemName: "pencil") }
                                .buttonStyle(.plain).help("编辑台词").accessibilityLabel("编辑台词").disabled(state.busy)
                            }
                        }
                    }.padding(14).background(accent.opacity(0.09), in: RoundedRectangle(cornerRadius: 12))
                    if state.localMode && (state.localExample != nil || state.line.isEmpty), #available(macOS 15, *) {
                        LocalTranslation(state: state)
                    }
                    if let example = state.localExample {
                        if book.entries.contains(where: { $0.sentence == example.line }) {
                            Button { state.showingNotebook = true } label: {
                                Label("已收藏，去单词本查看", systemImage: "star.fill")
                            }.buttonStyle(.plain).foregroundStyle(accent)
                        } else if !state.wordMode {
                            Text("点一下 \(example.word)，看看它和整段短语的意思。")
                                .font(.callout).foregroundStyle(.secondary)
                        }
                        HStack {
                            if state.canRestoreSentence { backButton }
                            Button(action: state.previewAI) {
                                Label(state.wordMode ? "看 AI 语境释义" : "看 AI 如何讲解这句", systemImage: "sparkles")
                            }.buttonStyle(.plain).foregroundStyle(accent)
                            Spacer()
                            Button("换成我的台词") { state.line = ""; editingLine = true }
                                .buttonStyle(.plain).foregroundStyle(.secondary)
                        }
                        if !state.wordMode {
                            Text("看视频时，暂停后按 \(state.shortcut(.read).label) 即可查当前台词。")
                                .font(.callout).foregroundStyle(.secondary)
                        }
                    }
                    if state.selected != nil && !state.preceding.isEmpty {
                        HStack {
                            Button { reviewing = true } label: { Label("回看前文", systemImage: "clock.arrow.circlepath") }
                            if let previous = state.preceding.last {
                                Button("上一句") { state.study(previous) }
                            }
                            Spacer()
                            if !state.localMode { Text("已结合前 \(min(8, state.preceding.count)) 句").font(.caption).foregroundStyle(.secondary) }
                        }.controlSize(.small)
                    }
                    if let activity = state.activity {
                        HStack {
                            if state.canRestoreSentence { backButton }
                            StudyProgress(label: activity, waiting: state.answer.isEmpty, cancel: state.cancel)
                        }
                    } else if state.localExample == nil {
                        HStack {
                            if state.needsRetry && !state.line.isEmpty { Button("重试") { state.retryStudy() } }
                            if state.canRestoreSentence {
                                backButton
                            } else if !state.localSentence && (state.answer.isEmpty || state.wordMode) {
                                Button(state.localMode ? "查看台词" : "精读整句") { state.submit() }
                                    .buttonStyle(.borderedProminent).tint(accent)
                                    .keyboardShortcut(.return, modifiers: .command)
                                    .disabled(state.line.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
                            }
                            lookup
                            Spacer()
                            if state.line.isEmpty {
                                Button("试一句") {
                                    if state.localMode {
                                        state.startLocalExample()
                                    } else { state.line = "I am asking you to take a few ounces of lukewarm coffee" }
                                }
                                    .buttonStyle(.plain).foregroundStyle(accent)
                            }
                        }
                    }
                    if !state.shortcutError.isEmpty { Text(state.shortcutError).foregroundStyle(.orange) }
                    if !state.notice.isEmpty { Text(state.notice).foregroundStyle(.orange).textSelection(.enabled) }
                    if state.accessDenied { ScreenPermissionControls(state: state) }
                    if !state.busy { Divider() }
                    studyHeader
                    if !state.localSentence && state.answer.isEmpty && !state.busy && !state.wordMode {
                        Text("看视频时").font(.headline)
                        ForEach(VideoAction.allCases, id: \.self) { action in
                            ShortcutRow(state: state, action: action)
                        }
                        if state.localMode {
                            Text("暂停视频后按 \(state.shortcut(.read).label)，点击英文单词听发音、查释义。点 ☆ 保存单词和原句，在单词本里连接墨墨。")
                                .font(.callout).foregroundStyle(.secondary).lineSpacing(3)
                            Button(action: state.previewAI) {
                                Label("看看 AI 如何结合前文讲解台词", systemImage: "sparkles")
                            }.buttonStyle(.plain).foregroundStyle(accent)
                        } else {
                            Text("点字幕可精读。「AI 提取」会将字幕发送给所选模型，消耗模型额度，可在跟看窗口关闭。")
                                .font(.callout).foregroundStyle(.secondary).lineSpacing(3)
                        }
                    } else if let card = state.card {
                        detail(card)
                    } else if !state.answer.isEmpty {
                        explanation
                    }
                }.frame(maxWidth: .infinity, alignment: .leading).padding(20)
                }
            }.id(state.settings)
            Divider()
            HStack {
                Button(state.settings ? "完成   Esc" : "返回视频   Esc") {
                    if state.settings { state.settings = false } else { state.dismiss() }
                }.keyboardShortcut(.cancelAction)
                Spacer()
                if !state.answer.isEmpty && !state.settings && !state.busy {
                    Button("复制笔记") { copyNotes() }
                }
                Button("退出") { NSApp.terminate(nil) }
            }.padding(14)
    }

    private var previousCaptions: some View {
            VStack(alignment: .leading) {
                Text("此前的字幕").font(.title2.bold())
                List(state.preceding.reversed()) { caption in
                    Button { reviewing = false; state.study(caption) } label: {
                        Text(caption.text).frame(maxWidth: .infinity, alignment: .leading)
                            .padding(.vertical, 6).contentShape(Rectangle())
                    }.buttonStyle(.plain)
                }
                Button("返回") { reviewing = false }.keyboardShortcut(.cancelAction)
            }.padding(18).frame(width: 450, height: 380)
    }
    var explanation: some View {
        let lines = state.answer.components(separatedBy: "\n").map(LearningCard.responseLine).filter { !$0.isEmpty }
        let end = lines.firstIndex { $0.hasPrefix("延伸学习") } ?? lines.count
        return VStack(alignment: .leading, spacing: 9) {
            ForEach(0..<end, id: \.self) { index in
                let line = lines[index]
                let title = line.trimmingCharacters(in: CharacterSet(charactersIn: "：:"))
                let parts = line.components(separatedBy: CharacterSet(charactersIn: "｜|"))
                if state.wordMode && index == 0 {
                    Text(LearningCard.formatted(line)).font(.system(size: 24, weight: .semibold, design: .serif))
                } else if state.wordMode && index == 1 {
                    Text(LearningCard.formatted(line)).font(.system(size: 19, weight: .semibold)).lineSpacing(4)
                } else if index == 0 && parts.count != 2 {
                    Text(LearningCard.formatted(line)).font(.system(size: 19, weight: .semibold)).lineSpacing(5).padding(.bottom, 6)
                } else if index == 1 && ["重点词汇", "词汇"].contains(parts[0]) {
                    Text("重点词汇").font(.headline).foregroundStyle(accent)
                    if parts.count >= 2 {
                        let word = Text(LearningCard.formatted(parts[1])).font(.system(size: 21, weight: .semibold, design: .serif))
                        let gloss = parts.dropFirst(2).joined(separator: "、")
                        Text("\(word)  \(LearningCard.formatted(gloss))").font(.system(size: 17, weight: .medium))
                            .lineSpacing(4).fixedSize(horizontal: false, vertical: true)
                    }
                } else if index <= 1 && parts.count == 2 {
                    Text(LearningCard.formatted(parts[0])).font(.headline).foregroundStyle(accent)
                    if compact || parts[1] != state.line { Text(LearningCard.formatted(parts[1])).font(.system(size: 21, weight: .semibold, design: .serif)) }
                } else if state.wordMode && index == 2 && !headings.contains(title) {
                    PronunciationRow(text: lines[0], form: line)
                } else if headings.contains(title) {
                    Text(title).font(.headline).foregroundStyle(accent).padding(.top, 8)
                } else { Text(LearningCard.formatted(line)).lineSpacing(4) }
            }
            if end < lines.count {
                DisclosureGroup("延伸学习") {
                    Text(LearningCard.formatted(String(lines[end...].joined(separator: "\n").dropFirst(4)))).lineSpacing(4)
                }.padding(.top, 10)
            }
        }.textSelection(.enabled)
    }
}


private struct StudyProgress: View {
    let label: String
    let waiting: Bool
    let cancel: () -> Void
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @Environment(\.colorScheme) private var scheme
    @State private var hovering = false
    @State private var moving = false

    private var ink: Color {
        scheme == .dark ? Color(red: 0.38, green: 0.89, blue: 0.79) : Color(red: 0.02, green: 0.43, blue: 0.41)
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack(spacing: 12) {
                HStack(spacing: 2.5) {
                    ForEach(0..<5, id: \.self) { index in
                        Capsule().fill(ink.gradient)
                            .frame(width: 3, height: [8, 15, 22, 15, 8][index])
                            .scaleEffect(x: 1, y: moving ? 0.35 : 1)
                            .animation(reduceMotion ? nil : .easeInOut(duration: 0.55)
                                .repeatForever(autoreverses: true).delay(Double(index) * 0.11), value: moving)
                    }
                }.frame(width: 30, height: 28).accessibilityHidden(true)
                Text(label).font(.system(size: 14, weight: .medium))
                    .lineLimit(2).truncationMode(.middle).contentTransition(.opacity)
                Spacer(minLength: 4)
                Button(action: cancel) {
                    Image(systemName: "stop.fill").font(.system(size: 11, weight: .medium))
                        .foregroundStyle(hovering ? Color.white : Color.primary)
                        .frame(width: 32, height: 32)
                        .background(hovering ? ink : Color.primary.opacity(0.07), in: Circle())
                        .contentShape(Circle())
                }
                .buttonStyle(.plain).accessibilityLabel("停止当前任务").help("停止当前任务")
                .onHover { hovering = $0 }
                .animation(reduceMotion ? nil : .easeOut(duration: 0.15), value: hovering)
            }
            GeometryReader { bounds in
                let width = bounds.size.width
                Capsule().fill(ink.opacity(0.13))
                    .overlay(alignment: .leading) {
                        LinearGradient(colors: [.clear, ink, .mint, .clear], startPoint: .leading, endPoint: .trailing)
                            .frame(width: width * 0.55)
                            .offset(x: reduceMotion ? width * 0.22 : width * (moving ? 1 : -0.55))
                            .animation(reduceMotion ? nil : .linear(duration: 1.9).repeatForever(autoreverses: false), value: moving)
                    }.clipShape(Capsule())
            }.frame(height: 2.5).accessibilityHidden(true)
            if waiting {
            VStack(alignment: .leading, spacing: 11) {
                Capsule().frame(width: 120, height: 16)
                Capsule().frame(height: 10).padding(.top, 6)
                Capsule().frame(height: 10).padding(.trailing, 68)
            }.foregroundStyle(Color.primary.opacity(scheme == .dark ? 0.09 : 0.055))
                .padding(.top, 12).accessibilityHidden(true)
            }
        }
        .onAppear { moving = !reduceMotion }
        .onChange(of: reduceMotion) { _, reduced in moving = !reduced }
    }
}

private struct WindowPicker: View {
    @ObservedObject var state: Controller
    @AppStorage(FollowSession.extractionKey) private var extract = true
    @State private var revision = 0

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            HStack {
                Text("选择要跟看的窗口").font(.title2.bold())
                Spacer()
                Button {
                    Task {
                        await state.chooseWindow()
                        revision += 1
                    }
                } label: {
                    Label(state.finding ? "刷新中…" : "刷新", systemImage: "arrow.clockwise")
                }.disabled(state.finding)
            }
            if state.localMode {
                Label("在本机记录字幕，点历史台词可查词", systemImage: "macwindow").foregroundStyle(.secondary)
            } else {
                HStack {
                    Toggle("AI 提取", isOn: $extract).toggleStyle(.switch).controlSize(.small)
                    Text("开启后将字幕发给所选模型，消耗模型额度。").font(.callout).foregroundStyle(.secondary)
                }
            }
            if !state.notice.isEmpty { Text(state.notice).foregroundStyle(.secondary) }
            ScrollView {
                LazyVGrid(columns: Array(repeating: GridItem(.flexible(), spacing: 12), count: 3), spacing: 12) {
                    ForEach(state.sources) { source in
                        WindowTile(source: source) { state.begin(source) }
                    }
                }.padding(3)
            }.id(revision)
            Divider()
            HStack {
                Text(state.follow.lines.isEmpty ? "点击预览开始跟看，切换应用后仍会继续。" : "开始新的跟看会替换上次的字幕历史。")
                    .font(.callout).foregroundStyle(.secondary)
                Spacer()
                Button("取消") { state.picking = false }.keyboardShortcut(.cancelAction)
            }
        }.padding(20).frame(width: 744, height: 518)
    }
}

private struct WindowTile: View {
    let source: VideoSource
    let select: () -> Void
    @State private var preview: CGImage?
    @State private var failed = false
    @State private var hovering = false

    var body: some View {
        Button(action: select) {
            VStack(alignment: .leading, spacing: 8) {
                ZStack {
                    RoundedRectangle(cornerRadius: 8).fill(Color.black.opacity(0.85))
                    if let preview {
                        Image(decorative: preview, scale: 2).resizable().scaledToFit()
                    } else if failed {
                        Label("预览不可用", systemImage: "macwindow").foregroundStyle(.white.opacity(0.8))
                    } else {
                        ProgressView().controlSize(.small).environment(\.colorScheme, .dark)
                    }
                }.frame(height: 122).clipShape(RoundedRectangle(cornerRadius: 8))
                HStack(spacing: 7) {
                    if let icon = NSRunningApplication(processIdentifier: source.pid)?.icon {
                        Image(nsImage: icon).resizable().frame(width: 26, height: 26)
                    }
                    VStack(alignment: .leading, spacing: 2) {
                        Text(source.name).font(.headline).lineLimit(1)
                        Text(source.title.isEmpty ? "未命名窗口" : source.title).font(.caption)
                            .foregroundStyle(.secondary).lineLimit(2).minimumScaleFactor(0.88).multilineTextAlignment(.leading)
                    }
                    Spacer(minLength: 0)
                }
            }.padding(7)
            .background(hovering ? Color.teal.opacity(0.12) : Color.primary.opacity(0.045), in: RoundedRectangle(cornerRadius: 13))
            .overlay(RoundedRectangle(cornerRadius: 13).stroke(hovering ? Color.teal : .clear, lineWidth: 2))
            .contentShape(Rectangle())
        }.buttonStyle(.plain).onHover { hovering = $0 }.help(source.label)
        .accessibilityLabel(source.label)
        .accessibilityValue(preview != nil ? "预览已就绪" : (failed ? "预览不可用" : "正在获取预览"))
        .task(id: source.id) {
            guard preview == nil else { return }
            do {
                let width = min(440, Int(250 * source.window.frame.width / source.window.frame.height))
                let image = try await Reader.snapshot(source.window, maxWidth: max(1, width))
                try Task.checkCancellation()
                preview = image
            } catch { if !Task.isCancelled { failed = true } }
        }
    }
}
