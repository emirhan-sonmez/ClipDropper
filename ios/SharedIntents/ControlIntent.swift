import AppIntents

enum ClipQuickAction: String, AppEnum {
    case sendClipboard

    static let typeDisplayRepresentation = TypeDisplayRepresentation(name: "Action")
    static let caseDisplayRepresentations: [ClipQuickAction: DisplayRepresentation] = [
        .sendClipboard: DisplayRepresentation(title: "Send Clipboard")
    ]
}

struct OpenClipActionIntent: OpenIntent {
    static let title: LocalizedStringResource = "Send Clipboard to PC"
    static let description: IntentDescription? = IntentDescription("Opens ClipDropper and sends what you copied to your PC.")

    @Parameter(title: "Action")
    var target: ClipQuickAction

    init() {
        target = .sendClipboard
    }

    @MainActor
    func perform() async throws -> some IntentResult {
        #if CLIP_APP
        AppServices.shared.model.handleURL(SharedConfig.sendClipboardURL)
        #endif
        return .result()
    }
}
