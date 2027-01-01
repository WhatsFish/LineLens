using LineLens;
using static StudyCheck;

internal static class CardCheck
{
    public const string Coffee = "I am asking you to take a few ounces of lukewarm coffee.";
    public const string CoffeeAnswer = """
        我请你取几液量盎司微温的咖啡。
        词汇｜lukewarm｜微温的
        词汇｜ounces｜盎司
        搭配｜take a few ounces｜取几盎司
        搭配｜lukewarm coffee｜微温的咖啡
        句式｜asking you to take｜请你拿
        本句用法｜lukewarm 修饰 coffee，描述温度，不说明要拿它做什么。
        音标与词性｜英 /ˌluːkˈwɔːm/   美 /ˌluːkˈwɔːrm/   adj. 形容词
        一句话记住｜摸起来只剩一点温度；形容态度时，也少了点热情。
        核心含义｜温温的，不够热。
        常见搭配｜lukewarm water 温水
        常见搭配｜a lukewarm response 冷淡的回应
        词形变化｜比较级 more lukewarm，最高级 most lukewarm。
        派生词｜lukewarmness n. 不冷不热；不热心
        词源｜中古英语中的 luke 已有微温之意，后来与 warm 组成复合词。
        近义词辨析｜warm 是温暖的；lukewarm 常暗含不够热。
        例句｜The soup was lukewarm by noon. 到中午，汤只剩一点温了。
        """;

    private static StudyCard Check(string source, string answer, params string[] expected)
    {
        var card = StudyCard.Parse(answer, source) ?? throw new InvalidOperationException("Missing card: " + source);
        Require(card.Topics.Select(t => t.Label).SequenceEqual(expected) &&
            card.Topics.All(t => source.Contains(t.Expression, StringComparison.Ordinal)),
            "Unexpected choices: " + string.Join(", ", card.Topics.Select(t => t.Label)));
        return card;
    }

