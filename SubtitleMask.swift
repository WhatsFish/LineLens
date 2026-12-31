import SwiftUI
import Vision

// Vision and the stored selection use unit coordinates with a bottom-left origin.
enum SubtitleMask: Equatable {
    case off, automatic, fixed(CGRect)

    var isFixed: Bool {
        if case .fixed = self { return true }
        return false
    }

    static let unit = CGRect(x: 0, y: 0, width: 1, height: 1)

    static func selection(from start: CGPoint, to end: CGPoint, size: CGSize) -> CGRect? {
        guard size.width > 0, size.height > 0 else { return nil }
        let rect = CGRect(x: min(start.x, end.x), y: min(start.y, end.y),
                          width: abs(end.x - start.x), height: abs(end.y - start.y))
            .intersection(CGRect(origin: .zero, size: size))
        guard rect.width >= 12, rect.height >= 4 else { return nil }
        return CGRect(x: rect.minX / size.width, y: 1 - rect.maxY / size.height,
                      width: rect.width / size.width, height: rect.height / size.height)
    }

    static func frame(_ box: CGRect, in window: CGRect, desktopTop: CGFloat) -> CGRect {
        CGRect(x: window.minX + box.minX * window.width,
               y: desktopTop - window.maxY + box.minY * window.height,
               width: box.width * window.width, height: box.height * window.height).integral
    }

    static func map(_ box: CGRect, from region: CGRect) -> CGRect {
        CGRect(x: region.minX + box.minX * region.width, y: region.minY + box.minY * region.height,
               width: box.width * region.width, height: box.height * region.height)
    }

    static func nearbyRows(in image: CGImage, english: [CGRect]) throws -> [(CGRect, String)] {
        guard !english.isEmpty else { return [] }
        let bounds = english.reduce(CGRect.null) { $0.union($1.insetBy(dx: 0, dy: -3.5 * $1.height)) }
        let region = CGRect(x: 0, y: bounds.minY, width: 1, height: bounds.height).intersection(unit)
        guard !region.isEmpty else { return [] }
        return try recognize(image, in: region, correction: true)
    }

    private static func recognize(_ image: CGImage, in region: CGRect, correction: Bool) throws -> [(CGRect, String)] {
        let request = VNRecognizeTextRequest()
        request.usesLanguageCorrection = correction
        request.recognitionLanguages = ["zh-Hans", "en-US"]
        request.regionOfInterest = region
        try VNImageRequestHandler(cgImage: image).perform([request])
        return (request.results ?? []).compactMap { row in
            row.topCandidates(1).first.map { (map(row.boundingBox, from: region), $0.string) }
        }
    }

    // Only reuse the search area. Both languages and the mask width must come from this frame.
    static func track(in image: CGImage, near previous: CGRect, web: Bool, title: String) throws -> CGRect? {
        let radius = min(0.22, previous.height * 2.5)
        let region = CGRect(x: 0, y: previous.midY - radius, width: 1, height: 2 * radius).intersection(unit)
        let rows = try recognize(image, in: region, correction: false)
        let english = rows.compactMap { box, raw -> CGRect? in
            guard let text = Reader.englishRow(raw), abs(box.midX - 0.5) < 0.34 else { return nil }
            if web && (Reader.isPageText(text, title: title) || !Reader.contrast(image, box: box)) { return nil }
            return box
        }
        let tolerance = previous.height * 0.45
        let band = (previous.midY - tolerance)...(previous.midY + tolerance)
        guard let box = automaticBox(rows: rows, english: english, band: band),
              abs(box.midX - previous.midX) < 0.09,
              (0.60...1.6).contains(box.height / previous.height) else { return nil }
        return box
    }

