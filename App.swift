import SwiftUI
#if !LINELENS_TOOLS
import Sparkle
#endif
import Carbon
import ScreenCaptureKit

struct StudyTiming: Identifiable {
    let id = UUID()
    let start = ContinuousClock.now
    let date = Date()
    let label: String
    var stages: [String] = []
    var previous = 0.0

    mutating func mark(_ stage: String) {
        let elapsed = start.duration(to: .now).components
        let total = Double(elapsed.seconds) + Double(elapsed.attoseconds) / 1e18
        stages.append(String(format: "%6.3f s   +%.3f s   %@", total, total - previous, stage))
        previous = total
    }
}

private final class ReadingPanel: NSPanel {
    override var canBecomeKey: Bool { true }
    override func cancelOperation(_ sender: Any?) { (NSApp.delegate as? Controller)?.dismiss() }
}

@MainActor final class Controller: NSObject, NSApplicationDelegate, ObservableObject {
    @Published var line = "" {
        didSet {
            if line != oldValue {
                selected = nil
                resetCards()
                answer = ""
            }
        }
    }
    let follow = FollowSession()
    lazy var notebook = Notebook()
    lazy var maiMemo = MaiMemoSync(book: notebook)
    @Published var showingNotebook = false
    var currentEntry: NotebookEntry? {
        guard let card, let topic = displayedTopic, !topic.meaning.isEmpty else { return nil }
        return NotebookEntry(kind: topic.kind, expression: topic.label, meaning: topic.meaning,
                             sentence: line, translation: wordMode ? sentenceCard?.translation ?? "" : card.translation,
                             sections: card.sections, pending: busy || needsRetry)
    }
    @Published private(set) var selected: Caption?
    @Published var sources: [VideoSource] = []
    @Published var picking = false
    @Published var finding = false
    var preceding: ArraySlice<Caption> {
        guard let selected, let index = follow.lines.firstIndex(where: { $0.id == selected.id }) else { return [] }
        return follow.lines[..<index]
    }
    @Published var answer = ""
    @Published private(set) var wordMode = false
    @Published var notice = ""
    @Published private(set) var activity: String?
    var busy: Bool { activity != nil }
    var readingReady: Bool { !answer.isEmpty && (!busy || answer.contains("\n")) }
    @Published private(set) var checkingAccess = false
    var tracking: Bool { follow.live }
    @Published var accessDenied = false
    @Published var shortcutError = ""
    @Published var service = Service.active {
        didSet {
            if service != oldValue {
                cancel()
                resetCards()
                answer = ""
            }
        }
    }
    @Published var settings = false
    @Published var onboarding = false
    @Published var menuVisible = UserDefaults.standard.bool(forKey: "showMenu") {
        didSet {
            item?.isVisible = menuVisible || tracking
            UserDefaults.standard.set(menuVisible, forKey: "showMenu")
        }
    }
    private var panel: NSPanel!
    private var reading: ReadingPanel!
    @Published private(set) var card: LearningCard?
    var explain = Tutor.explain
    private var sentenceCard: LearningCard?
    private var cachedAnswers: [String: String] = [:]
    private var activeTopic: LearningCard.Topic?
    private var studyContext = ""
    private var selectedWord = ""
    private var cachedWords: [String: String] = [:]
    private var previousTopic: LearningCard.Topic?
    var displayedTopic: LearningCard.Topic? {
        if let activeTopic { return card?.topics.first { $0.id == activeTopic.id } ?? activeTopic }
        return card?.topics.first
    }

    private func resetCards() {
        card = nil
        sentenceCard = nil
        cachedAnswers = [:]
        activeTopic = nil
        sentenceAnswer = ""
        studyContext = ""
        cachedWords = [:]
        previousTopic = nil
        selectedWord = ""
        wordMode = false
        needsRetry = false
    }