    public static void CheckRules()
    {
        var local = StudySession.LocalSentence("Let's call it a day. The perks are great.");
        Require(local.LookupLocal(new("call", 6)) && local.DisplayParent?.Selected?.Expression == "call it a day" &&
            local.Card?.Selected?.Expression == "call", "Longest phrase and exact word");
        Require(local.LookupLocal(new("perks", 25)) && local.DisplayParent == null &&
            local.Card?.Sections[0].Rows[0].StartsWith("perk  /") == true, "Inflected lookup and stale phrase");
        local.Restore();
        Require(local.Card is { Selected: null, Translation.Length: 0 } && !local.CanRestore, "Offline return");
        var example = StudySession.LocalSentence(StudyLesson.Line);
        foreach (var word in WordLookup.Tokens(StudyLesson.Line))
            Require(example.LookupLocal(word), $"Missing local lesson word: {word.Word}");
        Require(ReadingWindow.ReadingHeight(50, 300, local: true) == 110, "Local panel minimum");
        Require(ReadingWindow.ReadingHeight(489.3, 830) == 490 && ReadingWindow.ReadingHeight(1300, 800) == 624 &&
            ReadingWindow.ReadingHeight(1300, 1600) == 760 && ReadingWindow.ReadingHeight(50, 300) == 234,
            "Panel height, rounding or small work area");
        const string settlement = "They reached an amicable settlement.";
        const string reply = """
            他们友好地达成和解。
            词汇｜amicable｜友好的
            搭配｜amicable settlement｜友好和解
            词汇｜amicable｜和睦的
            词汇｜invented｜虚构的
            本句用法｜修饰 settlement。
            常见搭配｜amicable agreement 友好协议
            常见搭配｜amicable divorce 和平离婚
            例句｜They parted amicably. 他们友好地分手了。
            """;
        var card = Check(settlement, reply, "amicable", "amicable settlement");
        Require(card.Sections.Count == 3 && card.Sections[1].Rows.Count == 2 &&
            StudyCard.Parse(reply, settlement, true)?.Sections.Count == 2, "Repeated sections / partial example");
        Require(StudyCard.Parse("译文\n词汇｜amicable｜友", settlement, true)?.Topics.Count == 0 &&
            StudyCard.Parse("普通文字", settlement) == null &&
            StudyCard.Parse("翻译\n词汇｜able｜能\n词汇｜amicable｜友好\n本句用法｜错误匹配", settlement) == null &&
            StudyCard.Parse("翻译\n词汇｜amicable｜友好", settlement) is { Sections.Count: 0 }, "Invalid first topic or missing details");
        Require(StudyCard.Parse("词汇｜settlement｜和解\n本句用法｜错挂", settlement, target: card.Selected) == null &&
            StudyCard.Parse("本句用法｜settlement｜错挂", settlement, target: card.Selected) == null &&
            StudyCard.Parse("本句用法｜invented｜错挂", settlement, target: card.Selected) == null &&
            StudyCard.Parse("词汇｜invented｜虚构\n词汇｜amicable｜友好\n本句用法｜错挂", settlement) == null &&
            StudyCard.Parse("未按要求回答", settlement, target: card.Selected) == null, "Mismatched detail");
        var legacy = StudyCard.Parse("他们和解了。\n重点词汇｜amicable｜友好的\n本句用法\n修饰 settlement。", settlement);
        Require(legacy is { Translation: "他们和解了。", Selected: null } && legacy.Notes(settlement).Contains("修饰 settlement。"),
            "Legacy translation lost");
        Check(settlement, "译文\n搭配｜amicable settlement｜和解\n词汇｜amicable｜友好的\n词汇｜amicable｜友好的\n本句用法｜修饰 settlement。",
            "amicable", "amicable settlement");
        Check(Coffee, CoffeeAnswer, "lukewarm", "a few ounces of", "I am asking you to", "lukewarm coffee");
        Check(Coffee, "译文\n词汇｜lukewarm｜微温的\n本句用法｜形容咖啡。", "lukewarm", "a few ounces of", "I am asking you to");
        var corrected = Check(Coffee, "译文\n搭配｜a few ounces of｜几盎司\n搭配｜lukewarm｜微温的\n本句用法｜lukewarm｜修饰 coffee",
            "lukewarm", "a few ounces of", "I am asking you to");
        Require(corrected.Selected?.Kind == "词汇" && corrected.Sections[0].Rows.Single() == "修饰 coffee", "Explicit owner");
        Check("We want him to bring three cups of flour.", "译文\n词汇｜flour｜面粉\n本句用法｜食材。", "flour", "three cups of", "want him to");
        var entry = WordLookup.Render("""{"meaning":"微温的","form":"adj.","memory":"不热","core":"略温","forms":"不可数，无复数","usage":"修饰 coffee","collocations":"lukewarm water"}""", "lukewarm", true);
        var lookup = StudyCard.Parse(entry!, Coffee, word: "lukewarm");
        Require(lookup?.Topics.Count == 1 && lookup.Sections.Select(s => s.Title).SequenceEqual(
            ["音标与词性", "一句话记住", "核心含义", "本句用法", "常见搭配"]), "Dictionary sections / adjective forms");
        Check("She got cold feet.", "她退缩了。\n短语｜got cold feet｜临阵退缩\n词汇｜cold｜冷\n词汇｜feet｜脚\n本句用法｜失去勇气", "got cold feet");
        Check("He threw me under the bus.", "他甩锅给我。\n短语｜threw me under the bus｜甩锅\n词汇｜bus｜公交车\n本句用法｜牺牲别人", "threw me under the bus");
        Check("to a shots-fired call in some west side rattrap.", """
            去西区一处破屋处理枪击报警。
            词汇｜rattrap｜破屋
            搭配｜to a shots-fired call｜前往枪击报警现场
            搭配｜west side rattrap｜西区的破屋
            搭配｜shots-fired call｜枪击报警
            本句用法｜这里形容住所破旧。
            """, "rattrap", "shots-fired call");
        const string police = "We chased a few leads, shook up the usual suspects --";
        Check(police, "线索\n词汇｜leads｜线索\n词汇｜chased｜追查\n搭配｜chased a few leads｜追查线索\n短语｜shook up｜盘问\n短语｜the usual suspects｜惯常嫌疑人\n本句用法｜侦查线索",
            "leads", "chased a few leads", "shook up", "the usual suspects");
        Check(police, "译文\n搭配｜usual suspects｜常见嫌疑人\n搭配｜chased a few leads｜追查线索\n本句用法｜侦查", "usual suspects", "shook up", "chased a few leads");

        const string copy = "My assistant needs to make a copy.";
        const string paragraph = """
            我的助理需要复印一份。
            搭配｜make a copy｜复印一份
            词汇｜assistant｜助理
            搭配｜make a copy｜表示复制文件。本句常用结构为 make a copy of，常见口语变体有 get a copy made。例句：Could you make a copy? 一句话记住：复印一份。
            """;
        foreach (string answer in new[] { paragraph, paragraph.Replace("｜", "  ") })
        {
            var recovered = Check(copy, answer, "make a copy", "assistant");
            Require(recovered.Sections.Select(s => s.Title).SequenceEqual(["本句用法", "关键结构", "常见变体", "例句", "一句话记住"]) &&
                StudyCard.Parse(answer, copy, true) is { Topics.Count: 2, Sections.Count: 0 }, "Inline sections");
        }
        var extra = Check(copy, "译文\n搭配｜make a copy｜复印一份\n本句用法｜复印", "make a copy", "assistant");
        Require(extra.Topics[1].Meaning == "", "Do not invent a supplemental gloss");
        foreach (string phrase in new[] { "consults on logistics", "consult on", "consults on" })
        {
            var split = Check("He consults on logistics.", $"提供咨询。\n搭配｜{phrase}｜提供咨询\n本句用法｜就物流提供建议。例句：He consults on finance.",
                "consult on", "logistics");
            Require(split.Selected?.Expression == "consults on" && split.Sections.Count == 2, "Source inflection");
        }
        Check("I’m not long on logistics.", "不擅长后勤。\n短语｜not long on｜不擅长\n词汇｜logistics｜后勤\n本句用法｜不擅长安排后勤。", "not long on", "logistics");
        Check("He specializes in oncology.", "译文\n搭配｜specializes in oncology｜专攻肿瘤学\n本句用法｜研究方向。", "specialize in", "oncology");
        Require(StudyTopic.ObjectHint("They enjoy a good debate.") == "debate" &&
            StudyTopic.ObjectHint("I love a good cup of coffee.") == null, "Literal object hint");
        Check("They love a good audit.", "他们喜欢查账。\n词汇｜audit｜查账\n搭配｜love a good audit｜喜欢查账\n搭配｜a good audit｜一次审计\n语境｜They love｜他们喜欢\n本句用法｜查账。", "audit");
        Check("She has the best interests of the team in mind.", "她为团队着想。\n搭配｜the best interests of the team｜团队的最大利益\n句式｜has the best interests of the team in mind｜为团队着想",
            "best interests", "have … in mind");
        Check("You had the best interests of the firm in mind.", "你为律所着想。\n搭配｜had the best interests of the firm in mind｜为律所着想\n词汇｜firm｜律所\n本句用法｜这里指为律所着想。",
            "have … in mind", "best interests", "firm");
        Check("We started digging into regulations.", "译文\n短语｜dig into｜深入研究", "digging into", "regulations");
        Check("They threw her under the bus.", "译文\n短语｜throw someone under the bus｜出卖某人", "threw her under the bus");
        Check("They called off rehearsals.", "译文\n短语｜call off｜取消\n词汇｜rehearsals｜排练", "called off", "rehearsals");
        var meta = Check("I want him to bring a few cups of chilled tea.", """
            译文
            短语｜bring a few cups of chilled tea｜带几杯茶
            词汇｜chilled｜冰镇的
            ——
            详解第一项：
            短语｜bring a few cups of chilled tea｜带几杯茶
            本句用法｜这里要求带几杯茶。
            关键结构｜a few cups of + 饮品
            例句｜Add a few cups of water. 加几杯水。
            """, "bring a few cups of chilled tea", "a few cups of", "I want him to", "chilled");
        Require(meta.HasExplanation() && !meta.Notes("原句").Contains("详解第一项"), "Lost details after separator");
        Require(meta.Selected?.Expression == "bring a few cups of chilled tea" &&
            meta.Notes("原句").Contains("带几杯茶"), "The quantity stole a longer expression's detail");
        Require(StudyTopic.Ground("She turned it down.", "短语", "turn down", "拒绝") == null &&
            StudyTopic.Ground("I looked up and he looks up.", "短语", "look up", "仰望") == null, "Ambiguous reconstruction");
        Console.WriteLine("PASS grounded topics, idioms, reusable frames, inline headings, detail ownership and word sections");
    }

