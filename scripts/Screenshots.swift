import SwiftUI

// Offscreen production views. No player, Keychain, screen capture or live service.
@MainActor @main enum Screenshots {
    static func main() async throws {
        let app = NSApplication.shared
        app.appearance = NSAppearance(named: .aqua)
        app.applicationIconImage = NSImage(contentsOfFile: "Icon.png")
        let scene = try StudyScene.load("scene")
        let demo = try StudyScene.load()
        let output = CommandLine.arguments.dropFirst().first
        let destination = URL(fileURLWithPath: output ?? ".build/ui")
        try FileManager.default.createDirectory(at: destination, withIntermediateDirectories: true)
        let folder = URL.temporaryDirectory.appending(path: UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: folder) }
        let state = Controller()
        state.notebook = Notebook(url: folder.appending(path: "preview.sqlite"))
        state.maiMemo = MaiMemoSync(book: state.notebook, defaults: UserDefaults(suiteName: UUID().uuidString)!,
                                   session: URLSession(configuration: .ephemeral), readToken: { _ in "" }, storeToken: { _ in })
        state.service = Service(provider: .magpie, address: Provider.magpie.address, model: "English", chat: false)
        state.line = scene.line
        state.explain = { _, _, _, focus, _, _, _ in
            focus.isEmpty ? scene.answer : ([scene.word] + scene.definition).joined(separator: "\n")
        }
        func finish() async throws {
            let deadline = ContinuousClock.now + .seconds(5)
            while state.busy && ContinuousClock.now < deadline { await Task.yield() }
            guard !state.busy, !state.needsRetry, state.card != nil else { throw Issue("Invalid screenshot response") }
        }
        func render<V: View>(_ name: String, _ width: CGFloat, _ height: CGFloat, _ view: V, dark: Bool = false) throws {
            let content = view.frame(width: width, height: height)
                .background(dark ? Color(red: 0.16, green: 0.19, blue: 0.23) : Color(nsColor: .windowBackgroundColor))
                .environment(\.locale, Locale(identifier: "zh_CN"))
                .environment(\.timeZone, TimeZone(secondsFromGMT: 0)!)
                .environment(\.colorScheme, dark ? .dark : .light)
            let host = NSHostingView(rootView: content)
            let window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: width, height: height),
                                  styleMask: [.borderless], backing: .buffered, defer: false)
            window.appearance = NSAppearance(named: dark ? .darkAqua : .aqua)
            window.contentView = host
            host.layoutSubtreeIfNeeded()
            host.layoutSubtreeIfNeeded()
            guard let bitmap = host.bitmapImageRepForCachingDisplay(in: host.bounds) else { throw Issue("No preview") }
            host.cacheDisplay(in: host.bounds, to: bitmap)
            guard let png = bitmap.representation(using: .png, properties: [:]) else { throw Issue("No PNG") }
            try png.write(to: destination.appending(path: name + ".png"), options: .atomic)
        }
        let home = StudyView(state: state)
        state.localMode = true
        state.setupPage = .welcome
        try render("welcome", 520, 680, home, dark: true)
        try render("welcome-narrow", 465, 540, home)
        func tour(_ name: String, _ page: Controller.SetupPage) throws {
            state.setupPage = page
            try render(name, 520, 680, home)
            try render(name + "-compact", 465, 540, home, dark: true)
        }
        try tour("01-welcome", .welcome)
        try tour("02-model", .tour(.model))
        try tour("02-magpie", .tourConnect(.magpie, ["English", "Local model"]))
        try tour("02-key", .tourConnect(Provider.presets.first { !$0.local }!, []))
        state.localMode = false
        try tour("02-verified", .verified(demo.line, try Controller.sampleLesson().card!))
        state.localMode = true
        try tour("02-local", .tour(.local))
        state.localMode = false
        try tour("03-memo", .tour(.memo))
        let previousSync = state.maiMemo
        let suite = UUID().uuidString
        let connected = UserDefaults(suiteName: suite)!
        defer { connected.removePersistentDomain(forName: suite) }
        connected.set(true, forKey: "maimemo.connected")
        state.maiMemo = MaiMemoSync(book: state.notebook, defaults: connected, session: URLSession(configuration: .ephemeral),
                                   readToken: { _ in "offline-example" }, storeToken: { _ in })
        try tour("03-connected", .tour(.memo))
        state.maiMemo = previousSync
        try tour("04-screen", .tour(.screen))
        state.localMode = true
        try tour("05-manual", .tour(.ready))
        state.screenAuthorized = true
        try tour("05-local", .tour(.ready))
        state.localMode = false
        try tour("02-saved", .tour(.model))
        try tour("04-granted", .tour(.screen))
        try tour("05-ready", .tour(.ready))
        state.screenAuthorized = false
        try tour("05-manual-ai", .tour(.ready))
        state.localMode = true
        state.setupPage = nil
        state.line = ""
        try render("local-home", 465, 540, home)
        state.settings = true
        try render("local-settings", 465, 540, home, dark: true)
        try render("permission-off", 417, 148, ScreenPermissionControls(state: state).padding(12))
        state.screenAuthorized = true
        try render("permission-on", 417, 108, ScreenPermissionControls(state: state).padding(12), dark: true)
        state.screenAuthorized = false
        try render("menu-bar", 417, 58, MenuBarPreference(state: state).padding(12))
        state.settings = false
        do {
            var measured: CGFloat = 0
            let view = StudyView(state: state, compact: true).playbackPanelStyle()
                .onPreferenceChange(ReadingSize.self) { measured = $0 + 32 }
                .environment(\.colorScheme, .dark)
            let host = NSHostingView(rootView: view)
            host.sizingOptions = []
            let window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 376, height: 260),
                                  styleMask: [.borderless], backing: .buffered, defer: false)
            window.contentView = host
            func localPanel(_ name: String) async throws -> CGFloat {
                for _ in 0..<4 {
                    host.layoutSubtreeIfNeeded()
                    try await Task.sleep(for: .milliseconds(30))
                    let height = Controller.readingHeight(required: measured, available: 800, local: true)
                    window.setContentSize(NSSize(width: 376, height: height))
                }
                guard measured > 32, host.bounds.height >= measured else { throw Issue("Invalid local panel height") }
                print(name, host.bounds.height)
                guard let bitmap = host.bitmapImageRepForCachingDisplay(in: host.bounds) else { throw Issue("No panel") }
                host.cacheDisplay(in: host.bounds, to: bitmap)
                guard let png = bitmap.representation(using: .png, properties: [:]) else { throw Issue("No PNG") }
                try png.write(to: destination.appending(path: name + ".png"))
                return host.bounds.height
            }
            state.line = "Good idea. What do you think?"
            state.lookup(LookupWords.tokens(in: state.line)[0])
            state.restoreSentence()
            state.finishTranslation("好主意。你觉得呢？", request: state.translationRequest!)
            let short = try await localPanel("local-sentence-panel")
            state.line = "Maybe we should try a cake assortment from the bakery."
            state.lookup(LookupWords.tokens(in: state.line).first { $0.word == "assortment" }!)
            state.finishTranslation("也许我们可以试试面包店的什锦蛋糕。", request: state.translationRequest!)
            let word = try await localPanel("local-word-panel")
            state.restoreSentence()
            let restored = try await localPanel("local-restored-panel")
            guard short < 150, word > restored, restored >= short else { throw Issue("Local panel did not fit content") }
            state.line = ""
        }
        state.startLocalExample()
        try render("local-first", 465, 540, home)
        state.lookup(LookupWords.tokens(in: state.line).first { $0.word == demo.word }!)
        try render("local-word", 465, 540, home, dark: true)
        state.line = ""
        state.line = scene.line
        let lesson = try Controller.sampleLesson()
        state.setupPage = .sample(lesson)
        try render("offline-loading", 520, 680, home, dark: true)
        lesson.sampleStage = .detail(1, 16)
        try render("offline-stream", 465, 540, home, dark: true)
        lesson.sampleStage = .complete
        try render("offline", 520, 680, home, dark: true)
        lesson.lookup(LookupWords.tokens(in: lesson.line).first { $0.word == demo.word }!)
        try render("offline-word", 465, 540, home, dark: true)
        state.setupPage = .services
        try render("services", 520, 680, home)
        guard let provider = Provider.presets.first else { throw Issue("Missing model catalog") }
        state.setupPage = .connect(provider, [])
        try render("connect", 520, 680, home)
        state.setupPage = .connect(.magpie, ["English"])
        try render("connect-local", 465, 540, home, dark: true)
        state.localMode = false
        state.setupPage = nil
        try render("home", 520, 680, home)
        try render("standby", 400, 60, StandbyView(state: state))
        state.settings = true
        try render("settings", 520, 680, home)
        try render("connections-dark", 520, 680, home, dark: true)
        try render("connections-narrow", 465, 540, home)
        if let kimi = Provider.presets.first(where: { $0.id == "moonshotai-cn" }) {
            let model = Service(provider: kimi, address: kimi.address, model: "kimi-k3.2-flash", chat: true)
            try render("connection-editor", 470, 490, ServiceEditor(state: state, editing: model).padding(24), dark: true)
        }
        state.settings = false
        state.line = ""
        state.notice = "没识别到英文字幕。请确认字幕可见后重试，或直接粘贴台词。"
        try render("reading-empty", 376, 108, StudyView(state: state, compact: true).playbackPanelStyle(), dark: true)
        state.notice = ""
        state.line = scene.line
        state.submit()
        try await finish()
        try render("study", 520, 680, home)
        try render("study-dark", 520, 680, home, dark: true)
        let reading = StudyView(state: state, compact: true).playbackPanelStyle()
        try render("reading", 376, 420, reading, dark: true)
        guard let entry = state.currentEntry, let target = state.expressionTopic?.lookupHits(in: scene.line)
            .first(where: { $0.target.word == scene.word })?.target else { throw Issue("Missing expression") }
        state.lookup(target)
        try await finish()
        try render("word-lookup", 376, 420, reading, dark: true)
        state.restoreSentence()
        try state.notebook.save(entry)
        state.showingNotebook = true
        try render("notebook", 520, 680, home)
        let fixture = URL(fileURLWithPath: "docs/assets/scene.jpg")
        let sampleImage = CGImageSourceCreateImageAtIndex(CGImageSourceCreateWithURL(fixture as CFURL, nil)!, 0, nil)!
        let picture = sampleImage.cropping(to: CGRect(x: 0, y: 0, width: 1280, height: 720))!
        let still = CaptionStill(SceneInput(image: picture, app: "Player", title: "Better Call Saul", browser: false, anchor: nil))
        let preview = Notebook(url: nil)
        let example = NotebookEntry(kind: "短语", expression: "dot the i’s and cross the t’s", meaning: "仔细核对每个细节",
            sentence: "I’m gonna make sure they dot their i’s and cross their t’s.", translation: "我会保证他们不漏掉一丝细节。", sections: [])
        let word = NotebookEntry(kind: "词汇", expression: "dot", meaning: "给字母加点",
            sentence: example.sentence, translation: example.translation, sections: [])
        try preview.save(word, still: still)
        try preview.save(entry)
        try preview.save(example, still: still)
        let timeout = ContinuousClock.now + .seconds(3)
        while preview.data.stills.count < 2 && ContinuousClock.now < timeout { await Task.yield() }
        guard preview.data.stills[example.id] != nil else { throw Issue("Missing still") }
        try render("still-list", 465, 540, NotebookView(book: preview, sync: state.maiMemo), dark: true)
        let previewSync = MaiMemoSync(book: preview, defaults: connected, session: URLSession(configuration: .ephemeral),
                                      readToken: { _ in "" }, storeToken: { _ in })
        try preview.recordMatches([entry.term: entry.expression, word.term: word.expression])
        try render("still-list-light", 520, 680, NotebookView(book: preview, sync: previewSync))
        try render("still-detail", 420, 540, EntryDetail(book: preview, item: example))
        let domain = UUID().uuidString
        let lockedDefaults = UserDefaults(suiteName: domain)!
        defer { lockedDefaults.removePersistentDomain(forName: domain) }
        lockedDefaults.set(true, forKey: "maimemo.connected")
        let locked = MaiMemoSync(book: state.notebook, defaults: lockedDefaults,
                                 session: URLSession(configuration: .ephemeral),
                                 readToken: { _ in throw Issue("locked") }, storeToken: { _ in })
        locked.syncNow()
        let deadline = ContinuousClock.now + .seconds(3)
        while !locked.needsUnlock && ContinuousClock.now < deadline { await Task.yield() }
        guard locked.needsUnlock else { throw Issue("Missing Keychain retry") }
        try render("notebook-retry", 465, 540, NotebookView(book: state.notebook, sync: locked), dark: true)
        locked.setAutomatic(true)
        try render("memo-settings-locked", 424, 272, MaiMemoSettings(sync: locked, book: state.notebook).padding(20))
        let manual = MaiMemoSync(book: state.notebook, defaults: connected, session: URLSession(configuration: .ephemeral),
                                 readToken: { _ in "offline-example" }, storeToken: { _ in })
        try render("memo-settings-ready", 424, 210, MaiMemoSettings(sync: manual, book: state.notebook).padding(20))
        try render("memo-sheet-locked", 424, 202, MaiMemoSettings(sync: locked, book: state.notebook, close: {}).padding(22))
        try render("memo-sheet-ready", 424, 170, MaiMemoSettings(sync: manual, book: state.notebook, close: {}).padding(22))
        try render("memo-sheet-connect", 424, 285, MaiMemoSettings(sync: previousSync, book: state.notebook, close: {}).padding(22))
        state.maiMemo = locked
        try tour("03-locked", .tour(.memo))
        state.setupPage = nil
        state.maiMemo = previousSync
        state.showingNotebook = false
        let rows = scene.history + [[scene.line, scene.phrase, scene.meaning]]
        let captions = try rows.enumerated().map { index, row -> Caption in
            guard row.count == 3 else { throw Issue("Invalid caption") }
            var caption = Caption(text: row[0])
            caption.time.addTimeInterval(Double(index * 5))
            if !row[1].isEmpty {
                caption.points = [StudyPoint(index: 0, kind: .phrase, quote: row[1], meaning: row[2])]
            }
            return caption
        }
        let session = state.follow
        session.preview(captions)
        let follow = FollowView(session: session, book: state.notebook).playbackPanelStyle()
        session.expanded = false
        try render("follow", 360, 170, follow, dark: true)
        session.setMask(.automatic)
        try render("follow-mask", 360, 170, follow, dark: true)
        session.setMask(.fixed(CGRect(x: 0.25, y: 0.1, width: 0.5, height: 0.08)))
        try render("follow-fixed", 360, 170, follow, dark: true)
        session.setMask(.off)
        session.expanded = true
        try render("follow-history", 360, 412, follow, dark: true)
        let pair = HStack(alignment: .top, spacing: 12) {
            follow.frame(width: 360, height: 412)
            reading.frame(width: 376, height: 420)
        }
        try render("follow-study", 748, 420, pair, dark: true)
        session.stop()
        try render("follow-summary", 360, 480, follow, dark: true)
        if output == nil {
            try Data(contentsOf: destination.appending(path: "study.png"))
                .write(to: URL(fileURLWithPath: "docs/assets/study.png"), options: .atomic)
            try Data(contentsOf: URL(fileURLWithPath: "Icon.png"))
                .write(to: URL(fileURLWithPath: "docs/assets/icon.png"), options: .atomic)
        }
    }
}
