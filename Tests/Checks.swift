import Foundation
import ImageIO
import CoreGraphics

@main enum Checks {
    @MainActor static func main() async throws {
        checkSubtitleMask()
        let form = PronunciationForm("**英** /ˌluːkˈwɔːm/ 美 /ˌluːkˈwɔːrm/ adj. 形容词")
        precondition(form.parts.map(\.accent) == [.british, .american, nil])
        precondition(form.parts.last?.text == "adj. 形容词" && form.missing.isEmpty)
        precondition(PronunciationForm("US [red] UK [red]").parts.map(\.accent) == [.american, .british])
        precondition(PronunciationForm("美式：/red/").missing == [.british])
        precondition(PronunciationForm("英美 /red/").missing == Accent.allCases)
        precondition(PronunciationForm("").missing == Accent.allCases)
        print("PASS pronunciation labels, phonetics, missing accents and legacy forms")
        let markdown = """
        你把自己的需求放在首位。
        搭配｜**put your needs first**｜把你的需求放在首位
        **一句话记住**｜**put A first** 就是优先考虑 A。
        关键结构｜原句中的**’ve put**是现在完成时。
        相似表达｜**put your needs before others’** 和 **put your needs first**
        """
        let expected = ["put A first 就是优先考虑 A。", "原句中的’ve put是现在完成时。", "put your needs before others’ 和 put your needs first"]
        for streaming in [true, false] {
            let card = LearningCard.parse(markdown + "\n", source: "You've put your needs first.", streaming: streaming)
            precondition(card?.topics.first?.expression == "put your needs first")
            let rows = card?.sections.flatMap(\.rows).map(LearningCard.formatted) ?? []
            precondition(rows.map { String($0.characters) } == expected)
            let bold = rows.flatMap { row in
                row.runs.filter { $0.inlinePresentationIntent?.contains(.stronglyEmphasized) == true }
                    .map { String(row[$0.range].characters) }
            }
            precondition(bold == ["put A first", "’ve put", "put your needs before others’", "put your needs first"])
        }
        let multiline = LearningCard.formatted("**first**  *second*\n`**literal**`")
        precondition(String(multiline.characters) == "first  second\n**literal**")
        print("PASS inline Markdown, mixed Chinese and English, streaming and preserved whitespace")
        let words = LookupWords.candidates(in: "She's reluctant, but he isn't. Reluctant?")
        precondition(words == ["reluctant"])
        precondition(Reader.englishRow("感觉就像是从瓶底爬出来") == nil)
        precondition(Reader.englishRow("‡ž‡ùAJıðŁÆÎ1†4#ÉJ Doesn't help much.") == "Doesn't help much.")
        precondition(Reader.englishRow("tens ¿of thousands") == "tens of thousands")
        for code in ["TIN6-518)", "TR6-518)", "RTS-94", "TING -51N", "TIG - 51N", "RTS -944", "ABC–123"] {
            precondition(Reader.englishRow(code) == nil)
        }
        for dialogue in ["No!", "Call 911!", "We're on I-95.", "The plate is RTS-94.", "I'M 25."] {
            precondition(Reader.englishRow(dialogue) == dialogue)
        }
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
        let mixed = Reader.webBand([(heading, "Sample Talk A * ™")], title: "Sample Talk 双语演讲 - YouTube")
        precondition(!mixed.contains(heading.midY) && mixed.contains(first.midY))
        precondition(Reader.isPageText("12,345JE 2025#0101", title: ""))
        precondition(!Reader.isPageText("Please call 1234567.", title: ""))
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
        print("PASS follow history, deduplication and local-only recording")

        let rolling = FollowSession()
        rolling.record("factors, right? Whether it be chat or co-work or autopilot, it gives")
        let utteranceID = rolling.latest?.id
        rolling.record("co-work or autopilot, it gives you all the models, whether it be OpenAI,")
        rolling.record("the models, whether it be OpenAI, • Claude, or us.")
        precondition(rolling.latest?.id == utteranceID)
        rolling.record("Claude, or us. * >> Right.")
        rolling.record(">> Right. *>> And")
        rolling.record(">> Right. *>> And")
        rolling.record(">> And that's it.")
        precondition(rolling.lines.map(\.text) == ["factors, right?",
            "Whether it be chat or co-work or autopilot, it gives you all the models, whether it be OpenAI, Claude, or us.",
            "Right.", "And that's it."])
        let movie = FollowSession()
        let start = Date()
        movie.record("I called Dr. Smith", at: start)
        movie.record("", at: start.addingTimeInterval(0.4))
        movie.record("about the 3.5 million dollars. Did he reply?", at: start.addingTimeInterval(1))
        movie.record("Not yet", at: start.addingTimeInterval(2))
        movie.record("another scene", at: start.addingTimeInterval(8))
        precondition(movie.lines.map(\.text) == ["I called Dr. Smith about the 3.5 million dollars.",
            "Did he reply?", "Not yet", "another scene"])
        let delayed = FollowSession()
        delayed.record("I finally got home")
        delayed.record("got home. Then I called Dr.")
        delayed.record("Smith for help.")
        precondition(delayed.lines.map(\.text) == ["I finally got home.", "Then I called Dr. Smith for help."])
        print("PASS rolling caption overlap, speaker changes and movie sentence boundaries")

        let json = #"[{"index":0,"kind":"短语","quote":"call it a day","meaning":"收工"},{"index":1,"kind":"词汇","quote":"invented","meaning":"虚构"}]"#
        let points = try StudyPoint.parse(json, captions: session.lines)
        precondition(points.count == 1 && points.first?.kind == .phrase)
        precondition(Tutor.wordPreview(#"{"meaning":"未完成"#, focus: "ink") == nil)
        precondition(Tutor.wordPreview(#"{"meaning":"墨水","form":"/"#, focus: "ink") == "ink\n墨水")
        print("PASS grounded extraction and partial word streaming")

        let source = "They reached an amicable settlement."
        let structured = """
        他们友好地达成和解。
        词汇｜amicable｜友好的
        搭配｜amicable settlement｜友好和解
        词汇｜amicable｜和睦的
        词汇｜invented｜虚构的
        本句用法｜修饰 settlement。
        常见搭配｜amicable agreement 友好协议
        常见搭配｜amicable divorce 和平离婚
        例句｜They parted amicably. 他们友好地分手了。
        """
        let full = LearningCard.parse(structured, source: source, streaming: false)
        precondition(full?.topics.map(\.expression) == ["amicable", "amicable settlement"])
        precondition(full?.sections.map(\.title) == ["本句用法", "常见搭配", "例句"])
        precondition(full?.sections[1].rows.count == 2)
        let streamed = LearningCard.parse(structured, source: source, streaming: true)
        precondition(streamed?.sections.count == 2)
        precondition(LearningCard.parse("翻译\n词汇｜amicable｜友", source: source, streaming: true)?.topics.isEmpty == true)
        precondition(LearningCard.parse("普通文字", source: source, streaming: false) == nil)
        let wrong = "翻译\n词汇｜able｜能\n词汇｜amicable｜友好\n本句用法｜错误匹配"
        precondition(LearningCard.parse(wrong, source: source, streaming: false) == nil)
        let lookup = LearningCard.parse("amicable\n友好的", source: source, streaming: true, word: true)
        precondition(lookup?.translation.isEmpty == true && lookup?.topics.first?.meaning == "友好的")
        print("PASS overlapping topics, streaming boundaries, language fallback and word mode")

        let coffee = "I am asking you to take a few ounces of lukewarm coffee"
        let multiple = """
        我请你取几盎司微温的咖啡。
        词汇｜lukewarm｜微温的
        词汇｜ounces｜盎司
        搭配｜take a few ounces｜取几盎司
        搭配｜lukewarm coffee｜微温的咖啡
        句式｜asking you to take｜请你拿
        本句用法｜修饰 coffee。
        词形变化｜形容词
        派生词｜lukewarmness
        词源｜luke + warm
        近义词辨析｜warm 温暖的
        一句话记住｜只有一点温度。
        """
        let coffeeCard = LearningCard.parse(multiple, source: coffee, streaming: false)
        precondition(coffeeCard?.topics.map(\.expression) == ["lukewarm", "a few ounces of", "I am asking you to", "lukewarm coffee"])
        precondition(coffeeCard?.sections.count == 6)
        let minimal = "译文\n词汇｜lukewarm｜微温的\n本句用法｜形容咖啡。"
        let rescued = LearningCard.parse(minimal, source: coffee, streaming: false)
        precondition(rescued?.topics.map(\.kind) == ["词汇", "搭配", "句式"])
        let entry = LearningCard.parse("lukewarm\n微温的\n本句用法\n修饰 coffee", source: coffee, streaming: false, word: true)
        precondition(entry?.topics.count == 1)
        let badForm = LearningCard.parse("lukewarm\n微温的\nadj.\n词形变化\n不可数，无复数", source: coffee, streaming: false, word: true)
        precondition(badForm?.sections.map(\.title) == ["音标与词性"])
        let idiom = LearningCard.parse("她退缩了。\n短语｜got cold feet｜临阵退缩\n词汇｜cold｜冷\n本句用法｜失去勇气", source: "She got cold feet.", streaming: false)
        precondition(idiom?.topics.count == 1)
        print("PASS measurement and request coverage, vocabulary sections, idioms and focused lookup")

        let report = "to a shots-fired call in some west side rattrap."
        let redundant = """
        去西区一处破屋处理枪击报警。
        词汇｜rattrap｜破屋
        搭配｜to a shots-fired call｜前往枪击报警现场
        搭配｜west side rattrap｜西区的破屋
        搭配｜shots-fired call｜枪击报警
        本句用法｜这里形容住所破旧。
        """
        let reduced = LearningCard.parse(redundant, source: report, streaming: false)
        precondition(reduced?.topics.map(\.expression) == ["rattrap", "shots-fired call"])
        let leads = "线索\n词汇｜leads｜线索\n词汇｜chased｜追查\n搭配｜chased a few leads｜追查线索\n短语｜shook up｜盘问\n短语｜the usual suspects｜惯常嫌疑人\n本句用法｜侦查线索"
        let police = LearningCard.parse(leads, source: "We chased a few leads, shook up the usual suspects --", streaming: false)
        precondition(police?.topics.map(\.expression) == ["leads", "chased a few leads", "shook up", "the usual suspects"])
        let partial = "译文\n搭配｜usual suspects｜常见嫌疑人\n搭配｜chased a few leads｜追查线索\n本句用法｜侦查"
        let recovered = LearningCard.parse(partial, source: "We chased a few leads, shook up the usual suspects --", streaming: false)
        precondition(recovered?.topics.contains { $0.expression == "shook up" } == true)
        let mislabeled = "译文\n搭配｜a few ounces of｜几盎司\n搭配｜lukewarm｜微温的\n本句用法｜lukewarm｜修饰 coffee"
        let corrected = LearningCard.parse(mislabeled, source: coffee, streaming: false)
        precondition(corrected?.topics.first?.expression == "lukewarm" && corrected?.topics.first?.kind == "词汇")
        precondition(Controller.readingHeight(required: 489.3, available: 830) == 490)
        precondition(Controller.readingHeight(required: 1300, available: 800) == 624)
        precondition(Controller.readingHeight(required: 124.5, available: 830, local: true) == 125)
        precondition(Controller.readingHeight(required: 124.5, available: 830) == 260)
        print("PASS redundant modifiers and bounded reading height")

        let copySource = "My assistant needs to make a copy."
        let paragraph = """
        我的助理需要复印一份。
        搭配｜make a copy｜复印一份
        词汇｜assistant｜助理
        搭配｜make a copy｜表示复制文件。本句常用结构为 make a copy of，常见口语变体有 get a copy made。例句：Could you make a copy? 一句话记住：复印一份。
        """
        for response in [paragraph, paragraph.replacingOccurrences(of: "｜", with: "  ")] {
            let recovered = LearningCard.parse(response, source: copySource, streaming: false)
            precondition(recovered?.topics.map(\.label) == ["make a copy", "assistant"])
            precondition(recovered?.sections.map(\.title) == ["本句用法", "关键结构", "常见变体", "例句", "一句话记住"])
            let partial = LearningCard.parse(response, source: copySource, streaming: true)
            precondition(partial?.topics.count == 2 && partial?.sections.isEmpty == true)
        }
        let consult = "It's a person who consults on logistics."
        let combined = "提供咨询。\n搭配｜consults on logistics｜提供物流咨询\n本句用法｜就物流提供建议。例句：He consults on finance."
        let split = LearningCard.parse(combined, source: consult, streaming: false)
        precondition(split?.topics.map(\.label) == ["consult on", "logistics"])
        precondition(split?.topics.first?.expression == "consults on" && split?.sections.count == 2)
        let interestsSource = "You had the best interests of the firm in mind."
        let interestsReply = "你当时是为律所着想。\n搭配｜had the best interests of the firm in mind｜为律所着想\n词汇｜firm｜律所\n本句用法｜这里指为律所着想。\n"
        for streaming in [true, false] {
            let result = LearningCard.parse(interestsReply, source: interestsSource, streaming: streaming)
            precondition(result?.topics.map(\.label) == ["have … in mind", "best interests", "firm"])
            precondition(result?.topics.first?.expression == "had the best interests of the firm in mind")
            precondition(result?.topics.first?.bookmarkExpression == "have … in mind")
        }
        let team = LearningCard.parse("她为团队着想。\n搭配｜the best interests of the team｜团队的最大利益\n句式｜has the best interests of the team in mind｜为团队着想", source: "She has the best interests of the team in mind.", streaming: false)
        precondition(team?.topics.map(\.label) == ["best interests", "have … in mind"])
        try checkReusablePhrases()
        let alreadySplit = "不擅长后勤。\n短语｜not long on｜不擅长\n词汇｜logistics｜后勤\n本句用法｜不擅长安排后勤。"
        let intact = LearningCard.parse(alreadySplit, source: "I'm not long on logistics.", streaming: false)
        precondition(intact?.topics.map(\.label) == ["not long on", "logistics"])
        precondition(intact?.topics.last?.meaning == "后勤")
        print("PASS paragraph recovery, phrase boundaries and independent topic selection")

        try await checkMissingDetail()
        try await checkConnections()
        try await checkFirstRun()
        try await checkInlineLookup()
        try checkNotebook()
        try await checkCaptionStills()
        try await checkMaiMemoMatches()
        try await checkMaiMemo()

        let audit = "One thing I know about Germans is they love a good audit."
        precondition(LearningCard.objectHint(in: audit) == "audit")
        precondition(LearningCard.objectHint(in: "They enjoy a good debate.") == "debate")
        precondition(LearningCard.objectHint(in: "I love a good cup of coffee.") == nil)
        let reply = "他们喜欢查账。\n词汇｜audit｜查账\n搭配｜love a good audit｜喜欢查账\n搭配｜a good audit｜一次审计\n语境｜One thing I know about Germans｜我知道的一点\n本句用法｜查账。"
        let ranked = LearningCard.parse(reply, source: audit, streaming: false)
        precondition(ranked?.topics.map(\.label) == ["audit"])
        print("PASS vocabulary over transparent preference constructions")

        try checkStudyStreaming()
        var window = KimiWindow()
        let windowStart = ContinuousClock.now
        window.throttle(at: windowStart)
        precondition(window.reserve(background: true, at: windowStart) == nil)
        precondition(window.reserve(background: true, at: windowStart + .seconds(1)) == nil)
        precondition(window.reserve(background: true, at: windowStart + .seconds(7)) == windowStart + .seconds(60))
        precondition(window.reserve(background: false, at: windowStart + .seconds(7)) == nil)
        precondition(window.reserve(background: false, at: windowStart + .seconds(8)) == windowStart + .seconds(60))
        precondition(window.reserve(background: true, at: windowStart + .seconds(60)) == windowStart + .seconds(61))
        precondition(window.reserve(background: true, at: windowStart + .seconds(61)) == nil)
        let scheduler = StudyScheduler()
        let waiting = Task {
            try await scheduler.run(account: "test", kimi: true, background: false, event: { stage, _ in
                if stage.contains("53 秒后自动继续") { withUnsafeCurrentTask { $0?.cancel() } }
            }) {
                throw ModelLimit(reason: "test", retryAfter: 53)
            }
        }
        do {
            _ = try await waiting.value
            preconditionFailure("Expected cancellation")
        } catch is CancellationError {}
        print("PASS Kimi rolling budget, manual reservation and cooldown cancellation")
        let presets = Provider.presets
        let ids = Set(presets.map(\.id))
        precondition(ids.count == presets.count && ids.isSuperset(of: ["openai", "deepseek", "xiaomi", "alibaba-cn", "moonshotai-cn", "ollama", "lm-studio"]))
        for provider in presets {
            var preset = Service.load(provider)
            precondition((try? preset.url()) != nil)
            if provider.requiresKey {
                precondition(!provider.models.isEmpty && provider.dashboard?.scheme == "https")
                precondition(provider.preferred(in: provider.models.reversed()) == provider.models.first)
                precondition(provider.preferred(in: ["unlisted"]) == nil)
            }
            preset.address = "https://example.com/v1"
            precondition((try? preset.url()) == nil)
        }
        precondition(Service.textModels(["text-embedding-3", "image-only", "tts-1", "model-a", "model-a", "qwen-vl-ocr"]) == ["model-a"])
        let sample = "I like lukewarm coffee."
        precondition((try? Tutor.validatedSample("OK", source: sample)) == nil)
        let valid = try Tutor.validatedSample("我喜欢温咖啡。\n词汇｜lukewarm｜微温的\n本句用法｜咖啡略带温度。", source: sample)
        precondition(valid.topics.first?.label == "lukewarm")
        print("PASS shared presets, text filtering, preference order and actual study validation")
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

    private static func checkReusablePhrases() throws {
        let sentence = "We need to get ABC back on its feet."
        let quote = "get ABC back on its feet"
        let heading = "get something back on its feet"
        let reply = "我们得重振 ABC。\n短语｜\(quote)｜让 ABC 恢复元气\n本句用法｜\(quote) 指重振这家公司。\n"
        for streaming in [true, false] {
            let card = LearningCard.parse(reply, source: sentence, streaming: streaming)
            let topic = card?.topics.first
            precondition(topic?.expression == quote && topic?.label == heading && topic?.bookmarkExpression == heading)
            precondition(topic?.meaning == "让……恢复元气")
            precondition(card?.translation == "我们得重振 ABC。" && card?.sections.first?.rows.first?.contains(quote) == true)
        }
        let personal = LearningCard.Topic(kind: "搭配", expression: "got Ben back on his feet", meaning: "帮 Ben 重新振作")
        precondition(personal.label == "get someone back on their feet")
        for (quote, pattern) in [("get back on its feet", "get something back on its feet"),
                                 ("got right back on his feet", "get someone back on their feet"),
                                 ("got cold feet", "get something feet"), ("call it a day", "call something a day"),
                                 ("make a copy", "make something copy")] {
            let plain = LearningCard.Topic(kind: "短语", expression: quote, meaning: "简释", pattern: pattern)
            precondition(plain.label == quote)
        }
        let source = "They took Ben for granted."
        let answer = "他们把本的付出视为理所当然。\n短语｜took Ben for granted｜take someone for granted｜把某人的付出视为理所当然"
        let topic = LearningCard.parse(answer, source: source, streaming: false)?.topics.first
        precondition(topic?.label == "take someone for granted" && topic?.expression == "took Ben for granted")
        precondition(LearningCard.parse(answer, source: "They took Joe for granted.", streaming: false) == nil)
        for invalid in ["give someone for granted", "take someone for a ride", "take something"] {
            let bad = answer.replacingOccurrences(of: "take someone for granted", with: invalid)
            precondition(LearningCard.parse(bad, source: source, streaming: false)?.topics.first?.label == "took Ben for granted")
        }
        let caption = Caption(text: source)
        let json = #"[{"index":0,"kind":"短语","quote":"took Ben for granted","pattern":"take someone for granted","meaning":"把某人的付出视为理所当然"}]"#
        let point = try StudyPoint.parse(json, captions: [caption])[0]
        let review = ReviewItem(point: point, caption: caption)
        precondition(review.topic == topic && review.entry.expression == topic?.label && review.entry.sentence == source)
        print("PASS reusable phrase headings, grounded quotes and follow bookmarks")
    }

    @MainActor private static func checkSubtitleMask() {
        let state = Controller()
        precondition(VideoAction.allCases.map { $0.standard.label } == ["⌥1", "⌥2", "⌥3"])
        let domain = UUID().uuidString
        let defaults = UserDefaults(suiteName: domain)!
        defer { defaults.removePersistentDomain(forName: domain) }
        defaults.set(["modifiers": VideoAction.mask.standard.modifiers, "key": "3"], forKey: "videoShortcut.1")
        state.restoreShortcuts(defaults: defaults)
        precondition(state.shortcut(.read).label == "⌥3" && state.shortcut(.follow).label == "⌥2")
        precondition(state.shortcut(.mask) != state.shortcut(.read) && state.shortcut(.mask) != state.shortcut(.follow))
        state.follow.setMask(.automatic)
        state.updateIcon()
        precondition(state.masking && !state.tracking && state.follow.lines.isEmpty)
        state.toggleSubtitleMask()
        precondition(state.follow.mask == .off)
        let size = CGSize(width: 400, height: 200)
        let start = CGPoint(x: 300, y: 175), end = CGPoint(x: 100, y: 150)
        let box = SubtitleMask.selection(from: start, to: end, size: size)!
        precondition(box == CGRect(x: 0.25, y: 0.125, width: 0.5, height: 0.125))
        precondition(SubtitleMask.selection(from: start, to: start, size: size) == nil)
        let moved = CGRect(x: -1200, y: 120, width: 800, height: 400)
        precondition(SubtitleMask.frame(box, in: moved, desktopTop: 900) == CGRect(x: -1000, y: 430, width: 400, height: 50))
        let english = CGRect(x: 0.3, y: 0.1, width: 0.4, height: 0.05)
        let han = CGRect(x: 0.35, y: 0.152, width: 0.3, height: 0.05)
        let region = SubtitleMask.automaticBox(rows: [(han, "今天就到这吧")], english: [english], band: 0...1)!
        precondition(region.minY >= english.maxY && region.contains(han))
        precondition(SubtitleMask.automaticBox(rows: [(han, "今天就到这吧")], english: [], band: 0...1) == nil)
        precondition(SubtitleMask.automaticBox(rows: [(han, "中文 Let's call it a day.")], english: [english], band: 0...1) == nil)
        precondition(SubtitleMask.automaticBox(rows: [(han, "今天就到这吧")], english: [english], band: 0.3...1) == nil)
        let session = FollowSession()
        session.setMask(.fixed(box))
        session.toggleMask()
        precondition(session.mask == .off)
        session.toggleMask()
        precondition(session.mask == .fixed(box))
        session.stop()
        precondition(session.mask == .off && session.maskTarget == nil)
        print("PASS Chinese subtitle mask alignment, manual scaling, toggle and cleanup")
    }

    @MainActor private static func checkConnections() async throws {
        let domain = UUID().uuidString
        let defaults = UserDefaults(suiteName: domain)!
        defer { defaults.removePersistentDomain(forName: domain) }
        precondition(Service.saved(defaults: defaults).isEmpty)
        defaults.set("English", forKey: "model")
        let magpie = Service.load(.magpie, defaults: defaults)
        let kimi = Service.load(Provider.presets.first { $0.id == "moonshotai-cn" }!, defaults: defaults)
        kimi.save(defaults: defaults)
        precondition(Service.saved(defaults: defaults) == [kimi, magpie])
        let first = Service(provider: .custom, address: "https://example.org/v1", model: "first", chat: true)
        let second = Service(provider: .custom, address: "https://example.com/v1", model: "second", chat: false)
        first.save(defaults: defaults)
        second.save(defaults: defaults)
        magpie.save(defaults: defaults)
        first.save(defaults: defaults)
        precondition(Service.saved(defaults: defaults).count == 4 && Service.load(.custom, defaults: defaults) == first)
        var revised = second
        revised.address = "https://example.org/v2"
        revised.save(defaults: defaults, replacing: second)
        let saved = Service.saved(defaults: defaults)
        precondition(saved.contains(revised) && saved.contains(first) && !saved.contains(second) && saved.count == 4)
        let connected = await kimi.connectionStatus(readKey: { account in
            precondition(account == kimi.account)
            return "fixture"
        }, list: { service, key in
            precondition(service == kimi && key == "fixture")
            return [kimi.model]
        })
        let missing = await kimi.connectionStatus(readKey: { _ in "" }, list: { _, _ in preconditionFailure() })
        let locked = await kimi.connectionStatus(readKey: { _ in throw Issue("locked") }, list: { _, _ in preconditionFailure() })
        let unlisted = await magpie.connectionStatus(readKey: { _ in "" }, list: { _, _ in ["Other"] })
        let denied = await kimi.connectionStatus(readKey: { _ in "fixture" }, list: { _, _ in throw Service.AccessDenied() })
        let custom = await first.connectionStatus(readKey: { _ in preconditionFailure() }, list: { _, _ in preconditionFailure() })
        precondition(denied == .denied && custom == .unavailable)
        let offline = await magpie.connectionStatus(readKey: { _ in "" }, list: { _, _ in throw URLError(.cannotConnectToHost) })
        precondition(connected == .connected && missing == .needsKey && locked == .locked)
        precondition(unlisted == .unlisted && offline == .offline)
        print("PASS saved model profiles, legacy Magpie, multiple gateways and connection states")
    }

    @MainActor private static func checkFirstRun() async throws {
        let domain = UUID().uuidString
        let defaults = UserDefaults(suiteName: domain)!
        defer { defaults.removePersistentDomain(forName: domain) }
        let state = Controller()
        state.prepareLaunch(defaults: defaults)
        guard case .welcome = state.setupPage else { preconditionFailure("Missing welcome") }
        state.advanceSetup(.model)
        state.chooseLocalSetup()
        let local = Controller()
        local.prepareLaunch(defaults: defaults)
        precondition(local.localMode && local.setupPage?.step == .local)
        local.advanceSetup(.memo)
        local.advanceSetup(.screen)
        let reopened = Controller()
        reopened.prepareLaunch(defaults: defaults)
        precondition(reopened.localMode && reopened.setupPage?.step == .screen)
        reopened.advanceSetup(.ready)
        reopened.finishSetup()
        reopened.prepareLaunch(defaults: defaults)
        precondition(reopened.localMode && reopened.setupPage == nil)
        defaults.removePersistentDomain(forName: domain)
        defaults.set(true, forKey: "localFollowOnly")
        state.prepareLaunch(defaults: defaults)
        precondition(state.localMode && state.setupPage == nil)
        defaults.removeObject(forKey: "localFollowOnly")
        state.useLocalMode(defaults: defaults)
        state.prepareLaunch(defaults: defaults)
        precondition(state.localMode && state.setupPage == nil)
        state.notebook = Notebook(url: nil)
        state.explain = { _, _, _, _, _, _, _ in preconditionFailure("Local reading called AI") }
        state.startLocalExample()
        precondition(state.localExample != nil && state.translationRequest == nil)
        state.lookup(LookupWords.tokens(in: state.line).first { $0.word == "turn" }!)
        precondition(state.localPhrase?.term == "turn down")
        state.previewAI()
        guard case .sample(let demo) = state.setupPage else { preconditionFailure("Missing preview") }
        precondition(demo.selectedWord == state.selectedWord && demo.currentEntry?.term == "turn")
        try demo.notebook.save(demo.currentEntry!)
        state.useLocalMode(defaults: defaults)
        precondition(state.notebook.entries.isEmpty && state.currentEntry?.term == "turn")
        state.line = "Let's call it a day."
        state.submit()
        while state.busy { await Task.yield() }
        precondition(state.setupPage == nil && state.localSentence && state.card?.topics.isEmpty == true)
        let request = state.translationRequest!
        state.lookup(LookupWords.tokens(in: state.line)[1])
        precondition(state.currentEntry?.term == "call" && state.localPhrase?.term == "call it a day")
        state.finishTranslation("今天就到这里。", request: request)
        try state.notebook.save(state.currentEntry!)
        try state.notebook.save(state.localPhrase!)
        precondition(state.notebook.entries.count == 2 && state.notebook.entries.allSatisfy { $0.eligible && !$0.pending })
        state.restoreSentence()
        precondition(state.answer == "今天就到这里。" && !state.wordMode)
        state.line = "Keep this caption."
        state.lookup(LookupWords.tokens(in: state.line)[2])
        state.finishTranslation("迟到的译文", request: request)
        precondition(state.currentEntry?.meaning.contains("字幕") == true && state.localTranslation.isEmpty)
        let connection = Service(provider: .magpie, address: Provider.magpie.address, model: "English", chat: false)
        state.activate(connection, defaults: defaults)
        precondition(!state.localMode && state.card == nil && state.translationRequest == nil)
        state.useLocalMode(defaults: defaults)
        state.prepareLaunch(defaults: defaults)
        precondition(state.localMode && Service.saved(defaults: defaults).contains(connection))
        state.activate(connection, defaults: defaults)
        state.prepareLaunch(defaults: defaults)
        precondition(!state.localMode && state.notebook.entries.count == 2)
        defaults.removePersistentDomain(forName: domain)
        print("PASS local reading, offline words and phrases, bookmarks and translation isolation")
        for (key, value) in ["provider": "DeepSeek", "model": "legacy", "modelCache": ["ids": ["legacy"]]] as [String: Any] {
            defaults.set(value, forKey: key)
            state.prepareLaunch(defaults: defaults)
            precondition(!state.localMode && state.setupPage == nil)
            defaults.removeObject(forKey: key)
        }
        let scene = try StudyScene.load()
        let validated = try Tutor.validatedSample(scene.answer, source: scene.line)
        state.showValidatedLesson(line: scene.line, reply: scene.answer, card: validated)
        precondition(state.line == "Keep this caption." && state.card == nil)
        let sample = try Controller.sampleLesson()
        sample.explain = { _, _, _, _, _, _, _ in preconditionFailure("Offline example issued a request") }
        precondition(sample.sampleStage == .loading && sample.line == scene.line)
        let phrase = sample.currentEntry!
        precondition(phrase.expression == "turn down" && !phrase.sections.isEmpty)
        let highlights = sample.card!.topics
        precondition(highlights.map(\.expression) == ["turn down", "perks", "I was about to", "won me over"])
        for topic in highlights.reversed() {
            sample.choose(topic)
            precondition(sample.sampleStage == .complete && !sample.busy && sample.displayedTopic == topic)
            precondition(sample.card?.topics == highlights && sample.currentEntry?.sections.isEmpty == false)
        }
        try sample.notebook.save(phrase)
        for token in LookupWords.tokens(in: sample.line) {
            sample.lookup(token)
            precondition(!sample.busy && sample.selectedWord == token && sample.currentEntry?.originalWord == token.word)
            if token.word == "turn" { try sample.notebook.save(sample.currentEntry!) }
        }
        sample.restoreSentence()
        precondition(sample.currentEntry?.key == phrase.key && sample.notebook.entries.count == 2)
        let another = try Controller.sampleLesson()
        precondition(another.notebook.entries.isEmpty && sample.sampleStage == .complete)
        let interrupted = try Controller.sampleLesson()
        let pending = Task { await interrupted.playSample() }
        await Task.yield()
        let last = LookupWords.tokens(in: interrupted.line).last!
        interrupted.lookup(last)
        pending.cancel()
        await pending.value
        precondition(last.word == "over" && interrupted.selectedWord == last && interrupted.sampleStage == .complete)
        let playback = Task { await another.playSample() }
        let deadline = ContinuousClock.now + .seconds(5)
        var sawTranslation = false
        var sawDetails = false
        while another.sampleStage != .complete && ContinuousClock.now < deadline {
            switch another.sampleStage {
            case .translation: sawTranslation = true
            case .detail(let index, let count):
                if index == 1 && count > 0 { sawDetails = true }
            default: break
            }
            try await Task.sleep(for: .milliseconds(20))
        }
        await playback.value
        precondition(sawTranslation && sawDetails && another.sampleStage == .complete)
        precondition(another.currentEntry?.sections == phrase.sections)
        print("PASS offline loading, progressive translation and formatted detail playback")
        let found = await Service.discoverLocal { service in
            precondition(service.provider.local && service.address == service.provider.address)
            if service.provider == .magpie { return ["sample"] }
            throw URLError(.cannotConnectToHost)
        }
        precondition(found == [.magpie: ["sample"]])
        print("PASS first launch, legacy profiles, local-only restart, offline word lookup and isolated stars, local discovery")
    }

    @MainActor private static func checkInlineLookup() async throws {
        let tokens = LookupWords.tokens(in: "🎬 She's well-read, isn’t she? Of course.")
        precondition(tokens.map(\.word) == ["She's", "well-read", "isn’t", "she", "Of", "course"])
        precondition(tokens[0].range.location == 3)
        for (kind, quote, pattern, expected) in [
            ("短语", "took Ben for granted", "take someone for granted", ["took", "for", "granted"]),
            ("搭配", "got Ben back on his feet", "", ["got", "back", "on", "his", "feet"]),
            ("句式", "had the team in mind", "", ["had", "in", "mind"]),
            ("搭配", "a few ounces of", "", ["a", "few", "ounces", "of"])
        ] {
            let topic = LearningCard.Topic(kind: kind, expression: quote, meaning: "简释", pattern: pattern)
            let source = "They \(quote)."
            let hits = topic.lookupHits(in: source)
            precondition(hits.map(\.target.word) == expected)
            for hit in hits {
                let label = (topic.label as NSString).substring(with: hit.range)
                precondition(!["someone", "something", "…"].contains(label))
                precondition((source as NSString).substring(with: hit.target.range) == hit.target.word)
            }
        }

        let state = Controller()
        let folder = URL.temporaryDirectory.appending(path: UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: folder) }
        state.notebook = Notebook(url: folder.appending(path: "lookup.sqlite"))
        state.line = "It was cold, and she got cold feet."
        let sentence = "天气很冷，她也打了退堂鼓。\n短语｜got cold feet｜临阵退缩"
        let detail = "本句用法｜她打了退堂鼓。\n关键结构｜get cold feet\n例句｜He got cold feet. 他退缩了。"
        var requests: [String] = []
        var late: StudyEvent?
        var fail = true
        state.explain = { line, _, _, focus, topic, occurrence, event in
            precondition(line == state.line)
            if focus.isEmpty { return sentence + "\n" + detail }
            requests.append(focus)
            if focus == "cold" && occurrence == 1 {
                precondition(topic == nil)
                return "cold\n冷的\n本句用法\n指天气寒冷。"
            }
            precondition(topic?.expression == "got cold feet")
            if focus == "cold" {
                precondition(occurrence == 2)
                late = event
                if fail { fail = false; throw Issue("retry") }
                return "cold\n冷的\n本句用法\n习语中的修饰语。"
            }
            return "feet\n脚\n本句用法\n习语中固定用复数。"
        }
        func finish() async {
            let deadline = ContinuousClock.now + .seconds(5)
            while state.busy && ContinuousClock.now < deadline { await Task.yield() }
            precondition(!state.busy)
        }
        state.submit()
        await finish()
        guard let phrase = state.expressionTopic, let entry = state.currentEntry else { preconditionFailure() }
        try state.notebook.save(entry)
        let hits = phrase.lookupHits(in: state.line)
        let cold = hits[1].target
        let feet = hits[2].target
        state.lookup(cold)
        precondition(state.readingReady && state.busy && state.lookupParent?.topic == phrase)
        await finish()
        precondition(state.needsRetry && state.canRestoreSentence)
        state.retryStudy()
        await finish()
        state.lookup(feet)
        await finish()
        late?("", "cold\n迟到的回答")
        guard let word = state.currentEntry else { preconditionFailure() }
        precondition(word.expression == "foot" && word.translation == entry.translation && word.sentence == state.line)
        try state.notebook.save(word)
        precondition(state.notebook.entries.count == 2 && state.lookupParent?.entry?.key == entry.key)
        state.lookup(LookupWords.tokens(in: state.line)[2])
        await finish()
        precondition(state.answer.contains("天气寒冷"))
        var weather = state.currentEntry!
        weather.pending = true
        try state.notebook.save(weather)
        state.lookup(cold)
        precondition(!state.busy && state.answer.contains("修饰语"))
        let idiomWord = state.currentEntry!
        precondition(weather.wordIndex == nil && idiomWord.wordIndex == cold.range.location)
        state.notebook.complete(idiomWord)
        precondition(state.notebook.entries.first(where: { $0.id == weather.id })?.pending == true)
        try state.notebook.save(idiomWord)
        let reopened = Notebook(url: folder.appending(path: "lookup.sqlite"))
        let copy = Notebook(url: folder.appending(path: "import.sqlite"))
        let restored = try copy.restore(reopened.backup())
        let repeated = try copy.restore(reopened.backup())
        let savedWords = copy.entries.filter { $0.term == "cold" }
        precondition(restored == 4 && repeated == 0 && savedWords.count == 2)
        precondition(savedWords.first(where: { $0.key == idiomWord.key })?.details.contains("修饰语") == true)
        precondition(copy.data.terms(savedWords, newOnly: true) == ["cold"])
        try copy.remove([idiomWord.id])
        precondition(copy.entries.contains { $0.key == weather.key })
        precondition(LookupWords.tokens(in: "3D and D").map(\.word) == ["and", "D"])
        print("PASS occurrence-specific bookmarks, SQLite reload, backup merge and one sync term")
        state.restoreSentence()
        precondition(state.displayedTopic == phrase && state.card?.sections == entry.sections && !state.needsRetry)
        state.lookup(hits[0].target)
        state.restoreSentence()
        await Task.yield()
        precondition(!state.busy && state.displayedTopic == phrase)
        precondition(requests == ["cold", "cold", "feet", "cold"])

        // A lookup may interrupt the original stream before its details arrive.
        var interrupted = false
        state.explain = { _, _, _, focus, _, _, event in
            if !focus.isEmpty { return "feet\n脚\n本句用法\n习语中固定用复数。" }
            event("", sentence + "\n")
            interrupted = true
            try await Task.sleep(for: .seconds(5))
            return sentence + "\n" + detail
        }
        state.submit()
        while !interrupted && state.busy { await Task.yield() }
        precondition(state.busy && state.expressionTopic == phrase)
        state.lookup(feet)
        await finish()
        precondition(state.wordMode && state.canRestoreSentence)
        state.restoreSentence()
        precondition(state.displayedTopic == phrase && state.needsRetry && !state.busy)
        state.line = "They left."
        state.lookup(feet)
        precondition(!state.wordMode && !state.busy && state.card == nil)
        print("PASS inline lookup, template mapping, repeated words, independent bookmarks, retries and restore")
    }

    @MainActor private static func checkMissingDetail() async throws {
        let state = Controller()
        let folder = URL.temporaryDirectory.appending(path: UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: folder) }
        state.notebook = Notebook(url: folder.appending(path: "study.sqlite"))
        state.line = "We started digging into regulations."
        let brief = "我们开始仔细研究法规。\n短语｜digging into｜深入研究"
        let detail = "本句用法｜digging into regulations 指仔细查阅法规。\n关键结构｜dig into + 话题\n例句｜Let's dig into the data. 我们来深入分析数据。"
        var requests: [String] = []
        var sentenceReply = brief
        var detailReply = detail
        var lookupReply = "regulations\n法规\n本句用法\n指要查阅的各项规定。"
        state.explain = { _, _, _, focus, topic, _, event in
            if !focus.isEmpty {
                requests.append(focus)
                return lookupReply
            }
            requests.append(topic?.expression ?? "sentence")
            if topic != nil { return detailReply }
            event("", sentenceReply + "\n")
            if state.notebook.entries.isEmpty {
                guard let draft = state.currentEntry, draft.pending else { preconditionFailure("Missing draft") }
                try state.notebook.save(draft)
            }
            return sentenceReply
        }
        func checkRequests(_ expected: [String]) async {
            let deadline = ContinuousClock.now + .seconds(5)
            while state.busy && ContinuousClock.now < deadline { await Task.yield() }
            precondition(!state.busy && requests == expected)
            requests.removeAll()
        }
        state.submit()
        await checkRequests(["sentence", "digging into"])
        guard let card = state.card, let first = card.topics.first else { preconditionFailure("Missing sentence") }
        precondition(!state.needsRetry && card.translation == "我们开始仔细研究法规。")
        precondition(card.topics.map(\.expression) == ["digging into", "regulations"])
        precondition(card.sections.map(\.title) == ["本句用法", "关键结构", "例句"])
        precondition(state.notebook.entries.first?.sections == card.sections)
        precondition(state.notebook.entries.first?.pending == false)
        precondition(state.notebook.entries.first?.expression == "dig into")
        precondition(state.notebook.entries.first?.sentence == state.line)
        precondition(state.notebook.data.terms(state.notebook.entries, newOnly: true) == ["dig into"])
        state.choose(card.topics[1])
        await checkRequests(["regulations"])
        precondition(state.displayedTopic?.meaning == "法规")
        precondition(state.currentEntry?.expression == "regulation")
        precondition(state.currentEntry?.meaning == "法规" && state.notebook.entries.first?.meaning == "深入研究")
        state.choose(first)
        await checkRequests([])
        precondition(state.card?.sections.count == 3)

        detailReply = "本句用法｜深入研究。"
        state.submit()
        await checkRequests(["sentence", "digging into"])
        precondition(state.needsRetry && state.displayedTopic == first)
        detailReply = detail
        state.retryStudy()
        await checkRequests(["digging into"])
        precondition(!state.needsRetry && state.card?.sections.count == 3)

        sentenceReply = brief + "\n" + detail
        state.submit()
        await checkRequests(["sentence"])
        precondition(!state.needsRetry)
        state.line = "deferred to you."
        sentenceReply = "听你的。\n短语｜deferred to｜听从\n本句用法｜说话人把决定权交给对方。"
        detailReply = "本句用法｜尊重对方的判断。\n关键结构｜defer to + 人或判断\n例句｜I defer to her expertise. 我尊重她的专业判断。\n相似表达｜defer a decision 是推迟决定。"
        state.submit()
        await checkRequests(["sentence", "deferred to"])
        precondition(state.currentEntry?.expression == "defer to")
        precondition(state.currentEntry?.sentence == "deferred to you.")
        precondition(!state.needsRetry && state.card?.sections.count == 4)
        sentenceReply = """
        ……交由你决定。
        短语｜deferred to｜听从……的判断；交由……决定
        一句话记住｜defer to 表示尊重并服从对方判断。
        本句用法｜deferred to you 表示把判断权交给你。
        关键结构｜defer to + 人，听从某人的判断
        常见变体｜I defer to you. 我听你的。
        例句｜We deferred to the expert. 我们听从了专家的判断。
        """
        state.submit()
        await checkRequests(["sentence"])
        guard let saved = state.currentEntry else { preconditionFailure("Missing phrase") }
        precondition(saved.expression == "defer to" && saved.sections.count == 5 && !saved.pending)
        try state.notebook.save(saved)
        precondition(state.notebook.data.terms([saved], newOnly: true) == ["defer to"])
        state.line = "They got ABC back on its feet."
        sentenceReply = "他们重振了 ABC。\n短语｜got ABC back on its feet｜让 ABC 恢复元气"
        detailReply = "本句用法｜got ABC back on its feet 指重振这家公司。\n关键结构｜get something back on its feet\n例句｜We got the shop back on its feet. 我们让店铺恢复了经营。"
        state.submit()
        await checkRequests(["sentence", "got ABC back on its feet"])
        guard let company = state.currentEntry else { preconditionFailure("Missing reusable phrase") }
        precondition(company.expression == "get something back on its feet" && company.meaning == "让……恢复元气")
        precondition(company.sentence == state.line && company.details.contains("got ABC back on its feet"))
        precondition(state.notebook.data.terms([company], newOnly: true) == [company.expression])
        state.line = "But you've let personal vendettas"
        sentenceReply = "但你让私人恩怨……\n词汇｜vendettas｜私人恩怨\n本句用法｜这里指长期的私人仇怨。"
        state.submit()
        await checkRequests(["sentence"])
        guard let word = state.currentEntry else { preconditionFailure("Missing word") }
        precondition(word.expression == "vendetta" && word.sentence == state.line && word.originalWord == "vendettas")
        precondition(state.displayedTopic?.expression == "vendettas")
        try state.notebook.save(word)
        precondition(state.notebook.data.terms([word], newOnly: true) == ["vendetta"])
        print("PASS complete and partial phrase responses, canonical bookmark and sync term")
        print("PASS missing detail recovery, bounded retries and completed answer reuse")

        state.line = "Like climbing Everest without supplies."
        let translation = "就像不带物资去攀登珠穆朗玛峰一样。"
        let supplies = "\(translation)\n词汇｜supplies｜补给物资\n"
        sentenceReply = supplies + "本句用法｜without supplies 指没带登山物资。"
        lookupReply = "Everest\n珠穆朗玛峰\n本句用法\n用攀登珠峰比喻挑战极大。"
        let partial = LearningCard.parse(supplies, source: state.line, streaming: true)
        precondition(partial?.topics.map(\.expression) == ["supplies", "Everest"])
        state.submit()
        await checkRequests(["sentence"])
        guard let mountain = state.card, mountain.topics.count == 2 else { preconditionFailure("Missing landmark") }
        precondition(mountain.topics == partial?.topics && state.displayedTopic?.expression == "supplies")
        state.choose(mountain.topics[1])
        await checkRequests(["Everest"])
        precondition(state.card?.translation == translation && state.displayedTopic?.meaning == "珠穆朗玛峰")
        precondition(state.currentEntry?.expression == "Everest")
        state.choose(mountain.topics[0])
        precondition(state.card?.sections == mountain.sections && state.displayedTopic?.expression == "supplies")
        state.choose(mountain.topics[1])
        await checkRequests([])
        precondition(state.displayedTopic?.meaning == "珠穆朗玛峰")
        for source in [state.line, "Like climbing Mount Everest without supplies."] {
            let complete = LearningCard.parse(supplies + "词汇｜Everest｜珠穆朗玛峰", source: source, streaming: false)
            precondition(complete?.topics.map(\.expression) == ["supplies", "Everest"])
            precondition(complete?.topics.last?.meaning == "珠穆朗玛峰")
        }
        let crossing = LearningCard.parse("译文\n词汇｜water｜水", source: "Like crossing the Sahara without water.", streaming: false)
        precondition(crossing?.topics.map(\.expression) == ["water", "Sahara"])
        for source in ["Like meeting Michael without supplies.", "We bought supplies in London."] {
            let card = LearningCard.parse("译文\n词汇｜supplies｜物资", source: source, streaming: false)
            precondition(card?.topics.map(\.expression) == ["supplies"])
        }
        print("PASS landmark recovery, grounded lookup and cached topic switching")
    }
    @MainActor private static func checkCaptionStills() async throws {
        let folder = URL.temporaryDirectory.appending(path: UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: folder) }
        let url = folder.appending(path: "stills.sqlite")
        let book = Notebook(url: url)
        let inputURL = URL(fileURLWithPath: "design/macos/0.8.6/web-before.png")
        let image = CGImageSourceCreateImageAtIndex(CGImageSourceCreateWithURL(inputURL as CFURL, nil)!, 0, nil)!
        let input = SceneInput(image: image, app: "Player", title: "Sample episode", browser: false, anchor: nil)
        let browser = SceneInput(image: image, app: "Browser", title: "https://example.org", browser: true,
                                 anchor: CGRect(x: 0.3, y: 0.08, width: 0.4, height: 0.05))
        let black = CGContext(data: nil, width: 420, height: 240, bitsPerComponent: 8, bytesPerRow: 0,
                              space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGImageAlphaInfo.noneSkipLast.rawValue)!
        precondition(SceneInput(image: black.makeImage()!, app: "Player", title: "", browser: false, anchor: nil).encode() == nil)
        let follow = FollowSession()
        follow.record("Let's call it a day.", input: input)
        let first = follow.latest!.still!
        follow.record("Let's call it a day.", input: browser)
        precondition(follow.latest?.still?.id == first.id)
        follow.record("We can start tomorrow.", input: browser)
        let second = follow.latest!.still!
        let cropped = await second.jpeg.value
        precondition(first.id != second.id && cropped != nil && second.source == "Browser")
        let word = NotebookEntry(kind: "词汇", expression: "call", meaning: "宣布", sentence: follow.lines[0].text,
                                 translation: "", sections: [])
        let phrase = NotebookEntry(kind: "短语", expression: "call it a day", meaning: "收工", sentence: word.sentence,
                                   translation: "", sections: [])
        try book.save(word, still: follow.lines[0].still)
        try book.save(phrase, still: first)
        follow.clearStills()
        precondition(follow.lines.allSatisfy { $0.still == nil })
        let deadline = ContinuousClock.now + .seconds(3)
        while book.data.stills.count < 2 && ContinuousClock.now < deadline { await Task.yield() }
        precondition(book.data.stills == [word.id: first.id, phrase.id: first.id])
        let reopened = Notebook(url: url)
        let saved = reopened.still(first.id)!
        let decoded = CGImageSourceCreateImageAtIndex(CGImageSourceCreateWithData(saved.jpeg as CFData, nil)!, 0, nil)!
        precondition(saved.source == input.title && decoded.width == 960 && decoded.height == 540)
        precondition(reopened.data.stills == book.data.stills)
        let backup = try reopened.backup()
        let text = String(decoding: backup, as: UTF8.self)
        precondition(!text.contains(first.id.uuidString) && !text.contains(input.title))
        try reopened.removeStill(for: word.id)
        precondition(reopened.still(first.id) != nil && reopened.entries.count == 2)
        try reopened.remove([phrase.id])
        precondition(reopened.still(first.id) == nil && reopened.data.stills.isEmpty)
        try reopened.save(phrase, still: second)
        try reopened.remove([phrase.id])
        await Task.yield()
        precondition(reopened.still(second.id) == nil && reopened.data.stills.isEmpty)
        print("PASS caption still identity, black frames, shared JPEG, restart, backup isolation and removal")
    }

    @MainActor private static func checkNotebook() throws {
        let folder = URL.temporaryDirectory.appending(path: UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: folder) }
        let windowsBackup = Data("""
        {"version":1,"entries":[{"id":"c42913ef-9c14-45da-a280-ac1395b73010","created":"2026-12-30T08:00:00+00:00",
        "kind":"词汇","expression":"cold","meaning":"胆怯","sentence":"🎬 cold, cold feet.","translation":"",
        "sections":[{"title":"本句用法","rows":["习语"]}],"note":"","pending":false,"originalWord":"cold","wordIndex":9}],"imported":[]}
        """.utf8)
        let exchange = Notebook(url: folder.appending(path: "windows.sqlite"))
        let importedCount = try exchange.restore(windowsBackup)
        precondition(importedCount == 1 && exchange.entries.first?.wordIndex == 9)
        let encoded = try JSONSerialization.jsonObject(with: exchange.backup()) as? [String: Any]
        precondition((encoded?["entries"] as? [[String: Any]])?.first?["wordIndex"] as? Int == 9)
        var revisedCaption = exchange.entries[0]
        revisedCaption.sentence = "She got cold feet."
        try exchange.save(revisedCaption)
        precondition(exchange.entries[0].wordIndex == nil)
        let url = folder.appending(path: "notebook.sqlite")
        let book = Notebook(url: url)
        for (kind, quote, sentence, expected) in [
            (StudyPoint.Kind.word, "wonders", "He wonders why.", "wonder"),
            (.phrase, "looked up to", "I looked up to her.", "look up to"),
            (.pattern, "What if", "What if we wait?", "What if")
        ] {
            let point = StudyPoint(index: 0, kind: kind, quote: quote, meaning: "简释")
            let item = ReviewItem(point: point, caption: Caption(text: sentence))
            let entry = item.entry
            precondition(entry.expression == expected && entry.sentence == sentence && entry.meaning == point.meaning)
            precondition(entry.eligible == (kind != .pattern) && entry.pending)
            try book.save(entry)
            let detail = NotebookEntry(kind: kind.rawValue, expression: expected, meaning: "详释", sentence: sentence,
                                       translation: "译文", sections: [.init(title: "本句用法", rows: ["说明"])])
            book.complete(detail)
            precondition(book.entries.count == 1 && book.entries.first?.id == entry.id)
            precondition(book.entries.first?.sections == detail.sections && book.entries.first?.pending == false)
            try book.remove([entry.id])
        }
        print("PASS follow review bookmarks, canonical forms, sync eligibility and detail completion")
        for (source, expected) in [("Looked up to", "look up to"), ("looks up to", "look up to"),
                                   ("took advantage of", "take advantage of"), ("made a copy", "make a copy"),
                                   ("practicing attorneys", "practicing attorneys"), ("used to", "used to"),
                                   ("the straw that broke the camel’s back", "the straw that broke the camel’s back")] {
            let topic = LearningCard.Topic(kind: "短语", expression: source, meaning: "")
            precondition(topic.bookmarkExpression == expected, source)
            precondition(topic.expression == source)
        }
        for (word, sentence, expected) in [
            ("wonders", "He wonders why.", "wonder"), ("children", "The children laughed.", "child"),
            ("lives", "He lives here.", "live"), ("lives", "They saved many lives.", "life"),
            ("went", "She went home.", "go"), ("studied", "She studied law.", "study"),
            ("running", "They were running.", "run"), ("taken", "These were taken.", "take"),
            ("logistics", "He consults on logistics.", "logistics"), ("news", "I read the news.", "news"),
            ("interested", "They are interested.", "interested"), ("FBI", "The FBI arrived.", "FBI")
        ] {
            let topic = LearningCard.Topic(kind: "词汇", expression: word, meaning: "")
            let actual = topic.bookmarkExpression(in: sentence)
            precondition(actual == expected, "\(sentence) → \(actual)")
        }
        let oldURL = folder.appending(path: "legacy.sqlite")
        let oldBook = Notebook(url: oldURL)
        let plural = NotebookEntry(kind: "词汇", expression: "vendettas", meaning: "私人恩怨", sentence: "But you've let personal vendettas", translation: "", sections: [], note: "保留")
        let singular = NotebookEntry(kind: "词汇", expression: "vendetta", meaning: "仇怨", sentence: "vendetta", translation: "", sections: [])
        try oldBook.save(plural)
        try oldBook.save(singular)
        try oldBook.recordMatches(["vendetta": "vendetta"])
        let upgraded = Notebook(url: oldURL)
        precondition(upgraded.entries.count == 2 && upgraded.entries.allSatisfy { $0.term == "vendetta" })
        precondition(upgraded.entries.first { $0.id == plural.id }?.note == "保留")
        precondition(upgraded.data.terms(upgraded.entries, newOnly: true).isEmpty)
        let restored = Notebook(url: folder.appending(path: "legacy-restore.sqlite"))
        _ = try restored.restore(oldBook.backup())
        precondition(restored.data.terms(restored.entries, newOnly: true) == ["vendetta"])
        var edited = upgraded.entries.first { $0.id == plural.id }!
        edited.expression = "vendettas"
        try upgraded.save(edited)
        let afterEdit = Notebook(url: oldURL)
        precondition(afterEdit.entries.first { $0.id == plural.id }?.expression == "vendettas")
        var sameSentence = singular
        sameSentence.sentence = plural.sentence
        var pair = NotebookData(entries: [plural, sameSentence])
        pair.resolveLegacyEntries(confirmed: [])
        precondition(Set(pair.entries.map(\.key)).count == 2)
        print("PASS contextual word lemmas, legacy bookmarks and shared MaiMemo status")
        let legacyPhrase = NotebookEntry(created: Date(timeIntervalSince1970: 100), kind: "短语",
                                         expression: "get ABC back on its feet", meaning: "让 ABC 恢复元气",
                                         sentence: "We can get ABC back on its feet.", translation: "我们能重振 ABC。",
                                         sections: [.init(title: "本句用法", rows: ["让 ABC 恢复运转"])], note: "笔记")
        let legacyURL = folder.appending(path: "phrase.sqlite")
        let phrases = Notebook(url: legacyURL)
        try phrases.save(legacyPhrase)
        let migrated = Notebook(url: legacyURL)
        var expected = legacyPhrase
        expected.originalWord = legacyPhrase.expression
        expected.expression = "get something back on its feet"
        expected.meaning = "让……恢复元气"
        precondition(migrated.entries == [expected])
        try migrated.save(legacyPhrase)
        precondition(Notebook(url: legacyURL).entries.first?.expression == legacyPhrase.expression)
        var confirmed = NotebookData(entries: [legacyPhrase])
        confirmed.resolveLegacyEntries(confirmed: [legacyPhrase.term])
        precondition(confirmed.entries == [legacyPhrase])
        expected.id = UUID()
        var collision = NotebookData(entries: [legacyPhrase, expected])
        collision.resolveLegacyEntries(confirmed: [])
        precondition(collision.entries == [legacyPhrase, expected])
        let merged = Notebook(url: folder.appending(path: "phrase-merge.sqlite"))
        try merged.save(expected)
        let restoredCount = try merged.restore(phrases.backup())
        precondition(restoredCount == 1 && Set(merged.entries.map(\.key)) == [legacyPhrase.key, expected.key])
        print("PASS legacy phrase normalization, manual edits, confirmed spellings and collisions")
        let coffee = NotebookEntry(kind: "词汇", expression: "lukewarm", meaning: "微温的", sentence: "Lukewarm coffee.", translation: "温咖啡。", sections: [])
        try book.save(coffee)
        var response = coffee
        response.id = UUID()
        do {
            try book.save(response)
            preconditionFailure("Duplicate entry")
        } catch is Issue {}
        response.sentence = "A lukewarm response."
        response.meaning = "冷淡的"
        response.note = "A & B\t<test>\n第二行"
        try book.save(response)
        var phrase = NotebookEntry(kind: "短语", expression: "consult on", meaning: "提供咨询", sentence: "We consult on logistics.", translation: "", sections: [])
        try book.save(phrase)
        var pattern = phrase
        pattern.id = UUID()
        pattern.kind = "句式"
        pattern.expression = "We consult on"
        try book.save(pattern)
        precondition(book.data.terms(book.entries, newOnly: true) == ["consult on", "lukewarm"])
        try book.recordMatches(["lukewarm": "Lukewarm"])
        let reopened = Notebook(url: url)
        precondition(reopened.entries.count == 4 && reopened.data.terms(reopened.entries, newOnly: true) == ["consult on"])
        precondition(reopened.entries.filter { $0.matches("冷淡") }.count == 1)
        let text = NotebookExport.anki([response])
        precondition(text.contains("A &amp; B &lt;test&gt;<br>第二行"))
        precondition(text.split(separator: "\n").last?.split(separator: "\t").count == 3)
        let backup = try book.backup()
        try book.remove([phrase.id, coffee.id])
        book.complete(phrase)
        precondition(book.entries.count == 2)
        let added = try book.restore(backup)
        let repeated = try book.restore(backup)
        precondition(added == 2 && repeated == 0 && book.entries.count == 4)
        phrase.note = "edited"
        try book.save(phrase)
        do {
            try reopened.remove([phrase.id])
            preconditionFailure("Stale write")
        } catch is Issue {}
        precondition(reopened.entries.first { $0.id == phrase.id }?.note == "edited")
        print("PASS notebook persistence, context deduplication, partial export, restore and stale writes")
    }
}

private final class MemoProtocol: URLProtocol {
    static var expectedToken = "test-only"
    static var replies: [(String, Int, String)] = []
    override class func canInit(with request: URLRequest) -> Bool { true }
    override class func canonicalRequest(for request: URLRequest) -> URLRequest { request }
    override func startLoading() {
        guard let url = request.url else { preconditionFailure() }
        let (path, code, text) = Self.replies.removeFirst()
        precondition(url.absoluteString == "https://open.maimemo.com/open/api/v1/memo/" + path)
        precondition(request.value(forHTTPHeaderField: "Authorization") == "Bearer " + Self.expectedToken)
        precondition(request.httpMethod == "POST")
        let response = HTTPURLResponse(url: url, statusCode: code, httpVersion: nil, headerFields: nil)!
        client?.urlProtocol(self, didReceive: response, cacheStoragePolicy: .notAllowed)
        client?.urlProtocol(self, didLoad: Data(text.utf8))
        client?.urlProtocolDidFinishLoading(self)
    }
    override func stopLoading() {}
}

extension Checks {
    @MainActor static func checkMaiMemoMatches() async throws {
        precondition(MaiMemoSpelling.candidates(for: "jackpot!") == ["jackpot"])
        precondition(MaiMemoSpelling.candidates(for: "to our detriment") == ["to one's detriment"])
        precondition(MaiMemoSpelling.candidates(for: "word to the wise") == ["a word to the wise"])
        precondition(MaiMemoSpelling.candidates(for: "defer to them") == ["defer to"])
        for term in ["swift resolution", "in cuffs", "wouldn't wish it on my worst enemy", "give it up", "u.s."] {
            precondition(MaiMemoSpelling.candidates(for: term).isEmpty)
        }
        let folder = URL.temporaryDirectory.appending(path: UUID().uuidString)
        let url = folder.appending(path: "aliases.sqlite")
        let suite = UUID().uuidString
        let defaults = UserDefaults(suiteName: suite)!
        defer {
            defaults.removePersistentDomain(forName: suite)
            try? FileManager.default.removeItem(at: folder)
        }
        defaults.set(true, forKey: "maimemo.connected")
        let book = Notebook(url: url)
        for term in ["Defer to you", "defer to him", "Jackpot!", "a cakewalk", "be a cakewalk", "in cuffs"] {
            try book.save(NotebookEntry(kind: "短语", expression: term, meaning: "测试", sentence: "Example.", translation: "", sections: []))
        }
        let original = book.entries
        let config = URLSessionConfiguration.ephemeral
        config.protocolClasses = [MemoProtocol.self]
        let session = URLSession(configuration: config)
        let sync = MaiMemoSync(book: book, defaults: defaults, session: session,
                               readToken: { _ in "test-only" }, storeToken: { _ in })
        let query = "vocabulary/query"
        let records = "study/query_study_records"
        let exact = (query, 200, #"{"voc":[{"id":"1","spelling":"Jackpot!"},{"id":"2","spelling":"a cakewalk"}]}"#)
        let variants = (query, 200, #"{"voc":[{"id":"3","spelling":"defer to"},{"id":"4","spelling":"cakewalk"},{"id":"5","spelling":"cuffs"}]}"#)
        MemoProtocol.replies = [exact, variants, (records, 200, #"{"records":[{"voc_id":"1"},{"voc_id":"2"}]}"#),
                                ("study/add_words", 200, #"{"added_count":1}"#), (records, 200, #"{"records":[{"voc_id":"3"}]}"#)]
        sync.syncNow()
        let deadline = ContinuousClock.now + .seconds(3)
        while book.data.imported.count < 5 && ContinuousClock.now < deadline { try await Task.sleep(for: .milliseconds(20)) }
        let expected = ["defer to you":"defer to", "defer to him":"defer to", "be a cakewalk":"a cakewalk"]
        precondition(book.entries == original && book.data.matchedSpellings == expected)
        precondition(book.data.imported.count == 5 && book.data.imported.contains("jackpot!"))
        precondition(sync.unmatched == ["in cuffs"] && MemoProtocol.replies.isEmpty)
        let backup = try book.backup()
        precondition(!String(decoding: backup, as: UTF8.self).contains("matchedSpellings"))
        let reopened = Notebook(url: url)
        precondition(reopened.data.matchedSpellings == expected)
        let audit = MaiMemoSync(book: reopened, defaults: defaults, session: session,
                                readToken: { _ in "test-only" }, storeToken: { _ in })
        MemoProtocol.replies = [exact, variants, (records, 200, #"{"records":[{"voc_id":"3"}]}"#)]
        audit.syncNow(checkOnly: true)
        let auditDeadline = ContinuousClock.now + .seconds(3)
        while reopened.data.imported.count != 2 && ContinuousClock.now < auditDeadline { try await Task.sleep(for: .milliseconds(20)) }
        precondition(reopened.data.imported == ["defer to you", "defer to him"] && MemoProtocol.replies.isEmpty)
        precondition(reopened.data.matchedSpellings.count == 2)
        audit.disconnect()
        precondition(Notebook(url: url).data.matchedSpellings.isEmpty && reopened.entries.count == 6)
        print("PASS MaiMemo exact-first variants, shared IDs, read-only reconciliation, persistence and disconnect")
    }

    @MainActor static func checkMaiMemo() async throws {
        let folder = URL.temporaryDirectory.appending(path: UUID().uuidString)
        let suite = UUID().uuidString
        let defaults = UserDefaults(suiteName: suite)!
        defer {
            defaults.removePersistentDomain(forName: suite)
            try? FileManager.default.removeItem(at: folder)
        }
        let book = Notebook(url: folder.appending(path: "sync.sqlite"))
        let config = URLSessionConfiguration.ephemeral
        config.protocolClasses = [MemoProtocol.self]
        var credential = ""
        var reads = 0
        let sync = MaiMemoSync(book: book, defaults: defaults, session: URLSession(configuration: config),
                               readToken: { _ in reads += 1; return credential }, storeToken: { credential = $0 })
        let records = "study/query_study_records"
        MemoProtocol.replies = [
            (records, 401, "{}"),
            (records, 200, #"{"success":true,"data":{"count":3}}"#),
            ("vocabulary/query", 200, #"{"voc":[{"id":"1","spelling":"audit"},{"id":"2","spelling":"coffee"},{"id":"3","spelling":"trial"}]}"#),
            (records, 200, #"{"records":[{"voc_id":"1"}]}"#),
            ("study/add_words", 200, #"{"data":{"added_count":1}}"#),
            (records, 200, #"{"records":[{"voc_id":"2"}]}"#)
        ]
        await sync.connect("test-only", automatically: true)
        precondition(!sync.connected && credential.isEmpty)
        await sync.connect("test-only", automatically: true)
        precondition(sync.connected && sync.automatic && credential == "test-only")
        let tour = Controller()
        tour.prepareLaunch(defaults: defaults)
        tour.advanceSetup(.model)
        let model = Service(provider: .magpie, address: Provider.magpie.address, model: "Study", chat: false)
        tour.activate(model, defaults: defaults)
        tour.advanceSetup(.memo)
        tour.advanceSetup(.screen)
        let reopened = Controller()
        reopened.prepareLaunch(defaults: defaults)
        let savedSync = MaiMemoSync(book: Notebook(url: nil), defaults: defaults, session: URLSession(configuration: config),
                                    readToken: { _ in credential }, storeToken: { _ in })
        precondition(savedSync.connected && savedSync.automatic && reopened.setupPage?.step == .screen)
        precondition(!reopened.localMode && Service.saved(defaults: defaults).contains(model))
        reopened.advanceSetup(.ready)
        reopened.finishSetup()
        reopened.prepareLaunch(defaults: defaults)
        precondition(!reopened.localMode && reopened.setupPage == nil)
        print("PASS setup resumes at screen permission with saved AI and MaiMemo, then completes")
        for word in ["audit", "coffee", "trial", "unknown term", "example pattern"] {
            try book.save(NotebookEntry(kind: word == "example pattern" ? "句式" : "词汇", expression: word,
                                        meaning: "词义", sentence: "Private text.", translation: "", sections: []))
        }
        let deadline = ContinuousClock.now + .seconds(6)
        while book.data.imported.count < 2 && ContinuousClock.now < deadline { try await Task.sleep(for: .milliseconds(20)) }
        precondition(MemoProtocol.replies.isEmpty && book.data.imported == ["audit", "coffee"])
        precondition(sync.unmatched == ["unknown term"] && reads == 0)
        try book.recordMatches(["audit": "audit"], replacing: ["audit", "coffee"])
        precondition(book.data.imported == ["audit"])
        MemoProtocol.replies = [("study/add_words", 400, #"{"success":false,"errors":[{"message":"example rejected"}]}"#)]
        do {
            let api = MaiMemoAPI(token: credential, session: URLSession(configuration: config))
            _ = try await api.add([.init(id: "1", spelling: "audit")])
            preconditionFailure("Expected an API failure")
        } catch {
            precondition(error.localizedDescription.contains("添加单词失败（HTTP 400）example rejected"))
        }
        let backup = try book.backup()
        precondition(!String(decoding: backup, as: UTF8.self).contains("test-only"))
        sync.setAutomatic(false)
        var accessChecks: [Bool] = []
        let manual = MaiMemoSync(book: Notebook(url: nil), defaults: defaults, session: URLSession(configuration: config),
                                 readToken: { interactive in
                                     accessChecks.append(interactive)
                                     guard interactive && accessChecks.count > 2 else { throw Issue("locked") }
                                     return credential
                                 }, storeToken: { _ in })
        manual.checkKeychainAccess()
        precondition(manual.needsUnlock && !manual.automatic && accessChecks == [false])
        manual.authorizeKeychain()
        precondition(manual.needsUnlock && !manual.needsRenewal)
        manual.authorizeKeychain()
        precondition(!manual.needsUnlock && !manual.automatic && !manual.busy && accessChecks == [false, true, true])
        var silentReads = 0
        let queued = Notebook(url: nil)
        try queued.save(NotebookEntry(kind: "词汇", expression: "coffee", meaning: "咖啡", sentence: "Coffee?", translation: "", sections: []))
        MemoProtocol.replies = [
            ("vocabulary/query", 200, #"{"voc":[{"id":"2","spelling":"coffee"}]}"#),
            (records, 200, #"{"records":[{"voc_id":"2"}]}"#)
        ]
        let recovery = MaiMemoSync(book: queued, defaults: defaults, session: URLSession(configuration: config),
                                   readToken: { interactive in
                                       precondition(!interactive)
                                       silentReads += 1
                                       guard silentReads > 1 else { throw Issue("temporarily locked") }
                                       return credential
                                   }, storeToken: { _ in })
        recovery.setAutomatic(true)
        recovery.checkKeychainAccess()
        precondition(recovery.needsUnlock && recovery.automatic)
        let retryDeadline = ContinuousClock.now + .seconds(5)
        while queued.data.imported.isEmpty && ContinuousClock.now < retryDeadline {
            try await Task.sleep(for: .milliseconds(30))
        }
        precondition(silentReads == 2 && !recovery.needsUnlock && recovery.automatic)
        precondition(queued.data.imported == ["coffee"] && MemoProtocol.replies.isEmpty)
        recovery.setAutomatic(false)
        var modes: [Bool] = []
        let renewed = MaiMemoSync(book: book, defaults: defaults, session: URLSession(configuration: config),
                                  readToken: { interactive in
                                      modes.append(interactive)
                                      guard interactive, modes.count > 2 else { throw Issue("locked") }
                                      return credential
                                  }, storeToken: { credential = $0 })
        MemoProtocol.replies = [("vocabulary/query", 401, "{}")]
        renewed.setAutomatic(true)
        let unlockDeadline = ContinuousClock.now + .seconds(4)
        while modes.isEmpty && ContinuousClock.now < unlockDeadline { try await Task.sleep(for: .milliseconds(20)) }
        precondition(modes == [false] && renewed.needsUnlock && !renewed.busy)
        precondition(!renewed.needsRenewal && renewed.automatic && MemoProtocol.replies.count == 1)
        renewed.syncNow()
        precondition(renewed.needsUnlock && renewed.automatic && !renewed.needsRenewal)
        precondition(MemoProtocol.replies.count == 1)
        renewed.authorizeKeychain()
        precondition(!renewed.needsUnlock)
        let expiryDeadline = ContinuousClock.now + .seconds(3)
        while !renewed.needsRenewal && ContinuousClock.now < expiryDeadline {
            try await Task.sleep(for: .milliseconds(20))
        }
        precondition(modes == [false, true, true])
        precondition(renewed.needsRenewal && !renewed.needsUnlock && renewed.automatic && book.data.imported == ["audit"])
        MemoProtocol.expectedToken = "replacement"
        MemoProtocol.replies = [(records, 401, "{}"), (records, 200, #"{"count":1}"#)]
        let failed = await renewed.connect("replacement", automatically: true)
        precondition(!failed && credential == "test-only" && renewed.needsRenewal)
        let succeeded = await renewed.connect("replacement", automatically: true)
        precondition(succeeded && !renewed.needsRenewal && renewed.automatic && credential == "replacement")
        precondition(book.data.imported == ["audit"] && MemoProtocol.replies.isEmpty)
        renewed.disconnect()
        precondition(!renewed.connected && credential.isEmpty && book.data.imported.isEmpty && book.entries.count == 5)
        print("PASS MaiMemo token verification, automatic batching, existing terms, partial writes and disconnect")
    }
}


extension Checks {
    static func checkStudyStreaming() throws {
        func failure(_ type: String, _ header: String) -> Error {
            let body = Data(#"{"error":{"type":"\#(type)","message":"private detail"}}"#.utf8)
            return ModelLimit.failure(body, retryAfter: header, now: Date(timeIntervalSince1970: 0))
        }
        precondition(failure("insufficient_quota", "1") is Issue)
        precondition(failure("exceeded_current_quota_error", "1") is Issue)
        precondition(failure("rate_limit_reached_error", "bad").localizedDescription.contains("429"))
        precondition(!failure("unknown", "").localizedDescription.contains("private detail"))
        let concurrent = failure("concurrency_limit", "3") as? ModelLimit
        precondition(concurrent?.retryAfter == 3 && concurrent?.reason.contains("并发") == true)
        let minute = failure("tpm_limit", "Thu, 01 Jan 1970 00:01:00 GMT") as? ModelLimit
        precondition(minute?.retryAfter == 60 && minute?.reason.contains("Token") == true)
        print("PASS model quota, rate limits, private errors and Retry-After")
        let deepSeek = Provider.presets.first { $0.id == "deepseek" }!
        let sample = "I like lukewarm coffee."
        for model in ["deepseek-flash", "deepseek-v4-pro", "deepseek-v4-flash", "deepseek-v4-flash-vision-exp"] {
            var route = Service(provider: deepSeek, address: deepSeek.address, model: model, chat: true)
            let request = route.studyBody(sample, lowReasoning: false)
            precondition(request["stream"] as? Bool == true && request["thinking"] as? [String: String] == ["type": "disabled"])
            precondition(route.studyBody(sample, lowReasoning: false, background: true)["thinking"] == nil)
            let first = try route.streamEvent(#"{"choices":[{"delta":{"content":"我喜欢温咖啡。\n"}}]}"#, accumulated: "")
            precondition(first == .text("我喜欢温咖啡。\n"))
            route.chat = false
            precondition(route.studyBody(sample, lowReasoning: false)["thinking"] == nil)
            route.chat = true
            route.address = "https://example.org/v1"
            precondition(route.studyBody(sample, lowReasoning: false)["thinking"] == nil)
            route.provider = .custom
            route.address = deepSeek.address
            precondition(route.studyBody(sample, lowReasoning: false)["thinking"] == nil)
        }
        for model in ["deepseek-reasoner", "other"] {
            let route = Service(provider: deepSeek, address: deepSeek.address, model: model, chat: true)
            precondition(route.studyBody(sample, lowReasoning: false)["thinking"] == nil)
        }
        print("PASS DeepSeek foreground Chat thinking mode, first SSE text and unchanged background and custom routes")
        let kimi = Provider.presets.first { $0.id == "moonshotai-cn" }!
        var service = Service(provider: kimi, address: kimi.address, model: "kimi-k3.2-flash", chat: true)
        let body = service.studyBody("test", lowReasoning: true)
        precondition(body["stream"] as? Bool == true && body["reasoning_effort"] as? String == "low")
        precondition(service.studyBody("test", lowReasoning: false)["reasoning_effort"] == nil)
        service.model = "kimi-k3"
        precondition(service.studyBody("test", lowReasoning: true)["reasoning_effort"] == nil)
        func check(_ json: String, _ expected: Service.StreamEvent) throws {
            let event = try service.streamEvent(json, accumulated: "译文")
            precondition(event == expected)
        }
        try check(#"{"choices":[{"delta":{"role":"assistant"}}]}"#, .ignored)
        try check(#"{"choices":[{"delta":{"reasoning_content":"hidden"}}]}"#, .reasoning)
        try check(#"{"choices":[{"delta":{"content":"正文"}}]}"#, .text("正文"))
        try check(#"{"choices":[],"usage":{}}"#, .ignored)
        try check(#"{"choices":[{"delta":{"content":"。"},"finish_reason":"stop"}]}"#, .finished("译文。"))
        try check("[DONE]", .finished("译文"))
        for packet in [#"{"choices":[{"finish_reason":"length"}]}"#, #"{"error":{"message":"failed"}}"#] {
            precondition((try? service.streamEvent(packet, accumulated: "partial")) == nil)
        }
        for provider in Provider.allCases {
            var route = Service(provider: provider, address: provider.address, model: "fixture", chat: provider.protocol == .chat)
            for chat in provider.editable ? [true, false] : [route.chat] {
                route.chat = chat
                let request = route.studyBody("test", lowReasoning: true)
                precondition(request["stream"] as? Bool == true)
                precondition(request[chat ? "messages" : "input"] != nil)
                precondition(request["reasoning_effort"] == nil && request["reasoning"] == nil)
            }
        }
        service.provider = .custom
        service.streaming = false
        precondition(service.studyBody("test", lowReasoning: false)["stream"] as? Bool == false)
        service = Service.load(.magpie)
        service.chat = false
        try check(#"{"type":"response.output_text.delta","delta":"正文"}"#, .text("正文"))
        try check(#"{"type":"response.reasoning_summary_text.delta","delta":"hidden"}"#, .reasoning)
        try check(#"{"type":"response.completed","response":{"output":[{"type":"message","content":[{"text":"完整"}]}]}}"#, .finished("完整"))
        try check(#"{"type":"response.completed"}"#, .finished("译文"))
        precondition((try? service.streamEvent("[DONE]", accumulated: "partial")) == nil)
        print("PASS Kimi streaming, reasoning isolation, completion and Responses compatibility")
    }
}