    public const string Quantity = """
        本句用法｜a few ounces of coffee 指几液量盎司的咖啡。
        关键结构｜数量 + 计量单位 + of + 名词
        常见变体｜a couple of ounces of 约两盎司的……
        例句｜Add a few ounces of water. 加几盎司水。
        一句话记住｜of 后面才是要量的东西。
        """;
    public const string Dictionary = """
        {"meaning":"咖啡","form":"/ˈkɒfi/ n.","memory":"说一杯时可数","usage":"这里是饮品。","roots":"经土耳其语传入欧洲","examples":"Coffee is ready. 咖啡好了。"}
        """;

    public static async Task CheckRequestsAsync()
    {
        await using var mock = new MockTutor();
        await mock.StartAsync();
        var service = ModelSettings.Magpie(ModelSettings.DefaultModel, mock.Address, allowText: true);
        var chat = new ModelSettings { Provider = Provider.Custom, Address = mock.Address, Key = mock.Key, Chat = true, Model = "local-mock", AllowText = true };
        foreach (var model in new[] { service, chat })
        {
            mock.Requests.Clear();
            var context = string.Join('\n', Enumerable.Range(1, 8).Select(i => $"Line {i}."));
            var session = new StudySession(Coffee, context, model);
            Task<bool> Load(StudyRequest request) => session.LoadAsync(request, default, _ => { });
            mock.StudyReply = (input, _) => Task.FromResult(input.Focus != "" ? Dictionary :
                input.Expression != "" ? Quantity : CoffeeAnswer);
            Require(!await Load(new()) && mock.Requests.Count == 1 && mock.Requests.Single().Expression == "", "Prefetch");
            var first = session.Card!;
            var quantity = new StudyRequest(Topic: first.Topics[1]);
            Require(!await Load(quantity) && mock.Requests.Last() is { Expression: "a few ounces of", Kind: "搭配", Focus: "" },
                "Wrong detail request");
            var notes = session.Card!.Notes(Coffee);
            Require(notes.StartsWith(Coffee + "\n\n" + first.Translation) && notes.Contains("加几盎司水") &&
                !notes.Contains("微温的\n") && !notes.Contains("词源"), "Unrelated sections copied");
            var word = new StudyRequest("coffee");
            Require(!await Load(word) && session.CanRestore && session.Card!.Notes(Coffee).Contains(first.Translation) &&
                session.Card.Notes(Coffee).Contains("土耳其语") && !session.Card.Notes(Coffee).Contains("加几盎司水"), "Word notes");
            session.Restore();
            Require(session.Card!.Notes(Coffee) == notes && await Load(word), "Lost previous topic or lookup cache");
            session.Restore();
            Require(await Load(new(Topic: first.Selected)) && await Load(quantity) && mock.Requests.Count == 3 &&
                mock.Requests.All(input => input.Line == Coffee && input.Previous == context), "Unexpected repeat or context");
            Require(!session.Matches(Coffee, "", model) && !session.Matches("Edited", context, model) &&
                !session.Matches(Coffee, context, model == service ? chat : service), "Cache scope");

            mock.StudyReply = (_, _) => Task.FromResult("词汇｜coffee｜咖啡\n本句用法｜不相关");
            var pattern = new StudyRequest(Topic: first.Topics[2]);
            try { await Load(pattern); throw new InvalidOperationException("Accepted an unrelated answer"); }
            catch (StudyException) { session.Interrupt(); }
            Require(session.Retry && session.Request == pattern && session.Card?.Sections.Count == 0, "Wrong retry");
            mock.StudyReply = (_, _) => Task.FromResult("本句用法｜请求对方做某事。");
            Require(!await Load(session.Request) && mock.Requests.Count == 5 && mock.Requests.Last().Kind == "句式" &&
                await Load(pattern), "Failed detail cached or retried twice");
            var interrupted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            mock.StudyReply = async (_, token) =>
            {
                interrupted.SetResult();
                await Task.Delay(500, token);
                return "本句用法｜迟到的解释。";
            };
            using var stop = new CancellationTokenSource();
            var late = session.LoadAsync(new(Topic: first.Topics[3]), stop.Token, _ => { });
            await interrupted.Task.WaitAsync(TimeSpan.FromSeconds(3));
            stop.Cancel();
            session.Interrupt();
            Require(await Load(quantity), "Cache lost after cancellation");
            try { await late; throw new InvalidOperationException("Cancellation missed"); }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            Require(session.Card!.Notes(Coffee) == notes && mock.Requests.Count == 6, "Late update or extra request");
            var next = new StudySession("They love a good audit.", "", model);
            mock.StudyReply = (_, _) => Task.FromResult("他们喜欢查账。\n词汇｜audit｜审计\n本句用法｜查账。");
            await next.LoadAsync(new(), default, _ => { });
            Require(mock.Requests.Last() is { Hint: "audit", Previous: "" }, "Missing object hint / leaked previous");
            var supplemental = new StudySession("He consults on logistics.", "", model);
            mock.StudyReply = (input, _) => Task.FromResult(input.Focus.Length == 0 ?
                "译文\n短语｜consults on｜提供咨询\n本句用法｜就物流提供建议。\n关键结构｜consult on + 领域\n例句｜He consults on finance. 他提供财务咨询。" : """{"meaning":"后勤","usage":"领域名词"}""");
            await supplemental.LoadAsync(new(), default, _ => { });
            var extra = new StudyRequest(Topic: supplemental.Card!.Topics[1]);
            await supplemental.LoadAsync(extra, default, _ => { });
            Require(mock.Requests.Last() is { Focus: "logistics", Expression: "" } && supplemental.Card.Selected?.Meaning == "后勤"
                && await supplemental.LoadAsync(new("logistics"), default, _ => { }) && mock.Requests.Count == 9,
                "Unresolved word not shared with lookup");
            Console.WriteLine($"PASS loopback {(model.Chat ? "Chat" : "Responses")}: 9 requests, switch, retry, cache, lookup, context, copy, cancellation");
            await CheckRecovery(mock, model);
            await CheckPositions(mock, model);
        }
    }