    static func automaticBox(rows: [(CGRect, String)], english: [CGRect], band: ClosedRange<CGFloat>) -> CGRect? {
        // Require an adjacent English subtitle. Avoid masking unrelated page text or mixed-language lines.
        var best: (box: CGRect, score: CGFloat)?
        for (box, text) in rows where band.contains(box.midY) && (0.012...0.105).contains(box.height) {
            let han = text.unicodeScalars.filter { (0x3400...0x9fff).contains($0.value) }.count
            guard han > 0, han * 2 >= text.filter(\.isLetter).count, !text.contains(#/[A-Za-z]{3,}\s+[A-Za-z]{2,}/#) else { continue }
            for anchor in english {
                let height = max(anchor.height, box.height)
                let offset = min(abs(anchor.midX - box.midX), abs(anchor.minX - box.minX))
                let distance = abs(box.midY - anchor.midY) / height
                guard offset < 0.095, (0.72...2.5).contains(distance),
                      min(anchor.height, box.height) >= height * 0.42 else { continue }
                var region = box.insetBy(dx: -0.009, dy: -box.height * 0.15).intersection(unit)
                for line in english where line.intersects(region) {
                    let edge = line.midY > box.midY ? line.minY : line.maxY
                    let bottom = line.midY > box.midY ? region.minY : edge
                    let top = line.midY > box.midY ? edge : region.maxY
                    region = CGRect(x: region.minX, y: bottom, width: region.width, height: max(0, top - bottom))
                }
                guard region.height >= box.height * 0.85 else { continue }
                let score = offset * 8 + abs(distance - 1.25)
                if score < (best?.score ?? .infinity) { best = (region, score) }
            }
        }
        return best?.box
    }

    // Downsample just the covered strip, then let the layer scale it up without interpolation.
    static func mosaic(_ image: CGImage, box: CGRect) -> CGImage? {
        let pixels = CGRect(x: box.minX * CGFloat(image.width), y: (1 - box.maxY) * CGFloat(image.height),
                            width: box.width * CGFloat(image.width), height: box.height * CGFloat(image.height)).integral
        guard let crop = image.cropping(to: pixels) else { return nil }
        let block = max(8, min(CGFloat(image.height) * 0.025, pixels.height * 0.55))
        let width = max(1, Int(pixels.width / block)), height = max(1, Int(pixels.height / block))
        guard let context = CGContext(data: nil, width: width, height: height, bitsPerComponent: 8, bytesPerRow: 0,
                                      space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGImageAlphaInfo.noneSkipLast.rawValue) else { return nil }
        context.interpolationQuality = .high
        context.draw(crop, in: CGRect(x: 0, y: 0, width: width, height: height))
        return context.makeImage()
    }
}

@MainActor final class SubtitleOverlay {
    private(set) var panel: NSPanel?

    private var texture: Task<Void, Never>?
    private var expiry: Task<Void, Never>?

    func hide() {
        texture?.cancel()
        texture = nil
        expiry?.cancel()
        expiry = nil
        panel?.orderOut(nil)
        panel?.contentView?.layer?.contents = nil
    }

    static func windowInfo(_ target: CGWindowID) -> [String: Any]? {
        let rows = CGWindowListCopyWindowInfo(.optionIncludingWindow, target) as? [[String: Any]]
        return rows?.first
    }

    static func visibleFrame(_ row: [String: Any]?) -> CGRect? {
        guard let row, row[kCGWindowIsOnscreen as String] as? Bool == true,
              let bounds = row[kCGWindowBounds as String] as? [String: Any] else { return nil }
        return CGRect(dictionaryRepresentation: bounds as CFDictionary)
    }

