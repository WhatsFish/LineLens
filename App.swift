import SwiftUI
import Carbon
import ScreenCaptureKit

struct RecentLine {
    let date: Date
    let text: String
}

@MainActor final class Controller: NSObject, NSApplicationDelegate, ObservableObject {
    @Published var line = ""
    @Published var context = ""
    @Published var answer = ""
    @Published var notice = ""
    @Published var busy = false
    @Published var tracking = false
    @Published var accessDenied = false
    @Published var shortcutError = ""
    @Published var service = Service.active
    @Published var settings = false
    @Published var onboarding = false
    @Published var menuVisible = UserDefaults.standard.bool(forKey: "showMenu") {
        didSet {
            item?.isVisible = menuVisible || tracking
            UserDefaults.standard.set(menuVisible, forKey: "showMenu")
        }
    }
    private var panel: NSPanel!
    private var item: NSStatusItem!
    private var registered: [EventHotKeyRef] = []
    private var previousApp: NSRunningApplication?
    private var buffer: [RecentLine] = []
    private var trackedID: CGWindowID?
    private var monitor: Task<Void, Never>?
    private var operation: Task<Void, Never>?

    func applicationDidFinishLaunching(_ notification: Notification) {
        onboarding = UserDefaults.standard.string(forKey: "provider") == nil && UserDefaults.standard.dictionary(forKey: "modelCache") == nil && UserDefaults.standard.string(forKey: "model") == nil
        settings = onboarding
        installMenu()
        item = NSStatusBar.system.statusItem(withLength: NSStatusItem.variableLength)
        let menu = NSMenu()
        menu.addItem(withTitle: "打开 LineLens", action: #selector(openStudy), keyEquivalent: "")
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
                case 3: controller.readLine(cursor: CGEvent(source: nil)?.location)
                default: break
                }
            }
            return noErr
        }, 1, &event, nil, nil)
        let shortcuts = [(kVK_ANSI_L, optionKey | cmdKey, "⌥⌘L"),
                         (kVK_ANSI_K, optionKey | cmdKey, "⌥⌘K"),
                         (kVK_ANSI_L, optionKey | cmdKey | shiftKey, "⇧⌥⌘L")]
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
    @objc func openStudy() { settings = false; show() }
    @objc func openSettings() { settings = true; show() }
    func updateIcon() {
        item.isVisible = menuVisible || tracking
        NSApp.dockTile.badgeLabel = tracking ? "ON" : nil
        item.button?.image = NSImage(systemSymbolName: tracking ? "captions.bubble.fill" : "captions.bubble", accessibilityDescription: "LineLens")
        item.button?.title = tracking ? " ON" : ""
        item.button?.toolTip = "LineLens · ⌥⌘L 精读"
    }
    @objc func show() {
        if let app = NSWorkspace.shared.frontmostApplication, app.processIdentifier != getpid() { previousApp = app }
        NSApp.activate(ignoringOtherApps: true)
        if panel.isMiniaturized { panel.deminiaturize(nil) }
        panel.makeKeyAndOrderFront(nil)
    }
    func dismiss() {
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
        do {
            _ = try await SCShareableContent.excludingDesktopWindows(true, onScreenWindowsOnly: true)
            accessDenied = false
            notice = "已能读取可共享窗口，请回到视频窗口按 ⌥⌘L。"
        } catch {
            notice = captureMessage(error)
        }
        if CommandLine.arguments.contains("--check-access") {
            FileHandle.standardOutput.write(Data((notice + "\n").utf8))
        }
    }
    func stop() {
        monitor?.cancel(); monitor = nil
        buffer.removeAll(); trackedID = nil
        tracking = false; updateIcon()
    }
    func toggleTracking() {
        if tracking { stop(); return }
        guard let pid = frontPID() else { return }
        tracking = true; updateIcon()
        monitor = Task {
            do {
                while !Task.isCancelled {
                    guard NSWorkspace.shared.frontmostApplication?.processIdentifier == pid else { stop(); return }
                    let (id, text) = try await Reader.capture(pid: pid, windowID: trackedID)
                    try Task.checkCancellation()
                    trackedID = id
                    buffer.removeAll { Date().timeIntervalSince($0.date) > 18 }
                    if !text.isEmpty && buffer.last?.text != text { buffer.append(RecentLine(date: Date(), text: text)) }
                    try await Task.sleep(for: .milliseconds(900))
                }
            } catch {
                if !Task.isCancelled { stop(); notice = captureMessage(error); show() }
            }
        }
    }
    func cancel() { operation?.cancel(); busy = false }
    func readLine(cursor: CGPoint? = nil) {
        guard let pid = frontPID() else { return }
        cancel()
        settings = false
        busy = true; answer = ""; notice = ""; line = ""; context = ""
        operation = Task {
            do {
                let (id, text) = try await Reader.capture(pid: pid, cursor: cursor)
                try Task.checkCancellation()
                accessDenied = false
                if id == trackedID && cursor == nil {
                    context = buffer.filter { Date().timeIntervalSince($0.date) < 18 && $0.text != text }.suffix(4).map(\.text).joined(separator: "\n")
                }
                stop(); line = text
                guard !text.isEmpty else { throw Issue("没读到英文。把鼠标放在英文字幕上按 ⇧⌥⌘L，或直接粘贴台词。") }
                show(); await analyze()
            } catch {
                if Task.isCancelled { return }
                stop(); busy = false; notice = captureMessage(error); show()
            }
        }
    }
    func submit(focus: String = "") {
        cancel(); operation = Task { await analyze(focus: focus) }
    }
    private func analyze(focus: String = "") async {
        guard !Task.isCancelled else { return }
        if onboarding { settings = true; show(); busy = false; return }
        answer = ""; notice = ""; busy = true
        do {
            let result = try await Tutor.explain(line, context: context, service: service, focus: focus)
            try Task.checkCancellation()
            answer = result
        } catch {
            if Task.isCancelled { return }
            notice = error.localizedDescription
        }
        busy = false
    }
}

@main enum LineLens {
    @MainActor static func main() {
        let app = NSApplication.shared
        let controller = Controller()
        app.delegate = controller
        app.setActivationPolicy(.regular)
        app.run()
    }
}
