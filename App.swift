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

enum VideoAction: Int, CaseIterable {
    case read = 1, follow, mask
    var title: String {
        switch self {
        case .read: return "暂停精读"
        case .follow: return "开始或停止跟看"
        case .mask: return "开启或关闭中文字幕遮挡"
        }
    }
    var preference: String { "videoShortcut.\(rawValue)" }
    var standard: VideoShortcut { VideoShortcut(modifiers: optionKey, key: String(rawValue)) }
}

struct VideoShortcut: Equatable {
    static let modifiersList = [optionKey, controlKey, controlKey | shiftKey, optionKey | shiftKey,
                                optionKey | cmdKey, controlKey | optionKey, controlKey | cmdKey]
    static let keys = Array("1234567890ABCDEFGHIJKLMNOPQRSTUVWXYZ").map(String.init)
    private static let codes = [kVK_ANSI_1, kVK_ANSI_2, kVK_ANSI_3, kVK_ANSI_4, kVK_ANSI_5,
        kVK_ANSI_6, kVK_ANSI_7, kVK_ANSI_8, kVK_ANSI_9, kVK_ANSI_0, kVK_ANSI_A, kVK_ANSI_B,
        kVK_ANSI_C, kVK_ANSI_D, kVK_ANSI_E, kVK_ANSI_F, kVK_ANSI_G, kVK_ANSI_H, kVK_ANSI_I,
        kVK_ANSI_J, kVK_ANSI_K, kVK_ANSI_L, kVK_ANSI_M, kVK_ANSI_N, kVK_ANSI_O, kVK_ANSI_P,
        kVK_ANSI_Q, kVK_ANSI_R, kVK_ANSI_S, kVK_ANSI_T, kVK_ANSI_U, kVK_ANSI_V, kVK_ANSI_W,
        kVK_ANSI_X, kVK_ANSI_Y, kVK_ANSI_Z]
    var modifiers: Int
    var key: String
    var code: Int? { Self.keys.firstIndex(of: key).map { Self.codes[$0] } }
    static func symbols(_ flags: Int) -> String {
        [(controlKey, "⌃"), (optionKey, "⌥"), (shiftKey, "⇧"), (cmdKey, "⌘")]
            .compactMap { flags & $0.0 == 0 ? nil : $0.1 }.joined()
    }
    var label: String { Self.symbols(modifiers) + key }
}

private final class StandbyHost: NSHostingView<StandbyView> {
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
}

private class StudyPanel: NSPanel {
    override func orderOut(_ sender: Any?) {
        if isVisible { PronunciationPlayer.shared.stop() }
        super.orderOut(sender)
    }
    override func close() {
        PronunciationPlayer.shared.stop()
        super.close()
    }
}

private final class MainPanel: StudyPanel {
    var onMinimize: (() -> Void)?
    override func miniaturize(_ sender: Any?) { onMinimize?() }
}

private final class ReadingPanel: StudyPanel {
    override var canBecomeKey: Bool { true }
    override func cancelOperation(_ sender: Any?) { (NSApp.delegate as? Controller)?.dismiss() }
}

