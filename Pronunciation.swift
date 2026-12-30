import AVFoundation
import SwiftUI

enum Accent: String, CaseIterable {
    case british = "en-GB"
    case american = "en-US"

    var label: String { self == .british ? "英" : "美" }
}

struct PronunciationForm {
    struct Part: Equatable {
        let text: String
        let accent: Accent?
    }
    let parts: [Part]
    var missing: [Accent] {
        Accent.allCases.filter { accent in !parts.contains { $0.accent == accent } }
    }

    init(_ form: String) {
        let text = String(LearningCard.formatted(form).characters)
        let pattern = #/(英|美|\bUK|\bUS|\bBrE|\bAmE)(?:式|音|式发音|式音标|国)?\s*[:：]?\s*(?:\/[^\/\n]+\/|\[[^\]\n]+\])/#.ignoresCase()
        var result: [Part] = []
        var start = text.startIndex
        for match in text.matches(of: pattern) {
            if match.1 == "美", text[..<match.range.lowerBound].hasSuffix("英") { continue }
            let accent: Accent = ["英", "uk", "bre"].contains(match.1.lowercased()) ? .british : .american
            let segment = text[start..<match.range.upperBound].trimmingCharacters(in: .whitespacesAndNewlines)
            result.append(Part(text: segment, accent: accent))
            start = match.range.upperBound
        }
        let tail = text[start...].trimmingCharacters(in: .whitespacesAndNewlines)
        if !tail.isEmpty { result.append(Part(text: tail, accent: nil)) }
        parts = result
    }
}

@MainActor final class PronunciationPlayer: NSObject, ObservableObject, AVSpeechSynthesizerDelegate {
    static let shared = PronunciationPlayer()
    @Published private(set) var active: UUID?
    private var current: AVSpeechUtterance?
    private lazy var synthesizer: AVSpeechSynthesizer = {
        let synth = AVSpeechSynthesizer()
        synth.delegate = self
        return synth
    }()

    func play(_ text: String, voice: AVSpeechSynthesisVoice, id: UUID) {
        stop()
        let utterance = AVSpeechUtterance(string: text)
        utterance.voice = voice
        current = utterance
        active = id
        synthesizer.speak(utterance)
    }

    func stop() {
        guard current != nil else { return }
        current = nil
        active = nil
        synthesizer.stopSpeaking(at: .immediate)
    }

    private nonisolated func finished(_ utterance: AVSpeechUtterance) {
        Task { @MainActor in
            // A cancelled utterance may finish after the next click.
            guard current === utterance else { return }
            current = nil
            active = nil
        }
    }

    nonisolated func speechSynthesizer(_ synthesizer: AVSpeechSynthesizer, didFinish utterance: AVSpeechUtterance) {
        finished(utterance)
    }
    nonisolated func speechSynthesizer(_ synthesizer: AVSpeechSynthesizer, didCancel utterance: AVSpeechUtterance) {
        finished(utterance)
    }
}

struct PronunciationButton: View {
    let text: String
    var accent: Accent = .american
    var showLabel = false
    @ObservedObject private var player = PronunciationPlayer.shared
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @State private var hovering = false
    @State private var id = UUID()

    var body: some View {
        let playing = player.active == id
        let voice = AVSpeechSynthesisVoice(language: accent.rawValue)
        let available = voice?.language == accent.rawValue
        let hint = available ? "播放\(accent.label)式发音" : "请在系统设置中下载\(accent.label)式英语语音"
        Button {
            if let voice { player.play(text, voice: voice, id: id) }
        } label: {
            HStack(spacing: 3) {
                if showLabel { Text(accent.label).font(.caption) }
                Image(systemName: "speaker.wave.2")
                    .symbolEffect(.variableColor.iterative, isActive: playing && !reduceMotion)
            }
            .foregroundStyle(hovering || playing ? Color.accentColor : Color.secondary)
            .frame(minWidth: 22, minHeight: 22).contentShape(Rectangle())
        }
        .buttonStyle(.plain).fixedSize().disabled(!available)
        .overlay { if available { PointingCursor().allowsHitTesting(false) } }
        .onHover { hovering = $0 }
        .help(hint).accessibilityLabel("\(hint) \(text)")
        .onDisappear { if player.active == id { player.stop() } }
    }
}

struct PronunciationRow: View {
    let text: String
    let form: String

    var body: some View {
        let parsed = PronunciationForm(form)
        ViewThatFits(in: .horizontal) {
            HStack(spacing: 8) { content(parsed) }
            VStack(alignment: .leading, spacing: 3) { content(parsed) }
        }
        .foregroundStyle(.secondary)
    }

    @ViewBuilder private func content(_ parsed: PronunciationForm) -> some View {
        let parts = parsed.parts
        let missing = parsed.missing
        ForEach(parts.indices, id: \.self) { index in
            HStack(spacing: 2) {
                Text(parts[index].text).textSelection(.enabled).fixedSize(horizontal: false, vertical: true)
                if let accent = parts[index].accent {
                    PronunciationButton(text: text, accent: accent)
                }
            }
        }
        if !missing.isEmpty {
            HStack(spacing: 10) {
                ForEach(missing, id: \.self) { accent in
                    PronunciationButton(text: text, accent: accent, showLabel: true)
                }
            }
        }
    }
}
