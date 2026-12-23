import SwiftUI

// Render production views with deterministic examples. No screen recording or model calls.
@main enum Screenshots {
    @MainActor static func main() throws {
        let app = NSApplication.shared
        app.appearance = NSAppearance(named: .aqua)
        app.applicationIconImage = NSImage(contentsOfFile: "Icon.png")
        let state = Controller()
        state.service = Service(provider: .custom, address: "", model: "English", chat: true)
        state.line = "We’ve been at this since sunrise. Let’s call it a day."
        state.answer = """
        我们从日出就一直忙到现在。今天就到这儿吧。
        短语｜call it a day
        说话的人觉得今天已经做得够多了，提议收工。这里的 it 指手头的事。
        搭配与用法
        Let’s call it a day.  适合跟同事一起结束当天的工作。
        晚上聚会准备散场时，也可以说 Let’s call it a night.
        """
        let view = StudyView(state: state).frame(width: 520, height: 640).background(Color(nsColor: .windowBackgroundColor))
        let host = NSHostingView(rootView: view)
        let window = NSWindow(contentRect: NSRect(x: 0,y: 0,width: 520,height: 640), styleMask: [.borderless], backing: .buffered, defer: false)
        window.contentView = host
        host.layoutSubtreeIfNeeded()
        guard let bitmap = host.bitmapImageRepForCachingDisplay(in: host.bounds) else { throw Issue("No preview") }
        host.cacheDisplay(in: host.bounds, to: bitmap)
        guard let png = bitmap.representation(using: .png, properties: [:]) else { throw Issue("No PNG") }
        try png.write(to: URL(fileURLWithPath: "docs/assets/study.png"))
        try Data(contentsOf: URL(fileURLWithPath: "Icon.png")).write(to: URL(fileURLWithPath: "docs/assets/icon.png"))
    }
}