    private func display(_ text: String, streaming: Bool) {
        if let activeTopic, activeTopic.meaning.isEmpty, var base = sentenceCard {
            answer = text.isEmpty ? base.translation + "\n" : text
            let word = LearningCard.parse(text, source: line, streaming: streaming, word: true)
            base.sections = word?.sections ?? []
            if let resolved = word?.topics.first, let index = base.topics.firstIndex(of: activeTopic) {
                base.topics[index] = resolved
            }
            card = base
            return
        }
        var content = text
        if let activeTopic, let base = sentenceCard {
            content = "\(base.translation)\n\(activeTopic.kind)｜\(activeTopic.expression)｜\(activeTopic.meaning)\n" + text
        }
        let parsed = LearningCard.parse(content, source: line, streaming: streaming, word: wordMode)
        answer = parsed == nil ? content.replacingOccurrences(of: "｜", with: "  ") : content
        if activeTopic != nil, var base = sentenceCard {
            base.sections = parsed?.sections ?? []
            card = base
        } else {
            card = parsed
        }
    }

    func choose(_ topic: LearningCard.Topic) {
        guard let base = sentenceCard, let topic = base.topics.first(where: { $0.id == topic.id }) else { return }
        cancel()
        activeTopic = topic
        wordMode = false
        notice = ""
        needsRetry = false
        if let saved = cachedAnswers[topic.id] {
            display(saved, streaming: false)
            return
        }
        if topic == base.topics.first && !sentenceAnswer.isEmpty {
            activeTopic = nil
            display(sentenceAnswer, streaming: false)
            return
        }
        beginTiming("切换知识点")
        display("", streaming: true)
        activity = "正在讲解「\(topic.expression)」…"
        operation = Task { await analyze(topic: topic) }
    }

    private var sentenceAnswer = ""
    var canRestoreSentence: Bool { wordMode && (sentenceCard?.topics.isEmpty == false || !sentenceAnswer.isEmpty) }
    @Published private(set) var needsRetry = false
    func retryStudy() {
        if let activeTopic { choose(activeTopic) }
        else { submit(focus: wordMode ? selectedWord : "") }
    }
    func restoreSentence() {
        cancel()
        wordMode = false
        notice = ""
        activeTopic = nil
        needsRetry = false
        if let topic = previousTopic ?? sentenceCard?.topics.first { choose(topic) }
        else { display(sentenceAnswer, streaming: false) }
    }
    private var item: NSStatusItem!
    private var registered: [EventHotKeyRef] = []
    private var previousApp: NSRunningApplication?
    private var operation: Task<Void, Never>?

    #if !LINELENS_TOOLS
    private lazy var updates = SPUStandardUpdaterController(startingUpdater: true, updaterDelegate: nil, userDriverDelegate: nil)
    var automaticChecks: Bool {
        get { updates.updater.automaticallyChecksForUpdates }
        set { updates.updater.automaticallyChecksForUpdates = newValue }
    }
    @objc func checkUpdates() { updates.checkForUpdates(nil) }
    #endif

