import Foundation

// Opt-in. No Keychain, notebook, screen capture, or user defaults writes.
@main enum ModelCheck {
    @MainActor static func main() async {
        do {
            try await run()
        } catch {
            print("FAIL", error.localizedDescription)
            exit(1)
        }
    }

    @MainActor static func run() async throws {
        let args = CommandLine.arguments
        if args.dropFirst() == ["--discover"] {
            let found = await Service.discoverLocal()
            for provider in Provider.allCases where provider.local {
                print(provider.name, found[provider]?.count ?? 0, "text models")
            }
            return
        }
        guard (2...3).contains(args.count), let provider = Provider.allCases.first(where: { $0.id == args[1] && $0 != .custom }) else {
            throw Issue("请指定内置服务 ID 和可选的模型 ID。")
        }
        let key = ProcessInfo.processInfo.environment["LINELENS_TEST_KEY"] ?? ""
        guard !provider.requiresKey || !key.isEmpty else { throw Issue("缺少 LINELENS_TEST_KEY。") }
        let model = args.count == 3 ? args[2] : provider.models.first ?? ""
        guard !model.isEmpty else { throw Issue("请指定模型 ID。") }
        let service = Service(provider: provider, address: provider.address, model: model, chat: provider.protocol == .chat)
        print(provider.id, model)
        let sample = "I like lukewarm coffee."
        let start = ContinuousClock.now
        var first: Duration?
        let reply = try await Tutor.explainWithKey(sample, context: "", service: service, key: key) { _, partial in
            if first == nil, let partial, !partial.isEmpty { first = start.duration(to: .now) }
        }
        let elapsed = start.duration(to: .now)
        let card = try Tutor.validatedSample(reply, source: sample)
        print("study", card.topics.map(\.label), "first partial", first?.description ?? "none", "complete", elapsed)
        let word = try await Tutor.explainWithKey(sample, context: "", service: service, key: key, focus: "lukewarm")
        guard let entry = LearningCard.parse(word, source: sample, streaming: false, word: true),
              let topic = entry.topics.first, entry.hasExplanation(for: topic) else { throw Issue("指定查词缺少详解。") }
        print("lookup", topic.label)
        let points = try await StudyPoint.extract([Caption(text: sample)], service: service, key: key)
        print("follow", points.map(\.quote))
    }
}