    private func place(_ tile: CGImage?, box: CGRect, target: CGWindowID, live: CGRect, pinned: Bool = false) {
        guard let top = NSScreen.screens.first?.frame.maxY else { return }
        let rect = SubtitleMask.frame(box, in: live, desktopTop: top)
        if panel == nil {
            let mask = NSPanel(contentRect: rect, styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
            mask.isReleasedWhenClosed = false
            mask.hasShadow = false
            mask.backgroundColor = NSColor(white: 0.12, alpha: 1)
            mask.ignoresMouseEvents = true
            mask.hidesOnDeactivate = false
            mask.level = .normal
            mask.collectionBehavior = [.moveToActiveSpace, .fullScreenAuxiliary, .ignoresCycle]
            mask.animationBehavior = .none
            mask.contentView?.layer = CALayer()
            mask.contentView?.wantsLayer = true
            mask.contentView?.layer?.magnificationFilter = .nearest
            panel = mask
        }
        guard let panel else { return }
        if panel.frame != rect { panel.setFrame(rect, display: false) }
        if let tile {
            CATransaction.begin()
            CATransaction.setDisableActions(true)
            panel.contentView?.layer?.contents = tile
            CATransaction.commit()
        }
        // A click can raise a normal player window above its mask until the next poll.
        // Float only while the player is unobstructed. Keep other apps and dialogs usable.
        let level: NSWindow.Level = pinned && canFloat(above: target, live: live, mask: panel) ? .floating : .normal
        let changed = panel.level != level
        if changed { panel.level = level }
        if level == .floating {
            if changed || !panel.isVisible { panel.orderFrontRegardless() }
        } else {
            panel.order(.above, relativeTo: Int(target))
        }
    }

    private func canFloat(above target: CGWindowID, live: CGRect, mask: NSPanel) -> Bool {
        guard let rows = CGWindowListCopyWindowInfo([.optionOnScreenAboveWindow, .excludeDesktopElements], target) as? [[String: Any]] else { return false }
        return !rows.contains { row in
            guard row[kCGWindowNumber as String] as? Int != mask.windowNumber,
                  row[kCGWindowLayer as String] as? Int == 0,
                  let frame = Self.visibleFrame(row) else { return false }
            return frame.intersects(live)
        }
    }

    func pin(box: CGRect, target: CGWindowID, pid: pid_t, title: String?,
             snapshot: @escaping () async -> CGImage?, invalidated: @escaping () -> Void) {
        hide()
        // Show an opaque backing synchronously. Only the small mosaic survives the single snapshot.
        func refresh(_ overlay: SubtitleOverlay) -> Bool {
            guard let row = Self.windowInfo(target) else {
                overlay.panel?.orderOut(nil)
                // A hidden window drops out of optionIncludingWindow but keeps its ID.
                let windows = CGWindowListCopyWindowInfo(.optionAll, 0) as? [[String: Any]]
                return windows?.contains { $0[kCGWindowNumber as String] as? CGWindowID == target
                    && $0[kCGWindowOwnerPID as String] as? pid_t == pid } == true
            }
            guard row[kCGWindowOwnerPID as String] as? pid_t == pid else { return false }
            guard let live = Self.visibleFrame(row) else {
                overlay.panel?.orderOut(nil)
                return true
            }
            if let title, let current = row[kCGWindowName as String] as? String, current != title { return false }
            let foreground = NSWorkspace.shared.frontmostApplication?.processIdentifier == pid
            overlay.place(nil, box: box, target: target, live: live, pinned: foreground)
            return true
        }
        guard refresh(self) else { invalidated(); return }
        texture = Task { [weak self] in
            guard let image = await snapshot(), !Task.isCancelled,
                  let tile = SubtitleMask.mosaic(image, box: box) else { return }
            self?.panel?.contentView?.layer?.contents = tile
        }
        expiry = Task { [weak self] in
            while !Task.isCancelled {
                let delay = self?.panel?.isVisible == true ? 75 : 250
                do { try await Task.sleep(for: .milliseconds(delay)) } catch { return }
                guard let self, !Task.isCancelled else { return }
                if !refresh(self) {
                    hide()
                    invalidated()
                    return
                }
            }
        }
    }

    func display(_ tile: CGImage, box: CGRect, window: CGRect, target: CGWindowID) {
        guard let live = Self.visibleFrame(Self.windowInfo(target)),
              abs(live.width - window.width) <= max(2, window.width * 0.02),
              abs(live.height - window.height) <= max(2, window.height * 0.02) else { hide(); return }
        place(tile, box: box, target: target, live: live)
        expiry?.cancel()
        // Only a confirmed detection renews the deadline, even if the next OCR stalls.
        let deadline = ContinuousClock.now + .milliseconds(300)
        expiry = Task { [weak self] in
            while !Task.isCancelled {
                let check = min(deadline, ContinuousClock.now + .milliseconds(75))
                do { try await Task.sleep(until: check, clock: .continuous) }
                catch { return }
                guard !Task.isCancelled else { return }
                if ContinuousClock.now >= deadline || Self.visibleFrame(Self.windowInfo(target)) != live {
                    self?.hide()
                    return
                }
            }
        }
    }
}

// A nonactivating panel receives Escape without bringing the study window forward.
@MainActor final class MaskSelection: NSPanel {
    override var canBecomeKey: Bool { true }
    private var completion: ((CGRect?) -> Void)?
    private var start: CGPoint?
    private var check: Task<Void, Never>?
    private let outline = NSView()

