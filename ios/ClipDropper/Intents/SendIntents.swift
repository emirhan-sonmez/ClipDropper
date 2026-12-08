import AppIntents
import SwiftUI

struct IntentFailure: Error, CustomLocalizedStringResourceConvertible {
    let message: String

    var localizedStringResource: LocalizedStringResource {
        LocalizedStringResource(stringLiteral: message)
    }
}

struct SendTextToPCIntent: AppIntent {
    static let title: LocalizedStringResource = "Send Text to PC"
    static let description: IntentDescription? = IntentDescription("Sends text to the clipboard of your paired PC. Pass the Clipboard variable to send what you copied.")
    static let openAppWhenRun = false

    @Parameter(title: "Text")
    var text: String

    static var parameterSummary: some ParameterSummary {
        Summary("Send \(\.$text) to PC")
    }

    init() {}

    init(text: String) {
        self.text = text
    }

    @MainActor
    func perform() async throws -> some IntentResult & ProvidesDialog {
        let model = AppServices.shared.model
        guard !model.pairedPCs.isEmpty else {
            throw IntentFailure(message: String(localized: "Pair ClipDropper with your PC first."))
        }
        switch await model.sendFromIntent(text: text) {
        case .sent(let name):
            return .result(dialog: IntentDialog(stringLiteral: String(localized: "Sent to \(name)")))
        case .queued:
            return .result(dialog: IntentDialog(stringLiteral: String(localized: "Queued. It will be sent as soon as your PC is in range.")))
        case .failed(let message):
            throw IntentFailure(message: message)
        }
    }
}

struct SendClipboardToPCIntent: AppIntent {
    static let title: LocalizedStringResource = "Send Clipboard to PC"
    static let description: IntentDescription? = IntentDescription("Sends what you copied on this device to your paired PC.")
    static let openAppWhenRun = false

    init() {}

    @MainActor
    func perform() async throws -> some IntentResult & ProvidesDialog {
        let model = AppServices.shared.model
        guard !model.pairedPCs.isEmpty else {
            throw IntentFailure(message: String(localized: "Pair ClipDropper with your PC first."))
        }
        guard let content = model.pasteboard.read() else {
            throw IntentFailure(message: String(localized: "The clipboard is empty or can't be read in the background. Use Send Text to PC with the Clipboard variable."))
        }
        if model.snapshot.primary == nil {
            _ = await model.ble.waitForConnection(timeout: 8)
        }
        let outcome: SendOutcome
        switch content {
        case .text(let text):
            outcome = await model.sendText(text)
        case .image(let data, let type):
            let url = FileManager.default.temporaryDirectory.appendingPathComponent("Clipboard-\(AppModel.stamp()).\(type.preferredFilenameExtension ?? "png")")
            try data.write(to: url)
            outcome = await model.sendFile(OutgoingFile(url: url, name: url.lastPathComponent, kind: .image, mime: type.preferredMIMEType ?? "image/png"), cleanup: true)
        }
        switch outcome {
        case .sent(let name):
            return .result(dialog: IntentDialog(stringLiteral: String(localized: "Sent to \(name)")))
        case .queued:
            return .result(dialog: IntentDialog(stringLiteral: String(localized: "Queued. It will be sent as soon as your PC is in range.")))
        case .failed(let message):
            throw IntentFailure(message: message)
        }
    }
}

struct ClipDropperShortcuts: AppShortcutsProvider {
    static var appShortcuts: [AppShortcut] {
        AppShortcut(
            intent: SendClipboardToPCIntent(),
            phrases: [
                "Send clipboard to PC with \(.applicationName)",
                "\(.applicationName) send clipboard"
            ],
            shortTitle: "Send Clipboard",
            systemImageName: "doc.on.clipboard"
        )
        AppShortcut(
            intent: SendTextToPCIntent(),
            phrases: [
                "Send text to PC with \(.applicationName)"
            ],
            shortTitle: "Send Text",
            systemImageName: "text.bubble"
        )
    }
}
