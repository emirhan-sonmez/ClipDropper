import WidgetKit
import SwiftUI

@main
struct ClipDropperWidgets: WidgetBundle {
    var body: some Widget {
        StatusWidget()
        if #available(iOS 18.0, *) {
            SendClipboardControl()
        }
    }
}
