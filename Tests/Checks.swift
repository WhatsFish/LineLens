import Foundation

@main enum Checks {
    @MainActor static func main() throws {
        let words = LookupWords.candidates(in: "She's reluctant, but he isn't. Reluctant?")
        precondition(words == ["reluctant"])
        precondition(Reader.englishRow("感觉就像是从瓶底爬出来") == nil)
        precondition(Reader.englishRow("‡ž‡ùAJıðŁÆÎ1†4#ÉJ Doesn't help much.") == "Doesn't help much.")
        precondition(Reader.englishRow("tens ¿of thousands") == "tens of thousands")
        print("PASS caption cleanup and lookup")

        let heading = CGRect(x: 0.07, y: 0.22, width: 0.31, height: 0.03)
        let band = Reader.webBand([(heading, "A conversation about technology")],
                                  title: "(2) A conversation about technology - YouTube")
        precondition(!band.contains(0.76) && !band.contains(0.19) && !band.contains(heading.midY))
        let first = CGRect(x: 0.271, y: 0.318, width: 0.414, height: 0.028)
        let second = CGRect(x: 0.270, y: 0.284, width: 0.202, height: 0.031)
        precondition(band.contains(first.midY) && band.contains(second.midY))
        precondition(Reader.leftAligned(first, second) && Reader.leftAligned(second, first))
        precondition(!Reader.leftAligned(first, second.offsetBy(dx: 0.08, dy: 0)))
        let clock = CGRect(x: 0.11, y: 0.24, width: 0.09, height: 0.02)
        let controls = Reader.webBand([(clock, "5:53 / 30:59")], title: "")
        precondition(!controls.contains(0.13) && controls.contains(0.33))
        print("PASS web player bounds and left-aligned captions")

        let session = FollowSession()
        precondition(session.expanded)
        precondition(CaptionHint.local("Let's call it a day.") == "call it a day")
        precondition(CaptionHint.local("Sleep deprivation.") == "deprivation")
        precondition(CaptionHint.local("She was there.") == nil)
        let stream = #"[{"quote":"call it a day","index":0,"kind":"短"#
        precondition(CaptionHint.streamed(stream, in: "Let's call it a day.") == "call it a day")
        precondition(CaptionHint.streamed(stream, in: "Another sentence") == nil)
        session.record("We decided to call")
        session.record("We decided to call it a day.")
        session.record("We decided to call it a day!")
        precondition(session.lines.count == 1 && session.latest?.text == "We decided to call it a day.")
        precondition(session.latest?.hint == nil)
        session.record("")
        precondition(session.latest == nil && !session.lines[0].pending)
        session.record("I have been waiting for 12 days.")
        session.record("I have been waiting for 13 days.")
        precondition(session.lines.count == 3)
        print("PASS follow history, deduplication and opt-in")

        let json = #"[{"index":0,"kind":"短语","quote":"call it a day","meaning":"收工"},{"index":1,"kind":"词汇","quote":"invented","meaning":"虚构"}]"#
        let points = try StudyPoint.parse(json, captions: session.lines)
        precondition(points.count == 1 && points.first?.kind == .phrase)
        precondition(Tutor.wordPreview(#"{"meaning":"未完成"#, focus: "ink") == nil)
        precondition(Tutor.wordPreview(#"{"meaning":"墨水","form":"/"#, focus: "ink") == "ink\n墨水")
        print("PASS grounded extraction and partial word streaming")

        var api = Service(provider: .custom, address: "http://localhost:11434/v1", model: "sample", chat: true)
        precondition((try? api.url()) != nil)
        for address in ["http://example.com", "https://example.com/?key=test", "https://user@example.com"] {
            api.address = address
            precondition((try? api.url()) == nil)
        }
        api.address = "https://example.com/v1"
        precondition((try? api.url()) != nil)
        api.provider = .magpie
        precondition((try? api.url()) == nil)
        print("PASS API address rules")
    }
}