    private static async Task CheckPositions(MockTutor mock, ModelSettings model)
    {
        const string line = "It was cold, and she got cold feet.";
        const string answer = "天气很冷，她临阵退缩了。\n短语｜got cold feet｜临阵退缩\n本句用法｜临阵胆怯。\n关键结构｜get cold feet\n例句｜I got cold feet.";
        var session = new StudySession(line, "Context.", model);
        mock.Requests.Clear();
        mock.StudyReply = (input, _) => Task.FromResult(input.Focus == "" ? answer :
            input.Occurrence == "1" ? """{"meaning":"冷","usage":"天气寒冷"}""" : """{"meaning":"胆怯","usage":"习语的一部分"}""");
        Task<bool> Load(StudyRequest request) => session.LoadAsync(request, default, _ => { });
        await Load(new());
        var original = session.Card;
        var second = new StudyRequest("cold", WordIndex: line.LastIndexOf("cold", StringComparison.Ordinal));
        var stages = new List<ModelStage>();
        Require(!await session.LoadAsync(second, default, _ => { }, progress: p => stages.Add(p.Stage)) &&
            stages.Contains(ModelStage.Sending) && stages.Contains(ModelStage.Completed) && session.Card?.Selected?.Meaning == "胆怯" &&
            mock.Requests.Last() is { Occurrence: "2", Expression: "got cold feet", Previous: "Context." }, "Wrong idiom occurrence");
        Require(!await Load(new("cold")) && session.Card?.Selected?.Meaning == "冷" &&
            mock.Requests.Last() is { Occurrence: "1", Expression: "" }, "Lookup cache mixed identical spellings");
        Require(await Load(second) && session.Card?.Selected?.Meaning == "胆怯", "Repeated occurrence missed cache");
        session.Restore();
        Require(session.Card == original && !session.CanRestore, "Sibling lookup replaced parent");
        try { await Load(new("cold", WordIndex: 1)); throw new InvalidOperationException("Accepted stale index"); }
        catch (StudyException) { }
        Require(session.Card == original && mock.Requests.Count == 3, "Invalid target changed the card or submitted a request");
        Console.WriteLine("PASS word positions, parent expression, sibling lookup, cache, stale index");

        mock.Requests.Clear();
        mock.StudyReply = (_, _) => Task.FromResult("""{"meaning":"字母 D","usage":"指独立出现的字母。"}""");
        foreach (var source in new[] { "We watched a 3D movie.", "3D and D" })
        {
            int fragment = source.IndexOf('D');
            try
            {
                await Tutor.ExplainAsync(model, source, default, focus: "D", wordIndex: fragment);
                throw new InvalidOperationException("Submitted the D inside 3D");
            }
            catch (StudyException) { }
            Require(mock.Requests.IsEmpty && !WordLookup.Hits(source).Any(hit => hit.Target.Index == fragment) &&
                !WordLookup.Menu(source).Any(t => t.Index == fragment), "Fragment leaked into a hit, menu or request");
        }
        const string mixed = "3D and D";
        var letter = new StudySession(mixed, "", model);
        await letter.LoadAsync(new("D"), default, _ => { });
        Require(mock.Requests.Single() is { Focus: "D", Occurrence: "1" } && letter.Selection?.Index == mixed.LastIndexOf('D') &&
            letter.Card?.Selected?.Meaning == "字母 D", "A fragment displaced the first standalone D");
        Console.WriteLine("PASS no request for 3D fragment; standalone D is occurrence 1");
    }

