import WidgetKit
import SwiftUI
import AppIntents

@available(iOS 18.0, *)
struct SendClipboardControl: ControlWidget {
    static let kind = "com.emirhansonmez.clipdropper.send-clipboard"

    var body: some ControlWidgetConfiguration {
        StaticControlConfiguration(kind: Self.kind) {
            ControlWidgetButton(action: OpenClipActionIntent()) {
                Label("Send Clipboard", systemImage: "doc.on.clipboard")
            }
        }
        .displayName("Send Clipboard to PC")
        .description("Sends what you copied to your paired PC.")
    }
}