@MainActor final class Controller: NSObject, NSApplicationDelegate, ObservableObject {
    @Published var line = "" {
        didSet {
            if line != oldValue {
                selected = nil
                readingStill = nil
                resetCards()
                answer = ""
            }
        }
    }
    let follow = FollowSession()
    private(set) var readingStill: CaptionStill?
    @Published var saveStills = (UserDefaults.standard.object(forKey: "saveCaptionStills") as? Bool) ?? true {
        didSet {
            UserDefaults.standard.set(saveStills, forKey: "saveCaptionStills")
            if !saveStills {
                readingStill = nil
                selected?.still = nil
                follow.clearStills()
            }
        }
    }
    lazy var notebook = Notebook()
    lazy var maiMemo = MaiMemoSync(book: notebook)
    @Published var showingNotebook = false
    private var lastBookmark: (topic: LearningCard.Topic, sentence: String, selection: LookupWords.Target?, expression: String, wordIndex: Int?)?
    var currentEntry: NotebookEntry? {
        guard let card, let topic = displayedTopic, !topic.meaning.isEmpty else { return nil }
        // Streaming updates redraw the star for every chunk of explanation.
        if lastBookmark?.topic != topic || lastBookmark?.sentence != line || lastBookmark?.selection != selectedWord {
            var wordIndex: Int?
            if let selectedWord, LookupWords.tokens(in: line).first(where: {
                $0.word.lowercased() == selectedWord.word.lowercased()
            }) != selectedWord {
                wordIndex = selectedWord.range.location
            }
            lastBookmark = (topic, line, selectedWord, topic.bookmarkExpression(in: line, selection: selectedWord), wordIndex)
        }
        return NotebookEntry(kind: topic.kind, expression: lastBookmark?.expression ?? topic.label, meaning: topic.meaning,
                             sentence: line, translation: wordMode ? sentenceCard?.translation ?? "" : card.translation,
                             sections: card.sections, pending: busy || needsRetry,
                             originalWord: topic.kind == "词汇" ? topic.expression : nil, wordIndex: lastBookmark?.wordIndex)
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
    @Published private(set) var selectedWord: LookupWords.Target?
    var wordMode: Bool { selectedWord != nil }
    @Published var notice = ""
    @Published private(set) var activity: String?
    var busy: Bool { activity != nil }
    var readingReady: Bool { localSentence || wordMode || (!answer.isEmpty && (!busy || answer.contains("\n"))) }
    @Published private(set) var checkingAccess = false
    var tracking: Bool { follow.live }
    @Published var accessDenied = false
    @Published private var shortcuts: [VideoAction: VideoShortcut] = [:]
    private var registered: [VideoAction: EventHotKeyRef] = [:]
    @Published private var unavailable: Set<VideoAction> = []
    var shortcutError: String {
        unavailable.map { "快捷键 \(shortcut($0).label) 不可用，请在设置中更换。" }.joined(separator: "\n")
    }
    func shortcut(_ action: VideoAction) -> VideoShortcut { shortcuts[action] ?? action.standard }

    func bind(_ action: VideoAction, to candidate: VideoShortcut, defaults: UserDefaults = .standard) throws {
        if registered[action] != nil && candidate == shortcut(action) { return }
        guard !VideoAction.allCases.contains(where: { $0 != action && shortcut($0) == candidate }) else {
            throw Issue("该快捷键已用于其他动作。")
        }
        guard let code = candidate.code, VideoShortcut.modifiersList.contains(candidate.modifiers) else {
            throw Issue("请选择有效的组合键。")
        }
        var ref: EventHotKeyRef?
        let id = EventHotKeyID(signature: 0x4C4E4C53, id: UInt32(action.rawValue))
        guard RegisterEventHotKey(UInt32(code), UInt32(candidate.modifiers), id, GetApplicationEventTarget(), 0, &ref) == noErr, let ref else {
            throw Issue("\(candidate.label) 无法注册，可能已被占用。")
        }
        if let old = registered[action], UnregisterEventHotKey(old) != noErr {
            UnregisterEventHotKey(ref)
            throw Issue("无法释放原快捷键。")
        }
        registered[action] = ref
        shortcuts[action] = candidate
        unavailable.remove(action)
        defaults.set(["modifiers": candidate.modifiers, "key": candidate.key], forKey: action.preference)
        if item != nil { updateIcon() }
    }

    func restoreShortcuts(defaults: UserDefaults) {
        for action in VideoAction.allCases {
            if let stored = defaults.dictionary(forKey: action.preference),
               let modifiers = stored["modifiers"] as? Int, let key = stored["key"] as? String {
                shortcuts[action] = VideoShortcut(modifiers: modifiers, key: key)
            }
        }
        // Preserve earlier custom bindings if they already use the new default.
        if shortcuts[.mask] == nil, [.read, .follow].contains(where: { shortcut($0) == VideoAction.mask.standard }),
           let key = VideoShortcut.keys.first(where: { key in
               let candidate = VideoShortcut(modifiers: optionKey, key: key)
               return candidate != shortcut(.read) && candidate != shortcut(.follow)
           }) {
            shortcuts[.mask] = VideoShortcut(modifiers: optionKey, key: key)
        }
    }

    func registerShortcuts(defaults: UserDefaults = .standard) {
        restoreShortcuts(defaults: defaults)
        for action in VideoAction.allCases {
            do { try bind(action, to: shortcut(action), defaults: defaults) }
            catch { unavailable.insert(action) }
        }
    }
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
    @Published var localMode = false
    enum SetupPage {
        case welcome, sample(Controller), services, connect(Provider, [String])
        case tour(SetupStep), tourConnect(Provider, [String]), verified(String, LearningCard)

        var step: SetupStep? {
            switch self {
            case .tour(let step): return step
            case .tourConnect, .verified: return .model
            default: return nil
            }
        }
    }
    @Published var setupPage: SetupPage?
    private var setupDefaults = UserDefaults.standard
    private let progressKey = "onboardingStep"
    @Published var screenAuthorized = false
    @Published private(set) var screenAccessError = ""

    func advanceSetup(_ step: SetupStep) {
        if step == .screen { notice = "" }
        setupDefaults.set(step.rawValue, forKey: progressKey)
        setupPage = .tour(step)
    }

    func backToWelcome() {
        setupDefaults.removeObject(forKey: progressKey)
        setupPage = .welcome
    }

    func chooseLocalSetup() {
        useLocalMode(defaults: setupDefaults)
        advanceSetup(.local)
    }

    func finishSetup() {
        if localMode { setupDefaults.set(true, forKey: "preferLocalStudy") }
        setupDefaults.removeObject(forKey: progressKey)
        setupPage = nil
    }

    func refreshScreenAccess() {
        #if !LINELENS_TOOLS
        guard !checkingAccess else { return }
        screenAuthorized = CGPreflightScreenCaptureAccess()
        if screenAuthorized { screenAccessError = "" }
        if screenAuthorized && accessDenied { accessDenied = false; notice = "" }
        #endif
    }


    func activate(_ connection: Service, replacing previous: Service? = nil, keyChanged: Bool = false, defaults: UserDefaults = .standard) {
        if connection != service || keyChanged { follow.setExtraction(false) }
        connection.save(defaults: defaults, replacing: previous)
        defaults.removeObject(forKey: "preferLocalStudy")
        service = connection
        if localMode {
            cancel()
            resetCards()
            answer = ""
        }
        localMode = false
        follow.canExtract = true
        notice = ""
    }

    func browseServices() {
        setupPage = .services
    }

    func prepareLaunch(defaults: UserDefaults) {
        let unconfigured = defaults.string(forKey: "provider") == nil && defaults.dictionary(forKey: "modelCache") == nil
            && defaults.string(forKey: "model") == nil
        let prefersLocal = defaults.bool(forKey: "preferLocalStudy")
        localMode = unconfigured || prefersLocal
        setupDefaults = defaults
        if let raw = defaults.string(forKey: progressKey), let step = SetupStep(rawValue: raw) {
            let resume = unconfigured && !prefersLocal ? SetupStep.model : step
            setupPage = .tour(resume == .local && !localMode ? .model : resume)
            return
        }
        setupPage = unconfigured && !prefersLocal && !defaults.bool(forKey: "localFollowOnly") ? .welcome : nil
    }

    func useLocalMode(defaults: UserDefaults = .standard) {
        defaults.set(true, forKey: "preferLocalStudy")
        if !localMode {
            follow.setExtraction(false)
            cancel()
            resetCards()
            notice = ""
            answer = ""
            localMode = true
            follow.canExtract = false
        }
        setupPage = nil
    }

    private(set) var localExample: StudyScene?

    func startLocalExample() {
        guard localMode, line.isEmpty, !busy else { return }
        do {
            let scene = try StudyScene.load()
            line = scene.line
            notice = ""
            localExample = scene
            sentenceCard = LearningCard(translation: scene.translation, topics: [], sections: [])
            card = sentenceCard
            answer = scene.translation
        } catch { notice = error.localizedDescription }
    }

    func connectModel() {
        showingNotebook = false
        switch setupPage {
        case .sample: setupPage = nil
        case nil: break
        default: return
        }
        if localMode && Service.saved().isEmpty { browseServices() }
        else { settings = true }
    }

    func previewAI() {
        do {
            let lesson = try Controller.sampleLesson()
            if localExample != nil, let selectedWord { lesson.lookup(selectedWord) }
            setupPage = .sample(lesson)
        } catch { notice = error.localizedDescription }
    }

    @objc func openWelcome() {
        guard !busy else { show(); return }
        showingNotebook = false
        settings = false
        setupPage = .welcome
        show()
    }
    @Published var menuVisible = UserDefaults.standard.bool(forKey: "showMenu") {
        didSet {
            item?.isVisible = menuVisible || tracking || masking
            UserDefaults.standard.set(menuVisible, forKey: "showMenu")
        }
    }
    private var panel: MainPanel!
    private var standby: NSPanel?
    private var standbyClosed = false
    private var reading: ReadingPanel!
    @Published private(set) var card: LearningCard?
    var explain = Tutor.explain
    private var sentenceCard: LearningCard?
    private var cachedAnswers: [String: String] = [:]
    private var activeTopic: LearningCard.Topic?
    private var studyContext = ""
    private var cachedWords: [LookupWords.Target: String] = [:]
    struct LookupParent {
        let card: LearningCard?
        let answer: String
        let active: LearningCard.Topic?
        let topic: LearningCard.Topic?
        let entry: NotebookEntry?
        let needsRetry: Bool
    }
    private(set) var lookupParent: LookupParent?
    var expressionTopic: LearningCard.Topic? {
        guard let topic = wordMode ? lookupParent?.topic : displayedTopic,
              ["短语", "搭配", "句式"].contains(topic.kind) else { return nil }
        return topic
    }
    var displayedTopic: LearningCard.Topic? {
        if let activeTopic { return card?.topics.first { $0.id == activeTopic.id } ?? activeTopic }
        return card?.topics.first
    }

    func showValidatedLesson(line sample: String, reply: String, card: LearningCard) {
        guard line.isEmpty, !busy else { return }
        line = sample
        sentenceAnswer = reply
        sentenceCard = card
        answer = reply
        self.card = card
    }

    // The full lesson stays available for lookups and bookmarks throughout the reveal.
    enum SampleStage: Equatable {
        case loading, translation(String), detail(Int, Int), complete
    }
    @Published var sampleStage: SampleStage = .complete

    func playSample() async {
        guard sampleStage == .loading, let card else { return }
        do {
            try await Task.sleep(for: .milliseconds(380))
            for length in stride(from: 2, to: card.translation.count, by: 3) {
                guard sampleStage != .complete else { return }
                sampleStage = .translation(String(card.translation.prefix(length)))
                try await Task.sleep(for: .milliseconds(30))
            }
            guard sampleStage != .complete else { return }
            sampleStage = .detail(0, 0)
            for (index, section) in card.sections.enumerated() {
                try await Task.sleep(for: .milliseconds(65))
                let length = section.rows.reduce(0) { $0 + LearningCard.formatted($1).characters.count }
                for count in stride(from: 6, to: length + 6, by: 6) {
                    guard sampleStage != .complete else { return }
                    sampleStage = .detail(index, count)
                    try await Task.sleep(for: .milliseconds(30))
                }
            }
            sampleStage = .complete
        } catch { sampleStage = .complete }
    }

    static func sampleLesson() throws -> Controller {
        let scene = try StudyScene.load()
        let lesson = Controller()
        lesson.notebook = Notebook(url: nil)
        lesson.explain = { _, _, _, _, _, _, _ in throw Issue("示例仅支持离线内容。") }
        let highlights = scene.highlights ?? []
        let reply = ([scene.translation, "短语｜" + scene.phrase + "｜" + scene.meaning]
                     + highlights.map { $0.heading } + scene.detail).joined(separator: "\n")
        let card = try Tutor.validatedSample(reply, source: scene.line)
        lesson.showValidatedLesson(line: scene.line, reply: reply, card: card)
        guard card.topics.count == highlights.count + 1 else { throw Issue("示例重点不完整。") }
        for (topic, highlight) in zip(card.topics.dropFirst(), highlights) {
            guard highlight.heading.components(separatedBy: "｜").dropFirst().first == topic.expression else {
                throw Issue("示例重点缺少讲解。")
            }
            lesson.cachedAnswers[topic.id] = highlight.detail.joined(separator: "\n")
        }
        for target in LookupWords.tokens(in: scene.line) {
            guard let definition = scene.definition(for: target.word) else { throw Issue("示例词条不完整。") }
            lesson.cachedWords[target] = ([target.word] + definition).joined(separator: "\n")
        }
        lesson.sampleStage = .loading
        return lesson
    }

    @Published private(set) var translationRequest: UUID?
    private(set) var localPhrase: NotebookEntry?
    var localSentence: Bool { localMode && sentenceCard != nil }
    var localTranslation: String { sentenceCard?.translation ?? "" }
    @Published private(set) var inReadingPanel = false

    private func beginLocalReading() {
        activity = nil
        sentenceCard = LearningCard(translation: "", topics: [], sections: [])
        card = sentenceCard
        translationRequest = UUID()
    }

    func translationUnavailable(_ request: UUID) {
        guard request == translationRequest else { return }
        translationRequest = nil
    }

    func finishTranslation(_ text: String, request: UUID) {
        guard localSentence, request == translationRequest else { return }
        translationRequest = nil
        sentenceCard = LearningCard(translation: text, topics: [], sections: [])
        localPhrase?.translation = text
        if !wordMode {
            card = sentenceCard
            answer = text
        }
    }

    private func resetCards() {
        translationRequest = nil
        localExample = nil
        localPhrase = nil
        PronunciationPlayer.shared.stop()
        card = nil
        sentenceCard = nil
        cachedAnswers = [:]
        activeTopic = nil
        sentenceAnswer = ""
        studyContext = ""
        cachedWords = [:]
        lookupParent = nil
        selectedWord = nil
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
        sampleStage = .complete
        cancel()
        activeTopic = topic
        selectedWord = nil
        lookupParent = nil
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
    var canRestoreSentence: Bool { lookupParent != nil }
    @Published private(set) var needsRetry = false
    func retryStudy() {
        if let activeTopic { choose(activeTopic) }
        else if let selectedWord { lookup(selectedWord) }
        else { submit() }
    }
    func restoreSentence() {
        guard let parent = lookupParent else { return }
        cancel()
        selectedWord = nil
        lookupParent = nil
        notice = ""
        if localSentence {
            card = sentenceCard
            answer = localTranslation
            localPhrase = nil
            return
        }
        activeTopic = parent.active
        card = parent.card
        answer = parent.answer
        needsRetry = parent.needsRetry
    }
    private var item: NSStatusItem!
    deinit {
        for ref in registered.values { UnregisterEventHotKey(ref) }
    }
    private var previousApp: NSRunningApplication?
    private var operation: Task<Void, Never>?
    private var requestID = UUID()

    #if !LINELENS_TOOLS
    private lazy var updates = SPUStandardUpdaterController(startingUpdater: true, updaterDelegate: nil, userDriverDelegate: nil)
    var automaticChecks: Bool {
        get { updates.updater.automaticallyChecksForUpdates }
        set { updates.updater.automaticallyChecksForUpdates = newValue }
    }
    @objc func checkUpdates() { updates.checkForUpdates(nil) }

    // Sparkle uses separate windows for checking, offering and installing updates.
    // Only raise one once it takes focus, so scheduled checks stay in the background.
    private weak var updateWindow: NSWindow?

    @objc private func updateWindowBecameKey(_ notification: Notification) {
        guard let window = notification.object as? NSWindow,
              let controller = window.windowController,
              Bundle(for: type(of: controller)) == Bundle(for: SPUStandardUpdaterController.self) else { return }
        updateWindow = window
        raiseUpdateWindow()
    }

    private func raiseUpdateWindow() {
        updateWindow?.level = NSWindow.Level(rawValue: NSWindow.Level.floating.rawValue + 1)
    }

    func applicationDidResignActive(_ notification: Notification) {
        updateWindow?.level = .normal
    }
    #endif

    func setupPanels() {
        panel = MainPanel(contentRect: NSRect(x: 0, y: 0, width: 520, height: 680), styleMask: [.titled, .closable, .resizable, .miniaturizable, .fullSizeContentView], backing: .buffered, defer: false)
        panel.onMinimize = { [weak self] in self?.minimizeStudy() }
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
        let host = NSHostingView(rootView: StudyView(state: self, compact: true).playbackPanelStyle())
        host.sizingOptions = []
        host.wantsLayer = true
        reading.contentView = host
    }

    func applicationDidFinishLaunching(_ notification: Notification) {
        prepareLaunch(defaults: .standard)
        #if !LINELENS_TOOLS
        NotificationCenter.default.addObserver(self, selector: #selector(updateWindowBecameKey(_:)),
                                               name: NSWindow.didBecomeKeyNotification, object: nil)
        _ = updates
        #endif
        if CommandLine.arguments.contains("--check-maimemo") { showingNotebook = true }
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
        maskMenuItem = menu.insertItem(withTitle: "关闭中文字幕遮挡", action: #selector(toggleSubtitleMask), keyEquivalent: "", at: 1)
        maskMenuItem?.target = self
        automaticItem = menu.insertItem(withTitle: "自动识别中文行", action: #selector(useAutomaticMask), keyEquivalent: "", at: 1)
        fixedItem = menu.insertItem(withTitle: "框选固定区域…", action: #selector(selectMaskRegion), keyEquivalent: "", at: 2)
        automaticItem?.target = self
        fixedItem?.target = self
        item.menu = menu
        updateIcon()
        setupPanels()
        var event = EventTypeSpec(eventClass: OSType(kEventClassKeyboard), eventKind: UInt32(kEventHotKeyPressed))
        InstallEventHandler(GetApplicationEventTarget(), { _, event, _ in
            var key = EventHotKeyID()
            guard GetEventParameter(event, EventParamName(kEventParamDirectObject), EventParamType(typeEventHotKeyID), nil, MemoryLayout<EventHotKeyID>.size, nil, &key) == noErr else { return OSStatus(eventNotHandledErr) }
            guard key.signature == 0x4C4E4C53 else { return OSStatus(eventNotHandledErr) }
            let id = key.id
            Task { @MainActor in
                guard let controller = NSApp.delegate as? Controller else { return }
                switch VideoAction(rawValue: Int(id)) {
                case .read: controller.readLine()
                case .follow: controller.toggleTracking()
                case .mask: controller.toggleSubtitleMask()
                default: break
                }
            }
            return noErr
        }, 1, &event, nil, nil)
        registerShortcuts()
        show()
        if CommandLine.arguments.contains("--check-access") { Task { await checkAccess() } }
    }
    func applicationWillHide(_ notification: Notification) { PronunciationPlayer.shared.stop() }
    func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows flag: Bool) -> Bool { show(); return true }
    func installMenu() {
        let main = NSMenu()
        let application = main.addItem(withTitle: "LineLens", action: nil, keyEquivalent: "")
        let menu = NSMenu()
        menu.addItem(withTitle: "打开 LineLens", action: #selector(openStudy), keyEquivalent: "0")
        menu.addItem(withTitle: "入门体验…", action: #selector(openWelcome), keyEquivalent: "").target = self
        #if !LINELENS_TOOLS
        menu.addItem(withTitle: "检查更新…", action: #selector(checkUpdates), keyEquivalent: "").target = self
        #endif
        menu.addItem(withTitle: "设置…", action: #selector(openSettings), keyEquivalent: ",")
        menu.addItem(.separator())
        menu.addItem(withTitle: "最小化", action: #selector(NSWindow.performMiniaturize(_:)), keyEquivalent: "m")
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
    @objc func openStudy() {
        if setupPage?.step == nil { setupPage = nil }
        showingNotebook = false
        settings = false
        show()
    }
    @objc func openSettings() { setupPage = nil; showingNotebook = false; settings = true; show() }
    private var maskMenuItem: NSMenuItem?
    private var automaticItem: NSMenuItem?
    private var fixedItem: NSMenuItem?
    private var maskLookup: Task<Void, Never>?
    @Published private(set) var masking = false

    func updateIcon() {
        masking = follow.mask != .off
        guard let item else { return }
        let active = tracking || masking
        item.isVisible = menuVisible || active
        automaticItem?.state = follow.mask == .automatic ? .on : .off
        fixedItem?.state = follow.mask.isFixed ? .on : .off
        fixedItem?.title = follow.mask.isFixed ? "重新框选固定区域…" : "框选固定区域…"
        maskMenuItem?.isHidden = !masking
        maskMenuItem?.title = "关闭中文字幕遮挡   \(shortcut(.mask).label)"
        NSApp.dockTile.badgeLabel = active ? "ON" : nil
        item.button?.image = NSImage(systemSymbolName: active ? "captions.bubble.fill" : "captions.bubble", accessibilityDescription: "LineLens")
        item.button?.title = masking ? " 遮中文" : (tracking ? " ON" : "")
        var hints: [String] = []
        if tracking { hints.append("正在跟看字幕 · \(shortcut(.follow).label) 停止") }
        if masking { hints.append("正在遮中文 · \(shortcut(.mask).label) 关闭") }
        item.button?.toolTip = active ? hints.joined(separator: "\n") : "LineLens · \(shortcut(.read).label) 精读"
    }
    private func minimizeStudy() {
        let screen = panel.screen ?? NSScreen.main
        panel.orderOut(nil)
        standbyClosed = false
        updateStandby(on: screen)
        returnToVideo()
    }

    func updateStandby(on screen: NSScreen?) {
        guard !standbyClosed, !follow.isPresented, !reading.isVisible, !panel.isVisible else {
            standby?.orderOut(nil)
            return
        }
        if standby == nil {
            let host = StandbyHost(rootView: StandbyView(state: self))
            let window = NSPanel(contentRect: NSRect(origin: .zero, size: host.fittingSize),
                                 styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
            window.title = "LineLens · 快捷操作"
            window.isReleasedWhenClosed = false
            window.hidesOnDeactivate = false
            window.isMovableByWindowBackground = true
            window.level = .floating
            window.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .ignoresCycle]
            window.isOpaque = false
            window.backgroundColor = .clear
            window.hasShadow = true
            window.contentView = host
            if let bounds = screen?.visibleFrame {
                window.setFrameTopLeftPoint(NSPoint(x: bounds.maxX - window.frame.width - 20, y: bounds.maxY - 24))
            }
            standby = window
        }
        guard let standby else { return }
        // Longer shortcuts can widen the bar while it is hidden in Settings.
        if let bounds = (standby.screen ?? screen)?.visibleFrame, standby.frame.maxX > bounds.maxX {
            standby.setFrameOrigin(NSPoint(x: bounds.maxX - standby.frame.width - 20, y: standby.frame.minY))
        }
        standby.canHide = false
        standby.orderFrontRegardless()
    }

    func hideStandby() {
        standbyClosed = true
        standby?.orderOut(nil)
    }

    private func presentReading() {
        if let app = NSWorkspace.shared.frontmostApplication, app.processIdentifier != getpid() { previousApp = app }
        panel.orderOut(nil)
        let origin = standby?.isVisible == true ? standby?.frame : nil
        let originScreen = standby?.screen
        standby?.orderOut(nil)
        if let origin, let screen = originScreen {
            let bounds = screen.visibleFrame.insetBy(dx: 10, dy: 10)
            let left = min(bounds.maxX - reading.frame.width, max(bounds.minX, origin.midX - reading.frame.width / 2))
            reading.setFrameTopLeftPoint(NSPoint(x: left, y: min(bounds.maxY, origin.maxY)))
        } else if !reading.isVisible {
            let screen = NSScreen.screens.first { $0.frame.contains(NSEvent.mouseLocation) } ?? NSScreen.main
            if let bounds = screen?.visibleFrame {
                reading.setFrameTopLeftPoint(NSPoint(x: bounds.maxX - 396, y: bounds.maxY - 24))
            }
        }
        resizeReading(presenting: true)
        NSApp.activate(ignoringOtherApps: true)
        inReadingPanel = true
        reading.makeKeyAndOrderFront(nil)
        follow.avoidOverlap(with: reading)
        if let origin, !NSWorkspace.shared.accessibilityDisplayShouldReduceMotion,
           let layer = reading.contentView?.layer {
            // Animate the presentation layer only. Content measurement uses the final size.
            let frame = reading.frame
            let dy = (origin.midY - frame.midY) * (layer.isGeometryFlipped ? -1 : 1)
            let offset = CATransform3DMakeTranslation(origin.midX - frame.midX, dy, 0)
            let expand = CABasicAnimation(keyPath: "transform")
            expand.fromValue = CATransform3DScale(offset, origin.width / frame.width, origin.height / frame.height, 1)
            expand.toValue = CATransform3DIdentity
            expand.duration = 0.18
            expand.timingFunction = CAMediaTimingFunction(name: .easeOut)
            layer.add(expand, forKey: "expandReading")
        }
    }
    static func readingHeight(required: CGFloat, available: CGFloat, local: Bool = false) -> CGFloat {
        min(ceil(max(local ? 110 : 260, required)), floor(available * 0.78), 760)
    }
    func resizeReading(required: CGFloat? = nil, presenting: Bool = false) {
        guard let reading, presenting || reading.isVisible, let screen = reading.screen ?? NSScreen.main else { return }
        let bounds = screen.visibleFrame.insetBy(dx: 10, dy: 10)
        let height: CGFloat
        if line.isEmpty && !readingReady {
            height = min(bounds.height, ceil(required ?? 110))
        } else {
            height = required.map { Self.readingHeight(required: $0, available: bounds.height, local: localMode) }
                ?? min(bounds.height, busy ? 154 : 216)
        }
        var frame = reading.frame
        frame.origin.y = max(bounds.minY, min(frame.maxY, bounds.maxY) - height)
        frame.size.height = height
        guard frame != reading.frame else { return }
        reading.setFrame(frame, display: true)
        follow.avoidOverlap(with: reading)
    }
    @objc func show() {
        inReadingPanel = false
        standby?.orderOut(nil)
        reading.orderOut(nil)
        if let app = NSWorkspace.shared.frontmostApplication, app.processIdentifier != getpid() { previousApp = app }
        NSApp.activate(ignoringOtherApps: true)
        if panel.isMiniaturized { panel.deminiaturize(nil) }
        panel.makeKeyAndOrderFront(nil)
        follow.avoidOverlap(with: panel)
    }
    private func returnToVideo() {
        #if !LINELENS_TOOLS
        if let updateWindow, updateWindow.isVisible, !updateWindow.isMiniaturized {
            updateWindow.makeKeyAndOrderFront(nil)
            return
        }
        #endif
        if previousApp?.activate(options: []) != true { NSApp.deactivate() }
    }
    func dismiss() {
        let screen = reading.isVisible ? reading.screen : panel.screen
        if reading.isVisible {
            cancel()
            reading.orderOut(nil)
        }
        panel.orderOut(nil)
        updateStandby(on: screen ?? NSScreen.main)
        returnToVideo()
    }
    func frontPID() -> pid_t? {
        guard let pid = NSWorkspace.shared.frontmostApplication?.processIdentifier, pid != getpid() else {
            notice = "请先点击播放器，再按快捷键。"; show(); return nil
        }
        return pid
    }
    func applicationDidBecomeActive(_ notification: Notification) {
        panel?.level = .floating
        if maiMemo.automatic { maiMemo.retryKeychainAccess() }
        #if !LINELENS_TOOLS
        if updateWindow?.isVisible == true { raiseUpdateWindow() }
        #endif
    }

    func openSetupLink(_ url: URL) {
        panel.level = .normal
        if !NSWorkspace.shared.open(url) { panel.level = .floating }
    }

    func openScreenPermissions() {
        // Let System Settings cover the normally floating main window.
        panel.level = .normal
        guard let url = URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_ScreenCapture"),
              NSWorkspace.shared.open(url) else {
            panel.level = .floating
            screenAccessError = "请打开系统设置 → 隐私与安全性 → 屏幕与系统音频录制，开启 LineLens 后退出并重新打开。"
            if !settings { notice = screenAccessError }
            return
        }
    }

    func revealApplication() {
        panel.level = .normal
        NSWorkspace.shared.activateFileViewerSelecting([Bundle.main.bundleURL])
    }

    private func captureMessage(_ error: Error) -> String {
        let code = error as NSError
        accessDenied = code.domain == SCStreamErrorDomain && code.code == SCStreamError.Code.userDeclined.rawValue
        if accessDenied {
            screenAuthorized = false
            return "请在系统设置的「屏幕与系统音频录制」中开启 LineLens，然后退出并重新打开。"
        }
        return error.localizedDescription
    }
    func checkAccess() async {
        guard !checkingAccess else { return }
        checkingAccess = true
        screenAccessError = ""
        if !settings { notice = "" }
        defer { checkingAccess = false }
        do {
            _ = try await SCShareableContent.excludingDesktopWindows(true, onScreenWindowsOnly: true)
            screenAuthorized = true
            accessDenied = false
            if settings || setupPage?.step == .screen { return }
            notice = "屏幕录制权限已开启，请回到视频窗口按 \(shortcut(.read).label)。"
        } catch {
            screenAccessError = captureMessage(error)
            if !settings { notice = screenAccessError }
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
        setupPage = nil
        picking = false
        if busy { cancel() }
        selected = nil
        notice = ""
        reading.orderOut(nil)
        panel.orderOut(nil)
        follow.start(source, controller: self)
    }
    func maskPermissionDenied() {
        accessDenied = true
        notice = "请允许屏幕录制后重新开启中文字幕遮挡。"
        show()
    }
    @objc func toggleSubtitleMask() {
        if follow.cancelSelection() { return }
        if let maskLookup {
            maskLookup.cancel()
            self.maskLookup = nil
            return
        }
        if masking { follow.setMask(.off); return }
        withMaskTarget { self.follow.startMask($0, controller: self) }
    }
    @objc func useAutomaticMask() {
        withMaskTarget { self.follow.startMask($0, controller: self, automatic: true) }
    }
    @objc func selectMaskRegion() {
        withMaskTarget { self.follow.selectRegion($0, controller: self) }
    }
    private func withMaskTarget(_ action: @escaping (VideoSource) -> Void) {
        maskLookup?.cancel()
        maskLookup = nil
        if let target = follow.maskTarget {
            action(target)
            return
        }
        guard let pid = NSWorkspace.shared.frontmostApplication?.processIdentifier, pid != getpid() else {
            notice = "请先切到播放器或浏览器窗口，再开启遮挡。"
            show()
            return
        }
        maskLookup = Task {
            defer { if !Task.isCancelled { maskLookup = nil } }
            do {
                let windows = try await Reader.sources()
                guard !Task.isCancelled, !masking else { return }
                guard let target = windows.first(where: { $0.pid == pid }) else {
                    throw Issue("找不到视频窗口，请先切到播放器或浏览器。")
                }
                guard follow.maskTarget == nil else { return }
                action(target)
            } catch {
                guard !Task.isCancelled else { return }
                notice = captureMessage(error)
                show()
            }
        }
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
        setupPage = nil
        showingNotebook = false
        settings = false
        line = caption.text
        selected = caption
        readingStill = saveStills ? caption.still : nil
        submit()
        presentReading()
    }
    @Published private(set) var timings: [StudyTiming] = []
    private func beginTiming(_ mode: String) {
        let label = localMode ? mode + " · 本机" : mode + " · " + service.model + (service.fastStudy ? " · low" : "")
        needsRetry = false
        timings.insert(StudyTiming(label: label), at: 0)
        timings = Array(timings.prefix(10))
    }
    private func progress(_ stage: String, _ partial: String?) {
        guard !Task.isCancelled, !timings.isEmpty else { return }
        let waiting = activity?.hasPrefix("模型限流，") == true
        if stage.hasPrefix("模型限流，") {
            if !waiting { timings[0].mark(stage) }
            activity = stage
            return
        }
        if !stage.isEmpty { timings[0].mark(stage) }
        if stage == "发出请求", waiting { activity = "正在请求…" }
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
        PronunciationPlayer.shared.stop()
        if busy {
            progress("已停止", nil)
            needsRetry = true
        }
        requestID = UUID()
        operation?.cancel()
        activity = nil
    }
    func readLine() {
        guard let pid = frontPID() else { return }
        cancel()
        setupPage = nil
        showingNotebook = false
        settings = false
        beginTiming("截图精读")
        activity = "正在识别英文字幕…"
        resetCards()
        answer = ""; notice = ""; line = ""; selected = nil
        presentReading()
        operation = Task {
            do {
                let frame = try await Reader.capture(pid: pid, event: progress)
                let (id, text) = (frame.id, frame.text)
                try Task.checkCancellation()
                accessDenied = false
                line = text
                if !text.isEmpty, id == follow.source?.id {
                    follow.record(text, input: saveStills ? frame.still : nil)
                    if let sentence = follow.latest {
                        line = sentence.text
                        selected = sentence
                    }
                }
                guard !text.isEmpty else { throw Issue("没识别到英文字幕。请确认字幕可见后重试，或直接粘贴台词。") }
                if saveStills { readingStill = selected?.still ?? frame.still.map(CaptionStill.init) }
                await analyze()
            } catch {
                if Task.isCancelled { return }
                progress("取句失败", nil)
                activity = nil; notice = captureMessage(error)
                if accessDenied { show() }
            }
        }
    }
    func submit() {
        cancel()
        resetCards()
        beginTiming("文本精读")
        answer = ""
        notice = ""
        activity = localMode ? "正在准备本地查词…" : "正在分析台词…"
        operation = Task { await analyze() }
    }

    func lookup(_ target: LookupWords.Target) {
        guard LookupWords.tokens(in: line).contains(target), selectedWord != target || needsRetry else { return }
        if sampleStage != .complete { sampleStage = .complete }
        if localMode && !localSentence { beginLocalReading() }
        if !wordMode && (localSentence || busy || !answer.isEmpty) {
            // Keep the actual page, including any streamed sections, across sibling lookups.
            lookupParent = LookupParent(card: card, answer: answer, active: activeTopic, topic: displayedTopic,
                                        entry: currentEntry, needsRetry: busy || needsRetry)
        }
        cancel()
        selectedWord = target
        activeTopic = nil
        notice = ""
        needsRetry = false
        if localMode {
            let dictionary = OfflineDictionary.shared
            card = dictionary.lookup(target, in: line)
            localPhrase = dictionary.phrase(target, in: line, translation: localTranslation)
            answer = card?.topics.first?.meaning ?? ""
            if card == nil { notice = "离线词典未收录「\(target.word)」。" }
            return
        }
        if let saved = cachedWords[target] {
            display(saved, streaming: false)
            return
        }
        beginTiming("指定查词")
        card = nil
        answer = ""
        activity = "正在查「\(target.word)」…"
        operation = Task { await analyze(focus: target.word) }
    }

    private func request(focus: String = "", topic: LearningCard.Topic? = nil) async throws -> String {
        var occurrence: Int?
        var contextTopic = topic
        if let selectedWord {
            occurrence = LookupWords.tokens(in: line).filter {
                $0.range.location <= selectedWord.range.location && $0.word.lowercased() == focus.lowercased()
            }.count
            if let parent = expressionTopic, parent.lookupHits(in: line).contains(where: { $0.target == selectedWord }) {
                contextTopic = parent
            }
        }
        let id = requestID
        let result = try await explain(line, studyContext, service, focus, contextTopic, occurrence) { [weak self] stage, partial in
            guard let self, self.requestID == id else { return }
            self.progress(stage, partial)
        }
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
        if localMode { beginLocalReading(); return }
        if topic == nil {
            answer = ""
            card = nil
            activeTopic = nil
            if sentenceCard == nil { studyContext = preceding.suffix(8).map(\.text).joined(separator: "\n") }
            activity = wordMode ? "正在解析「\(focus)」的词义和用法…" : "正在翻译并分析台词…"
        }
        do {
            if let topic {
                try await loadDetail(topic)
            } else if let selectedWord {
                let result = try await request(focus: focus)
                guard card != nil else { throw Issue("词条缺少详细释义，请重试。") }
                cachedWords[selectedWord] = result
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