    private static async Task CheckRecovery(MockTutor mock, ModelSettings model)
    {
        const string source = "We started digging into regulations.";
        const string brief = "我们开始研究法规。\n短语｜digging into｜深入研究";
        const string detail = "本句用法｜仔细查阅法规。\n常用结构｜dig into + 话题\n双语例句｜Let's dig into this. 我们深入看看。";
        mock.Requests.Clear();
        var session = new StudySession(source, "Context.", model);
        var repair = "本句用法｜深入研究。";
        mock.StudyReply = (item, _) => Task.FromResult(item.Expression == "" ? brief : repair);
        try { await session.LoadAsync(new(), default, _ => { }); throw new InvalidOperationException("Cached a gloss"); }
        catch (StudyException) { session.Interrupt(); }
        Require(session.Retry && session.Request.Topic?.Expression == "digging into" && session.Card?.Topics.Count == 2 &&
            session.Card.Translation == "我们开始研究法规。" && mock.Requests.Select(r => r.Expression).SequenceEqual(["", "digging into"]),
            "Lost overview or unbounded repair");
        repair = detail;
        await session.LoadAsync(session.Request, default, _ => { });
        Require(await session.LoadAsync(new(Topic: session.Card!.Selected), default, _ => { }) &&
            mock.Requests.Count == 3 && mock.Requests.All(r => r.Previous == "Context."), "Repair not reused");
        mock.Requests.Clear();
        mock.StudyReply = (input, _) => Task.FromResult(input.Expression == "" ? brief + "\n本句用法｜仔细查阅法规。" : detail);
        session = new(source, "", model);
        int completions = 0;
        await session.LoadAsync(new(), default, _ => { }, progress: p => { if (p.Stage == ModelStage.Completed) completions++; });
        Require(mock.Requests.Count == 2 && completions == 2 && session.Card?.HasExplanation() == true,
            "Missing structure and example not repaired or repair progress lost");
        using var cts = new CancellationTokenSource();
        session = new(source, "", model);
        try
        {
            await session.LoadAsync(new(), cts.Token, c => { if (c?.Selected != null) cts.Cancel(); });
            throw new InvalidOperationException("Repair ignored cancellation");
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested) { }
        Require(mock.Requests.Count == 3, "Submitted after cancellation");
        mock.StudyReply = (_, _) => Task.FromResult(brief + "\n" + detail);
        await new StudySession(source, "", model).LoadAsync(new(), default, _ => { });
        Require(mock.Requests.Count == 4, "Complete detail resubmitted");
        Console.WriteLine("PASS bounded first-topic repair, exact retry, switching, cancellation and complete single response");
    }
}
