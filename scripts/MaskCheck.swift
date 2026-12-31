import AppKit

// Generated frames only. Exercise the production OCR and mosaic paths without a player or screen access.
@main enum MaskCheck {
    @MainActor static func checkYellowCaptions() throws {
        let context = CGContext(data: nil, width: 1600, height: 900, bitsPerComponent: 8, bytesPerRow: 0,
                                space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGImageAlphaInfo.noneSkipLast.rawValue)!
        context.setFillColor(CGColor(gray: 0.08, alpha: 1))
        context.fill(CGRect(x: 0, y: 0, width: 1600, height: 900))
        context.setFillColor(CGColor(red: 0.76, green: 0.15, blue: 0.24, alpha: 1))
        context.fill(CGRect(x: 270, y: 280, width: 920, height: 510))
        NSGraphicsContext.saveGraphicsState()
        defer { NSGraphicsContext.restoreGraphicsState() }
        NSGraphicsContext.current = NSGraphicsContext(cgContext: context, flipped: false)
        let title = "A conversation about technology"
        (title as NSString).draw(at: CGPoint(x: 266, y: 240), withAttributes: [
            .font: NSFont.systemFont(ofSize: 20), .foregroundColor: NSColor.white
        ])
        guard try Reader.subtitle(context.makeImage()!, web: true, title: title).isEmpty else {
            throw Issue("Read the video title as dialogue")
        }
        for (text, y) in [("What really matters when we start a company?", 319), ("创业时最重要的是什么？", 286)] {
            let line = NSAttributedString(string: text, attributes: [
                .font: NSFont.systemFont(ofSize: 26, weight: .medium), .strokeWidth: -5,
                .strokeColor: NSColor.black, .foregroundColor: NSColor(srgbRed: 1, green: 0.75, blue: 0, alpha: 1)
            ])
            line.draw(at: CGPoint(x: 730 - line.size().width / 2, y: CGFloat(y)))
        }
        let result = try Reader.subtitle(context.makeImage()!, web: true, title: title)
        guard result == "What really matters when we start a company?" else {
            throw Issue("Incomplete yellow caption: " + result)
        }
        print("PASS outlined web captions and title-only frame")
    }

