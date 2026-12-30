import SwiftUI
import Vision

// Vision and the stored selection use unit coordinates with a bottom-left origin.
enum SubtitleMask: Equatable {
    case off, automatic, fixed(CGRect)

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

    static func locate(in image: CGImage, english: [CGRect], band: ClosedRange<CGFloat>) throws -> CGRect? {
        guard !english.isEmpty else { return nil }
        let bounds = english.reduce(CGRect.null) { $0.union($1.insetBy(dx: 0, dy: -3.5 * $1.height)) }
        let region = CGRect(x: 0, y: bounds.minY, width: 1, height: bounds.height).intersection(unit)
        guard !region.isEmpty else { return nil }
        let rows = try recognize(image, in: region, correction: true)
        return automaticBox(rows: rows, english: english, band: band)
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

    private var expiry: Task<Void, Never>?

    func hide() {
        expiry?.cancel()
        expiry = nil
        panel?.orderOut(nil)
        panel?.contentView?.layer?.contents = nil
    }

    private static func visibleFrame(_ target: CGWindowID) -> CGRect? {
        guard let rows = CGWindowListCopyWindowInfo(.optionIncludingWindow, target) as? [[String: Any]],
              let row = rows.first, row[kCGWindowIsOnscreen as String] as? Bool == true,
              let bounds = row[kCGWindowBounds as String] as? [String: Any] else { return nil }
        return CGRect(dictionaryRepresentation: bounds as CFDictionary)
    }

    func display(_ tile: CGImage, box: CGRect, window: CGRect, target: CGWindowID, automatic: Bool) {
        // OCR may finish after the window moves, closes or leaves this Space.
        guard let top = NSScreen.screens.first?.frame.maxY, let live = Self.visibleFrame(target),
              abs(live.width - window.width) <= max(2, window.width * 0.02),
              abs(live.height - window.height) <= max(2, window.height * 0.02) else { hide(); return }
        let rect = SubtitleMask.frame(box, in: live, desktopTop: top)
        if panel == nil {
            let mask = NSPanel(contentRect: rect, styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
            mask.isReleasedWhenClosed = false
            mask.hasShadow = false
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
        panel.setFrame(rect, display: false)
        CATransaction.begin()
        CATransaction.setDisableActions(true)
        panel.contentView?.layer?.contents = tile
        CATransaction.commit()
        panel.order(.above, relativeTo: Int(target))
        expiry?.cancel()
        expiry = nil
        guard automatic else { return }
        // Only a confirmed detection renews the deadline, even if the next OCR stalls.
        let deadline = ContinuousClock.now + .milliseconds(300)
        expiry = Task { [weak self] in
            while !Task.isCancelled {
                let check = min(deadline, ContinuousClock.now + .milliseconds(75))
                do { try await Task.sleep(until: check, clock: .continuous) }
                catch { return }
                guard !Task.isCancelled else { return }
                if ContinuousClock.now >= deadline || Self.visibleFrame(target) != live {
                    self?.hide()
                    return
                }
            }
        }
    }
}

struct MaskSelection: View {
    @ObservedObject var session: FollowSession
    @State private var selection: CGRect?
    @Environment(\.dismiss) private var dismiss

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text("拖动框选中文字幕区域").font(.headline)
            if let image = session.maskPreview {
                Image(decorative: image, scale: 1).resizable().aspectRatio(contentMode: .fit)
                    .overlay {
                        GeometryReader { geo in
                            ZStack(alignment: .topLeading) {
                                Color.clear
                                if let box = selection {
                                    Rectangle().fill(Color.mint.opacity(0.25)).border(.mint, width: 2)
                                        .frame(width: box.width * geo.size.width, height: box.height * geo.size.height)
                                        .offset(x: box.minX * geo.size.width, y: (1 - box.maxY) * geo.size.height)
                                }
                            }.contentShape(Rectangle()).gesture(DragGesture(minimumDistance: 1).onChanged { drag in
                                selection = SubtitleMask.selection(from: drag.startLocation, to: drag.location, size: geo.size)
                            })
                        }
                    }.frame(maxWidth: 540, maxHeight: 340)
            } else { ProgressView("等待视频画面…").frame(width: 340, height: 150) }
            HStack {
                Button("取消") { dismiss() }.keyboardShortcut(.cancelAction)
                Spacer()
                Button("应用马赛克") {
                    if let selection { session.setMask(.fixed(selection)) }
                    dismiss()
                }.disabled(selection == nil || session.maskPreview == nil).buttonStyle(.borderedProminent)
            }
        }.padding(16).frame(width: 572)
    }
}