    init(target: CGWindowID, frame: CGRect, completion: @escaping (CGRect?) -> Void) {
        self.completion = completion
        let rect = SubtitleMask.frame(SubtitleMask.unit, in: frame, desktopTop: NSScreen.screens.first?.frame.maxY ?? 0)
        super.init(contentRect: rect, styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
        isReleasedWhenClosed = false
        hidesOnDeactivate = false
        isOpaque = false
        backgroundColor = NSColor.black.withAlphaComponent(0.23)
        hasShadow = false
        level = .floating
        collectionBehavior = [.moveToActiveSpace, .fullScreenAuxiliary, .ignoresCycle]
        animationBehavior = .none
        let surface = SelectionSurface()
        contentView = surface
        let hint = NSTextField(labelWithString: "拖动框选中文字幕   ·   Esc 取消")
        hint.textColor = .white
        hint.backgroundColor = NSColor.black.withAlphaComponent(0.75)
        hint.drawsBackground = true
        hint.alignment = .center
        hint.sizeToFit()
        hint.frame = CGRect(x: rect.width / 2 - 120, y: rect.height - 48, width: 240, height: 24)
        surface.addSubview(hint)
        outline.wantsLayer = true
        outline.layer?.borderWidth = 2
        outline.layer?.borderColor = NSColor.systemMint.cgColor
        outline.layer?.backgroundColor = NSColor.systemMint.withAlphaComponent(0.18).cgColor
        surface.addSubview(outline)
        check = Task { [weak self] in
            while !Task.isCancelled {
                do { try await Task.sleep(for: .milliseconds(100)) } catch { return }
                guard let self else { return }
                if SubtitleOverlay.visibleFrame(SubtitleOverlay.windowInfo(target)) != frame {
                    finish(nil)
                    return
                }
            }
        }
    }

    private final class SelectionSurface: NSView {
        override func resetCursorRects() { addCursorRect(bounds, cursor: .crosshair) }
        override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
        override func hitTest(_ point: NSPoint) -> NSView? { self }
    }

    override func sendEvent(_ event: NSEvent) {
        switch event.type {
        case .keyDown where event.keyCode == 53, .rightMouseDown: finish(nil)
        case .leftMouseDown:
            start = event.locationInWindow
            outline.frame = .zero
        case .leftMouseDragged, .leftMouseUp:
            guard let start else { return }
            let point = event.locationInWindow
            let size = frame.size
            let box = SubtitleMask.selection(from: CGPoint(x: start.x, y: size.height - start.y),
                                             to: CGPoint(x: point.x, y: size.height - point.y), size: size)
            outline.frame = box.map { CGRect(x: $0.minX * size.width, y: $0.minY * size.height,
                                              width: $0.width * size.width, height: $0.height * size.height) } ?? .zero
            if event.type == .leftMouseUp, let box { finish(box) }
        default: super.sendEvent(event)
        }
    }

    override func resignKey() { super.resignKey(); finish(nil) }
    func finish(_ box: CGRect?) {
        guard let completion else { return }
        self.completion = nil
        check?.cancel()
        orderOut(nil)
        completion(box)
    }
}