    @MainActor static func main() throws {
        let folder = URL(fileURLWithPath: ".build/mask-check")
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        try checkYellowCaptions()
        var sequence: [(CGImage, CGRect, Bool)] = []
        for (name, chinese, above, web) in [("short", "今天就到这吧。", true, false),
                                             ("wider", "我们从日出就一直忙到现在。", true, false),
                                             ("long", "我们从日出就一直忙到现在。", false, false),
                                             ("web", "明天再接着做吧。", true, true),
                                             ("english", "", true, false)] {
            let width = 1280, height = 720
            let context = CGContext(data: nil, width: width, height: height, bitsPerComponent: 8, bytesPerRow: 0,
                                    space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGImageAlphaInfo.noneSkipLast.rawValue)!
            let canvas = CGRect(x: 0, y: 0, width: width, height: height)
            let colors = [CGColor(red: 0.05, green: 0.10, blue: 0.14, alpha: 1),
                          CGColor(red: 0.25, green: 0.38, blue: 0.45, alpha: 1)]
            let gradient = CGGradient(colorsSpace: CGColorSpaceCreateDeviceRGB(), colors: colors as CFArray, locations: nil)!
            context.drawLinearGradient(gradient, start: .zero, end: CGPoint(x: 0, y: height), options: [])
            NSGraphicsContext.saveGraphicsState()
            NSGraphicsContext.current = NSGraphicsContext(cgContext: context, flipped: false)
            func draw(_ text: String, y: CGFloat) -> CGRect {
                let string = NSAttributedString(string: text, attributes: [.font: NSFont.systemFont(ofSize: 34, weight: .medium),
                                                                           .foregroundColor: NSColor.white])
                let point = CGPoint(x: canvas.midX - string.size().width / 2, y: y)
                string.draw(at: point)
                return CGRect(origin: point, size: string.size())
            }
            let english = draw("Let's call it a day.", y: above ? 58 : 112)
            let target = draw(chinese, y: above ? 112 : 58)
            NSGraphicsContext.restoreGraphicsState()
            let frame = context.makeImage()!
            var box: CGRect?
            let start = ContinuousClock.now
            let text = try Reader.subtitle(frame, web: web) { box = $0 }
            FileHandle.standardError.write(Data("\(name) \(text) \(String(describing: box)) \(start.duration(to: .now))\n".utf8))
            func save(_ image: CGImage, suffix: String) throws {
                let bitmap = NSBitmapImageRep(cgImage: image)
                try bitmap.representation(using: .png, properties: [:])!.write(to: folder.appending(path: name + suffix + ".png"))
            }
            try save(frame, suffix: "-before")
            guard text.contains("call") else { throw Issue("Lost English in " + name) }
            if chinese.isEmpty {
                guard box == nil else { throw Issue("Covered English-only frame") }
                for (_, previous, _) in sequence {
                    guard try SubtitleMask.track(in: frame, near: previous, web: false, title: "") == nil else {
                        throw Issue("Stale mask on an English-only frame")
                    }
                }
                continue
            }
            guard let box, let tile = SubtitleMask.mosaic(frame, box: box) else { throw Issue("No mask for " + name) }
            let rect = SubtitleMask.frame(box, in: canvas, desktopTop: canvas.height)
            guard rect.contains(target.insetBy(dx: 6, dy: 8)), !rect.intersects(english.insetBy(dx: 0, dy: 5)) else {
                throw Issue("Unexpected mask bounds for " + name + " " + String(describing: rect) + " target " + String(describing: target))
            }
            sequence.append((frame, box, web))
            if name == "short" {
                _ = NSApplication.shared
                NSApp.setActivationPolicy(.accessory)
                NSApp.activate(ignoringOtherApps: true)
                let window = NSWindow(contentRect: CGRect(x: 80, y: 100, width: 640, height: 360),
                                      styleMask: .borderless, backing: .buffered, defer: false)
                window.animationBehavior = .none
                window.contentView = NSImageView(image: NSImage(cgImage: frame, size: window.frame.size))
                window.orderFrontRegardless()
                defer { window.orderOut(nil) }
                let overlay = SubtitleOverlay()
                let target = CGWindowID(window.windowNumber)
                let expected = CGRect(origin: .zero, size: window.frame.size)
                for x in [80, 150] {
                    window.setFrameOrigin(CGPoint(x: x, y: 100))
                    RunLoop.current.run(until: Date().addingTimeInterval(0.06))
                    overlay.display(tile, box: box, window: expected, target: target)
                    guard let panel = overlay.panel, panel.isVisible, panel.ignoresMouseEvents,
                          abs(panel.frame.midX - window.frame.midX) < 3,
                          abs(panel.frame.midY - (100 + 360 * box.midY)) < 2 else {
                        throw Issue("Mask did not follow the generated window")
                    }
                }
                func wait(_ seconds: TimeInterval) {
                    RunLoop.current.run(until: Date().addingTimeInterval(seconds))
                }
                func confirm() {
                    overlay.display(tile, box: box, window: expected, target: target)
                }
                confirm()
                wait(0.18)
                guard overlay.panel?.isVisible == true else { throw Issue("Short gap exposed subtitles") }
                confirm()
                wait(0.18)
                guard overlay.panel?.isVisible == true else { throw Issue("Old timeout cleared a newer mask") }
                wait(0.17)
                guard overlay.panel?.isVisible == false else { throw Issue("Mask survived the gap deadline") }
                confirm()
                window.setFrameOrigin(CGPoint(x: 210, y: 100))
                wait(0.15)
                guard overlay.panel?.isVisible == false else { throw Issue("Stale mask after moving window") }
                confirm()
                var selected: CGRect?
                let selection = MaskSelection(target: target, frame: SubtitleOverlay.visibleFrame(SubtitleOverlay.windowInfo(target))!) {
                    selected = $0
                }
                selection.makeKeyAndOrderFront(nil)
                func mouse(_ type: NSEvent.EventType, _ x: CGFloat, _ y: CGFloat) {
                    selection.sendEvent(NSEvent.mouseEvent(with: type, location: NSPoint(x: x, y: y), modifierFlags: [],
                                                         timestamp: 0, windowNumber: selection.windowNumber, context: nil,
                                                         eventNumber: 1, clickCount: 1, pressure: 1)!)
                }
                mouse(.leftMouseDown, 480, 90)
                mouse(.leftMouseDragged, 160, 45)
                mouse(.leftMouseUp, 160, 45)
                guard !selection.isVisible, selected == CGRect(x: 0.25, y: 0.125, width: 0.5, height: 0.125) else {
                    throw Issue("Window selection did not match the drag")
                }
                print("PASS drag directly over video and apply on release")
                var cancelled = false
                let retry = MaskSelection(target: target, frame: SubtitleOverlay.visibleFrame(SubtitleOverlay.windowInfo(target))!) {
                    cancelled = $0 == nil
                }
                retry.makeKeyAndOrderFront(nil)
                retry.sendEvent(NSEvent.keyEvent(with: .keyDown, location: .zero, modifierFlags: [], timestamp: 0,
                                                windowNumber: retry.windowNumber, context: nil, characters: "\u{1b}",
                                                charactersIgnoringModifiers: "\u{1b}", isARepeat: false, keyCode: 53)!)
                guard cancelled, !retry.isVisible else { throw Issue("Escape did not cancel selection") }
                print("PASS Escape cancels the selection")
                var snapshots = 0
                var invalidated = false
                overlay.pin(box: box, target: target, pid: getpid(), title: nil, snapshot: {
                    snapshots += 1
                    return frame
                }, invalidated: { invalidated = true })
                wait(0.35)
                guard overlay.panel?.isVisible == true else { throw Issue("Manual mask expired") }
                window.setFrame(CGRect(x: 150, y: 80, width: 800, height: 450), display: true)
                wait(0.18)
                guard let pinned = overlay.panel, abs(pinned.frame.midX - window.frame.midX) < 3,
                      abs(pinned.frame.width - box.width * 800) < 3, snapshots == 1, !invalidated else {
                    throw Issue("Fixed region did not scale with the window")
                }
                // Raising a normal player used to put it above the mask for one poll.
                guard pinned.level == .floating else { throw Issue("Foreground mask is not pinned") }
                for _ in 0..<12 {
                    window.makeKeyAndOrderFront(nil)
                    wait(0.01)
                    let above = CGWindowListCopyWindowInfo(.optionOnScreenAboveWindow, target) as? [[String: Any]]
                    guard above?.contains(where: { $0[kCGWindowNumber as String] as? Int == pinned.windowNumber }) == true else {
                        throw Issue("Player covered the fixed mask")
                    }
                }
                let dialog = NSWindow(contentRect: window.frame, styleMask: [.titled], backing: .buffered, defer: false)
                dialog.makeKeyAndOrderFront(nil)
                wait(0.2)
                guard pinned.level == .normal else { throw Issue("Mask covered the dialog") }
                dialog.orderOut(nil)
                window.makeKeyAndOrderFront(nil)
                wait(0.2)
                guard pinned.level == .floating else { throw Issue("Mask did not return to foreground") }
                print("PASS 12 player raises, dialog and foreground restoration")
                window.orderOut(nil)
                wait(0.18)
                guard !pinned.isVisible else { throw Issue("Fixed region survived hidden window") }
                window.orderFrontRegardless()
                wait(0.35)
                guard pinned.isVisible, snapshots == 1 else { throw Issue("Fixed region failed to restore") }
                overlay.hide()
                print("PASS single snapshot, fixed region scaling, hide and restore")
                print("PASS short gap, renewal, expiry, movement and manual mask lifetime")
                window.orderOut(nil)
                RunLoop.current.run(until: Date().addingTimeInterval(0.06))
                overlay.display(tile, box: box, window: expected, target: target)
                guard overlay.panel?.isVisible == false else { throw Issue("Mask survived hidden window") }
                print("PASS live AppKit test window, move, click-through flag and hide")
            }
            context.interpolationQuality = .none
            context.draw(tile, in: rect)
            try save(context.makeImage()!, suffix: "-after")
        }
        guard try SubtitleMask.track(in: sequence[2].0, near: sequence[0].1, web: false, title: "") == nil else {
            throw Issue("A reversed subtitle pair should require fresh positioning")
        }
        var full: [Duration] = [], tracked: [Duration] = []
        for _ in 0..<4 {
            for index in sequence.indices {
                let (frame, expected, web) = sequence[index]
                // Alternate short and long captions in the same position.
                let previous = index < 2 ? sequence[1 - index].1 : expected
                let start = ContinuousClock.now
                var original: CGRect?
                _ = try Reader.subtitle(frame, web: web) { original = $0 }
                let middle = ContinuousClock.now
                let box = try SubtitleMask.track(in: frame, near: previous, web: web, title: "")
                tracked.append(middle.duration(to: .now))
                full.append(start.duration(to: middle))
                guard original != nil, let box, abs(box.width - expected.width) < 0.025,
                      abs(box.midY - expected.midY) < 0.01 else {
                    throw Issue("Tracking mismatch on frame \(index): \(String(describing: box)), expected \(expected)")
                }
            }
        }
        func median(_ samples: [Duration]) -> Duration {
            let sorted = samples.sorted()
            return (sorted[(sorted.count - 1) / 2] + sorted[sorted.count / 2]) / 2
        }
        print("PASS width changes and English protection. OCR only, \(full.count) pairs, median full \(median(full)), tracked \(median(tracked))")
    }
}
