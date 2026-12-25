import Foundation

@main enum Checks {
    @MainActor static func main() async throws {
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
        let alreadySplit = "不擅长后勤。\n短语｜not long on｜不擅长\n词汇｜logistics｜后勤\n本句用法｜不擅长安排后勤。"
        let intact = LearningCard.parse(alreadySplit, source: "I'm not long on logistics.", streaming: false)
        precondition(intact?.topics.map(\.label) == ["not long on", "logistics"])
        precondition(intact?.topics.last?.meaning == "后勤")
        print("PASS paragraph recovery, phrase boundaries and independent topic selection")

        try await checkMissingDetail()
        try checkNotebook()
        try await checkMaiMemo()

        let audit = "One thing I know about Germans is they love a good audit."
        precondition(LearningCard.objectHint(in: audit) == "audit")
        precondition(LearningCard.objectHint(in: "They enjoy a good debate.") == "debate")
        precondition(LearningCard.objectHint(in: "I love a good cup of coffee.") == nil)
        let reply = "他们喜欢查账。\n词汇｜audit｜查账\n搭配｜love a good audit｜喜欢查账\n搭配｜a good audit｜一次审计\n语境｜One thing I know about Germans｜我知道的一点\n本句用法｜查账。"
        let ranked = LearningCard.parse(reply, source: audit, streaming: false)
        precondition(ranked?.topics.map(\.label) == ["audit"])
        print("PASS vocabulary over transparent preference constructions")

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
        state.explain = { _, _, _, focus, topic, event in
            if !focus.isEmpty {
                requests.append(focus)
                return "regulations\n法规\n本句用法\n指要查阅的各项规定。"
            }
            requests.append(topic?.expression ?? "sentence")
            if topic != nil { return detailReply }
            event("", brief + "\n")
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
        state.choose(card.topics[1])
        await checkRequests(["regulations"])
        precondition(state.displayedTopic?.meaning == "法规")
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
        print("PASS missing detail recovery, bounded retries and completed answer reuse")
    }
    @MainActor private static func checkNotebook() throws {
        let folder = URL.temporaryDirectory.appending(path: UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: folder) }
        let url = folder.appending(path: "notebook.sqlite")
        let book = Notebook(url: url)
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
        try book.markSynced(["Lukewarm"])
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
    static var replies: [(String, Int, String)] = []
    override class func canInit(with request: URLRequest) -> Bool { true }
    override class func canonicalRequest(for request: URLRequest) -> URLRequest { request }
    override func startLoading() {
        guard let url = request.url else { preconditionFailure() }
        let (path, code, text) = Self.replies.removeFirst()
        precondition(url.absoluteString == "https://open.maimemo.com/open/api/v1/memo/" + path)
        precondition(request.value(forHTTPHeaderField: "Authorization") == "Bearer test-only")
        precondition(request.httpMethod == "POST")
        let response = HTTPURLResponse(url: url, statusCode: code, httpVersion: nil, headerFields: nil)!
        client?.urlProtocol(self, didReceive: response, cacheStoragePolicy: .notAllowed)
        client?.urlProtocol(self, didLoad: Data(text.utf8))
        client?.urlProtocolDidFinishLoading(self)
    }
    override func stopLoading() {}
}

extension Checks {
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
        let sync = MaiMemoSync(book: book, defaults: defaults, session: URLSession(configuration: config),
                               readToken: { credential }, storeToken: { credential = $0 })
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
        for word in ["audit", "coffee", "trial", "unknown term", "example pattern"] {
            try book.save(NotebookEntry(kind: word == "example pattern" ? "句式" : "词汇", expression: word,
                                        meaning: "词义", sentence: "Private text.", translation: "", sections: []))
        }
        let deadline = ContinuousClock.now + .seconds(6)
        while book.data.imported.count < 2 && ContinuousClock.now < deadline { try await Task.sleep(for: .milliseconds(20)) }
        precondition(MemoProtocol.replies.isEmpty && book.data.imported == ["audit", "coffee"])
        precondition(sync.unmatched == ["unknown term"])
        let backup = try book.backup()
        precondition(!String(decoding: backup, as: UTF8.self).contains("test-only"))
        sync.disconnect()
        precondition(!sync.connected && credential.isEmpty && book.data.imported.isEmpty && book.entries.count == 5)
        print("PASS MaiMemo token verification, automatic batching, existing terms, partial writes and disconnect")
    }
}