    func applicationDidFinishLaunching(_ notification: Notification) {
        onboarding = UserDefaults.standard.string(forKey: "provider") == nil && UserDefaults.standard.dictionary(forKey: "modelCache") == nil && UserDefaults.standard.string(forKey: "model") == nil
        settings = onboarding
        #if !LINELENS_TOOLS
        _ = updates
        #endif
        _ = maiMemo
        installMenu()
        item = NSStatusBar.system.statusItem(withLength: NSStatusItem.variableLength)
        let menu = NSMenu()
        menu.addItem(withTitle: "打开 LineLens", action: #selector(openStudy), keyEquivalent: "")
        #if !LINELENS_TOOLS
        menu.addItem(withTitle: "检查更新…", action: #selector(checkUpdates), keyEquivalent: "").target = self
        #endif
        menu.addItem(withTitle: "设置…", action: #selector(openSettings), keyEquivalent: "")
        menu.addItem(.separator())
        menu.addItem(withTitle: "退出 LineLens", action: #selector(NSApplication.terminate(_:)), keyEquivalent: "")
        item.menu = menu
        updateIcon()
        panel = NSPanel(contentRect: NSRect(x: 0, y: 0, width: 520, height: 680), styleMask: [.titled, .closable, .resizable, .miniaturizable, .fullSizeContentView], backing: .buffered, defer: false)
        panel.title = "LineLens · 台词精读"
        panel.titlebarAppearsTransparent = true
        panel.titleVisibility = .hidden
        panel.isFloatingPanel = true
        panel.minSize = NSSize(width: 465, height: 540)
        panel.isReleasedWhenClosed = false
        panel.hidesOnDeactivate = false
        panel.level = .floating
        panel.collectionBehavior = [.moveToActiveSpace, .fullScreenAuxiliary]
        panel.contentView = NSHostingView(rootView: StudyView(state: self))
        panel.center()
        reading = ReadingPanel(contentRect: NSRect(x: 0, y: 0, width: 376, height: 154),
                               styleMask: [.borderless], backing: .buffered, defer: false)
        reading.title = "LineLens · 随看精读"
        reading.isFloatingPanel = true
        reading.isMovableByWindowBackground = true
        reading.isReleasedWhenClosed = false
        reading.hidesOnDeactivate = false
        reading.isOpaque = false
        reading.backgroundColor = .clear
        reading.hasShadow = true
        reading.level = .floating
        reading.collectionBehavior = [.moveToActiveSpace, .fullScreenAuxiliary]
        let host = NSHostingView(rootView: StudyView(state: self, compact: true))
        host.sizingOptions = []
        reading.contentView = host
        var event = EventTypeSpec(eventClass: OSType(kEventClassKeyboard), eventKind: UInt32(kEventHotKeyPressed))
        InstallEventHandler(GetApplicationEventTarget(), { _, event, _ in
            var key = EventHotKeyID()
            guard GetEventParameter(event, EventParamName(kEventParamDirectObject), EventParamType(typeEventHotKeyID), nil, MemoryLayout<EventHotKeyID>.size, nil, &key) == noErr else { return OSStatus(eventNotHandledErr) }
            let id = key.id
            Task { @MainActor in
                guard let controller = NSApp.delegate as? Controller else { return }
                switch id {
                case 1: controller.readLine()
                case 2: controller.toggleTracking()
                default: break
                }
            }
            return noErr
        }, 1, &event, nil, nil)
        let shortcuts = [(kVK_ANSI_L, optionKey | cmdKey, "⌥⌘L"),
                         (kVK_ANSI_K, optionKey | cmdKey, "⌥⌘K")]
        for (index, shortcut) in shortcuts.enumerated() {
            let (key, modifiers, label) = shortcut
            var ref: EventHotKeyRef?
            let id = EventHotKeyID(signature: 0x4C4E4C53, id: UInt32(index + 1))
            if RegisterEventHotKey(UInt32(key), UInt32(modifiers), id, GetApplicationEventTarget(), 0, &ref) == noErr, let ref {
                registered.append(ref)
            } else { shortcutError += "快捷键 \(label) 已被占用。" }
        }
        show()
        if !onboarding {
            let active = service
            Task { _ = try? await active.models(key: Secrets.read(active.account)) }
        }
        if CommandLine.arguments.contains("--check-access") { Task { await checkAccess() } }
    }
    func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows flag: Bool) -> Bool { show(); return true }
    func installMenu() {
        let main = NSMenu()
        let application = main.addItem(withTitle: "LineLens", action: nil, keyEquivalent: "")
        let menu = NSMenu()
        menu.addItem(withTitle: "打开 LineLens", action: #selector(openStudy), keyEquivalent: "0")
        #if !LINELENS_TOOLS
        menu.addItem(withTitle: "检查更新…", action: #selector(checkUpdates), keyEquivalent: "").target = self
        #endif
        menu.addItem(withTitle: "设置…", action: #selector(openSettings), keyEquivalent: ",")
        menu.addItem(.separator())
        menu.addItem(withTitle: "隐藏 LineLens", action: #selector(NSApplication.hide(_:)), keyEquivalent: "h")
        menu.addItem(withTitle: "退出 LineLens", action: #selector(NSApplication.terminate(_:)), keyEquivalent: "q")
        application.submenu = menu
        let edit = NSMenu(title: "编辑")
        for (title, selector, key) in [("撤销", "undo:", "z"), ("剪切", "cut:", "x"), ("复制", "copy:", "c"), ("粘贴", "paste:", "v"), ("全选", "selectAll:", "a")] {
            edit.addItem(withTitle: title, action: NSSelectorFromString(selector), keyEquivalent: key)
        }
        main.addItem(withTitle: "编辑", action: nil, keyEquivalent: "").submenu = edit
        NSApp.mainMenu = main
    }
    @objc func openStudy() { showingNotebook = false; settings = false; show() }
    @objc func openSettings() { showingNotebook = false; settings = true; show() }
    func updateIcon() {
        item.isVisible = menuVisible || tracking
        NSApp.dockTile.badgeLabel = tracking ? "ON" : nil
        item.button?.image = NSImage(systemSymbolName: tracking ? "captions.bubble.fill" : "captions.bubble", accessibilityDescription: "LineLens")
        item.button?.title = tracking ? " ON" : ""
        item.button?.toolTip = tracking ? "正在跟看字幕 · ⌥⌘K 停止" : "LineLens · ⌥⌘L 精读"
    }
    private func presentReading() {
        if let app = NSWorkspace.shared.frontmostApplication, app.processIdentifier != getpid() { previousApp = app }
        panel.orderOut(nil)
        if !reading.isVisible {
            let screen = NSScreen.screens.first { $0.frame.contains(NSEvent.mouseLocation) } ?? NSScreen.main
            if let bounds = screen?.visibleFrame {
                reading.setFrameTopLeftPoint(NSPoint(x: bounds.maxX - 396, y: bounds.maxY - 24))
            }
        }
        resizeReading(presenting: true)
        NSApp.activate(ignoringOtherApps: true)
        reading.makeKeyAndOrderFront(nil)
        follow.avoidOverlap(with: reading)
    }
    static func readingHeight(required: CGFloat, available: CGFloat) -> CGFloat {
        min(ceil(max(260, required)), floor(available * 0.78), 760)
    }
    func resizeReading(required: CGFloat? = nil, presenting: Bool = false) {
        guard let reading, presenting || reading.isVisible, let screen = reading.screen ?? NSScreen.main else { return }
        let bounds = screen.visibleFrame.insetBy(dx: 10, dy: 10)
        let height = required.map { Self.readingHeight(required: $0, available: bounds.height) }
            ?? min(bounds.height, busy ? 154 : 216)
        var frame = reading.frame
        frame.origin.y = max(bounds.minY, min(frame.maxY, bounds.maxY) - height)
        frame.size.height = height
        guard frame != reading.frame else { return }
        reading.setFrame(frame, display: true)
        follow.avoidOverlap(with: reading)
    }
    @objc func show() {
        reading.orderOut(nil)
        if let app = NSWorkspace.shared.frontmostApplication, app.processIdentifier != getpid() { previousApp = app }
        NSApp.activate(ignoringOtherApps: true)
        if panel.isMiniaturized { panel.deminiaturize(nil) }
        panel.makeKeyAndOrderFront(nil)
        follow.avoidOverlap(with: panel)
    }
    func dismiss() {
        if reading.isVisible {
            cancel()
            reading.orderOut(nil)
        }
        panel.orderOut(nil)
        previousApp?.activate(options: [])
    }
    func frontPID() -> pid_t? {
        guard let pid = NSWorkspace.shared.frontmostApplication?.processIdentifier, pid != getpid() else {
            notice = "请先点击播放器，再按快捷键。"; show(); return nil
        }
        return pid
    }
    private func captureMessage(_ error: Error) -> String {
        let code = error as NSError
        accessDenied = code.domain == SCStreamErrorDomain && code.code == SCStreamError.Code.userDeclined.rawValue
        if accessDenied {
            return "系统拒绝了当前版本的屏幕访问。若开关已打开，请在系统设置中选中 LineLens，点减号移除，再用加号添加当前应用，然后退出并重新打开。"
        }
        return error.localizedDescription
    }
    func checkAccess() async {
        guard !checkingAccess else { return }
        checkingAccess = true
        notice = ""
        defer { checkingAccess = false }
        do {
            _ = try await SCShareableContent.excludingDesktopWindows(true, onScreenWindowsOnly: true)
            accessDenied = false
            notice = "屏幕录制权限已开启，请回到视频窗口按 ⌥⌘L。"
        } catch {
            notice = captureMessage(error)
        }
        if CommandLine.arguments.contains("--check-access") {
            FileHandle.standardOutput.write(Data((notice + "\n").utf8))
        }
    }
    func chooseWindow() async {
        guard !finding else { return }
        let refreshing = picking
        finding = true
        defer { finding = false }
        do {
            let windows = try await Reader.sources()
            guard !refreshing || picking else { return }
            sources = windows
            notice = windows.isEmpty ? "请先打开视频窗口，再点刷新。" : ""
            picking = true
        } catch { notice = captureMessage(error) }
    }
    func begin(_ source: VideoSource) {
        picking = false
        if busy { cancel() }
        selected = nil
        notice = ""
        reading.orderOut(nil)
        panel.orderOut(nil)
        follow.start(source, controller: self)
    }
    func toggleTracking() {
        if tracking { follow.stop(); return }
        guard !picking else { return }
        guard !finding else { return }
        guard let pid = NSWorkspace.shared.frontmostApplication?.processIdentifier, pid != getpid() else {
            show(); Task { await chooseWindow() }; return
        }
        finding = true
        Task {
            defer { finding = false }
            do {
                guard let target = try await Reader.sources().first(where: { $0.pid == pid }) else {
                    throw Issue("请先打开视频窗口。")
                }
                begin(target)
            } catch { notice = captureMessage(error); show() }
        }
    }
    func study(_ caption: Caption) {
        showingNotebook = false
        settings = false
        line = caption.text
        selected = caption
        submit()
        presentReading()
    }
    @Published private(set) var timings: [StudyTiming] = []
    private func beginTiming(_ mode: String) {
        let label = mode + " · " + service.model + (service.fastStudy ? " · low" : "")
        needsRetry = false
        timings.insert(StudyTiming(label: label), at: 0)
        timings = Array(timings.prefix(10))
    }
    private func progress(_ stage: String, _ partial: String?) {
        guard !Task.isCancelled, !timings.isEmpty else { return }
        if !stage.isEmpty { timings[0].mark(stage) }
        if let partial {
            let hadTopics = card?.topics.isEmpty == false
            let hadDetail = card?.sections.isEmpty == false
            display(partial, streaming: true)
            if !hadTopics, let card, !card.topics.isEmpty {
                timings[0].mark("首个重点可用")
            }
            if !hadDetail, let card, !card.sections.isEmpty { timings[0].mark("首段详解可用") }
            if !wordMode && activeTopic == nil { sentenceCard = card }
            activity = wordMode ? "正在补充词条…" : "正在生成讲解…"
        }
    }
    func cancel() {
        if busy {
            progress("已停止", nil)
            needsRetry = true
        }
        operation?.cancel()
        activity = nil
    }
    func readLine() {
        guard let pid = frontPID() else { return }
        cancel()
        showingNotebook = false
        settings = false
        beginTiming("截图精读")
        activity = "正在识别英文字幕…"
        resetCards()
        answer = ""; notice = ""; line = ""; selected = nil
        presentReading()
        operation = Task {
            do {
                let (id, text) = try await Reader.capture(pid: pid, event: progress)
                try Task.checkCancellation()
                accessDenied = false
                line = text
                if !text.isEmpty, id == follow.source?.id {
                    follow.record(text)
                    if let sentence = follow.latest {
                        line = sentence.text
                        selected = sentence
                    }
                }
                guard !text.isEmpty else { throw Issue("没识别到英文字幕。请确认字幕可见后重试，或直接粘贴台词。") }
                await analyze()
            } catch {
                if Task.isCancelled { return }
                progress("取句失败", nil)
                activity = nil; notice = captureMessage(error)
                if accessDenied { show() }
            }
        }
    }
    func submit(focus: String = "") {
        cancel()
        if !focus.isEmpty {
            if !wordMode { previousTopic = activeTopic }
            selectedWord = focus
            if let saved = cachedWords[focus] {
                activeTopic = nil
                wordMode = true
                notice = ""
                needsRetry = false
                display(saved, streaming: false)
                return
            }
        }
        beginTiming(focus.isEmpty ? "文本精读" : "指定查词")
        answer = ""
        notice = ""
        activity = focus.isEmpty ? "正在分析台词…" : "正在查词…"
        operation = Task { await analyze(focus: focus) }
    }

    private func request(focus: String = "", topic: LearningCard.Topic? = nil) async throws -> String {
        let result = try await explain(line, studyContext, service, focus, topic, progress)
        try Task.checkCancellation()
        display(result, streaming: false)
        return result
    }

    private func loadDetail(_ topic: LearningCard.Topic) async throws {
        let lookup = topic.meaning.isEmpty
        let result = try await request(focus: lookup ? topic.expression : "", topic: lookup ? nil : topic)
        guard card?.hasExplanation(for: topic) == true else {
            throw Issue("模型未给出「\(topic.expression)」的详细用法，请重试。")
        }
        cachedAnswers[topic.id] = result
    }

    private func analyze(focus: String = "", topic: LearningCard.Topic? = nil) async {
        guard !Task.isCancelled else { return }
        if onboarding { settings = true; show(); activity = nil; return }
        if topic == nil {
            answer = ""
            card = nil
            activeTopic = nil
            wordMode = !focus.isEmpty
            if !wordMode { resetCards() }
            else if sentenceCard == nil { studyContext = preceding.suffix(8).map(\.text).joined(separator: "\n") }
            activity = wordMode ? "正在解析「\(focus)」的词义和用法…" : "正在翻译并分析台词…"
        }
        if topic == nil && !wordMode {
            studyContext = preceding.suffix(8).map(\.text).joined(separator: "\n")
        }
        do {
            if let topic {
                try await loadDetail(topic)
            } else if wordMode {
                let result = try await request(focus: focus)
                cachedWords[focus] = result
            } else {
                let result = try await request()
                sentenceCard = card
                if let card, let first = card.topics.first, !card.hasExplanation(for: first) {
                    // Keep the overview and use the same cache and retry path as a manual topic selection.
                    activeTopic = first
                    activity = "正在补充「\(first.expression)」的用法…"
                    progress("补充首项详解", nil)
                    try await loadDetail(first)
                } else {
                    sentenceAnswer = result
                    needsRetry = card == nil
                }
            }
            if !needsRetry, var entry = currentEntry {
                entry.pending = false
                notebook.complete(entry)
            }
            progress("结果就绪", nil)
        } catch {
            if Task.isCancelled { return }
            needsRetry = true
            progress("请求失败", nil)
            notice = error.localizedDescription
        }
        activity = nil
    }
}

#if !LINELENS_TOOLS
@main enum LineLens {
    @MainActor static func main() {
        let app = NSApplication.shared
        let controller = Controller()
        app.delegate = controller
        app.setActivationPolicy(.regular)
        app.run()
    }
}
#endif
