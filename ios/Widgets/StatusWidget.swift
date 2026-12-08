import WidgetKit
import SwiftUI

struct StatusEntry: TimelineEntry {
    let date: Date
    let snapshot: SharedSnapshot
}

struct StatusProvider: TimelineProvider {
    func placeholder(in context: Context) -> StatusEntry {
        StatusEntry(date: Date(), snapshot: Self.sample)
    }

    func getSnapshot(in context: Context, completion: @escaping (StatusEntry) -> Void) {
        completion(StatusEntry(date: Date(), snapshot: context.isPreview ? Self.sample : SharedSnapshot.load()))
    }

    func getTimeline(in context: Context, completion: @escaping (Timeline<StatusEntry>) -> Void) {
        let entry = StatusEntry(date: Date(), snapshot: SharedSnapshot.load())
        completion(Timeline(entries: [entry], policy: .after(Date().addingTimeInterval(30 * 60))))
    }

    static let sample = SharedSnapshot(
        pcName: "EMIR-PC",
        link: .bluetoothAndWiFi,
        lastItem: SharedLastItem(kind: .link, preview: "https://github.com/emirhan-sonmez/ClipDropper", incoming: true, date: Date()),
        pendingCount: 0,
        updatedAt: Date()
    )
}

struct StatusWidget: Widget {
    var body: some WidgetConfiguration {
        StaticConfiguration(kind: "com.emirhansonmez.clipdropper.status", provider: StatusProvider()) { entry in
            StatusWidgetView(entry: entry)
                .containerBackground(for: .widget) {
                    Color("WidgetBackground")
                }
        }
        .configurationDisplayName("ClipDropper")
        .description("See your PC link and the last thing you sent or received.")
        .supportedFamilies([.systemSmall, .systemMedium])
    }
}

struct StatusWidgetView: View {
    let entry: StatusEntry
    @Environment(\.widgetFamily) private var family

    private var linkText: LocalizedStringKey {
        switch entry.snapshot.link {
        case .unpaired: return "Not paired"
        case .off: return "Bluetooth off"
        case .searching: return "Not in range"
        case .bluetooth: return "Bluetooth"
        case .bluetoothAndWiFi: return "Bluetooth + Wi-Fi"
        }
    }

    private var connected: Bool {
        entry.snapshot.link == .bluetooth || entry.snapshot.link == .bluetoothAndWiFi
    }

    private var itemSymbol: String {
        switch entry.snapshot.lastItem?.kind {
        case .link: return "link"
        case .image: return "photo"
        case .file: return "doc"
        default: return "text.alignleft"
        }
    }

    var body: some View {
        HStack(alignment: .top, spacing: 14) {
            VStack(alignment: .leading, spacing: 6) {
                HStack(spacing: 6) {
                    Image(systemName: "drop.fill")
                        .foregroundStyle(Color.accentColor)
                    Circle()
                        .fill(connected ? Color.green : Color.secondary.opacity(0.5))
                        .frame(width: 7, height: 7)
                }
                .font(.headline)
                Text(entry.snapshot.pcName ?? String(localized: "ClipDropper"))
                    .font(.headline)
                    .lineLimit(1)
                Text(linkText)
                    .font(.caption)
                    .foregroundStyle(.secondary)
                Spacer(minLength: 0)
                if let item = entry.snapshot.lastItem {
                    Label {
                        Text(item.preview)
                            .lineLimit(family == .systemSmall ? 2 : 3)
                    } icon: {
                        Image(systemName: itemSymbol)
                            .foregroundStyle(Color.accentColor)
                    }
                    .font(.caption)
                } else {
                    Text("Nothing sent yet")
                        .font(.caption)
                        .foregroundStyle(.secondary)
                }
            }
            if family == .systemMedium {
                Spacer(minLength: 0)
                Link(destination: URL(string: "clipdropper://send-clipboard")!) {
                    VStack(spacing: 8) {
                        Image(systemName: "doc.on.clipboard.fill")
                            .font(.title2)
                        Text("Send Clipboard")
                            .font(.caption.weight(.semibold))
                            .multilineTextAlignment(.center)
                    }
                    .foregroundStyle(.white)
                    .frame(width: 112)
                    .frame(maxHeight: .infinity)
                    .background(Color.accentColor.gradient, in: RoundedRectangle(cornerRadius: 18, style: .continuous))
                }
            }
        }
        .widgetURL(URL(string: "clipdropper://history"))
    }
}
