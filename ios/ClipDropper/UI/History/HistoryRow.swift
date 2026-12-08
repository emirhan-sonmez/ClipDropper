import SwiftUI

struct HistoryRow: View {
    let item: HistoryItem
    let model: AppModel
    @Binding var preview: URL?

    private var title: String {
        switch item.kind {
        case .text, .link:
            let value = item.preview
            return value.isEmpty ? String(localized: "Empty text") : value
        case .image:
            return item.fileName.flatMap { $0.isEmpty ? nil : $0 } ?? String(localized: "Image")
        case .file:
            return item.fileName ?? String(localized: "File")
        }
    }

    private var direction: String {
        item.incoming ? String(localized: "From \(item.pcName)") : String(localized: "To \(item.pcName)")
    }

    var body: some View {
        Button {
            primaryAction()
        } label: {
            HStack(spacing: 12) {
                HistoryThumbnail(item: item)
                VStack(alignment: .leading, spacing: 3) {
                    Text(title)
                        .font(.subheadline.weight(.medium))
                        .foregroundStyle(.primary)
                        .lineLimit(2)
                        .multilineTextAlignment(.leading)
                    HStack(spacing: 4) {
                        Image(systemName: item.incoming ? "arrow.down.left" : "arrow.up.right")
                            .font(.caption2.weight(.bold))
                        Text(direction)
                        Text("·")
                        Text(item.date, format: .relative(presentation: .named, unitsStyle: .abbreviated))
                    }
                    .font(.caption)
                    .foregroundStyle(.secondary)
                    .lineLimit(1)
                }
                Spacer(minLength: 0)
                if item.kind == .link {
                    Image(systemName: "safari")
                        .foregroundStyle(Color.accentColor)
                        .accessibilityHidden(true)
                }
            }
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .accessibilityHint(Text(hint))
        .contextMenu {
            contextActions
        }
    }

    private var hint: String {
        switch item.kind {
        case .text, .image: return String(localized: "Copies to the clipboard")
        case .link: return String(localized: "Opens the link")
        case .file: return String(localized: "Opens a preview")
        }
    }

    private func primaryAction() {
        switch item.kind {
        case .text, .image:
            model.copy(item)
        case .link:
            if let url = item.linkURL {
                UIApplication.shared.open(url)
            }
        case .file:
            if let url = Storage.resolve(item.location), FileManager.default.fileExists(atPath: url.path) {
                preview = url
            } else {
                model.showToast(String(localized: "This file is no longer on this device."), style: .info)
            }
        }
    }

    @ViewBuilder
    private var contextActions: some View {
        if item.kind != .file {
            Button {
                model.copy(item)
            } label: {
                Label("Copy", systemImage: "doc.on.doc")
            }
        }
        if let url = item.linkURL {
            Button {
                UIApplication.shared.open(url)
            } label: {
                Label("Open Link", systemImage: "safari")
            }
        }
        if let url = Storage.resolve(item.location), FileManager.default.fileExists(atPath: url.path) {
            ShareLink(item: url) {
                Label("Share", systemImage: "square.and.arrow.up")
            }
        } else if let text = item.text {
            ShareLink(item: text) {
                Label("Share", systemImage: "square.and.arrow.up")
            }
        }
        if !model.pairedPCs.isEmpty {
            Button {
                Task { await model.resend(item) }
            } label: {
                Label("Send to PC Again", systemImage: "arrow.up.circle")
            }
        }
        Button(role: .destructive) {
            withAnimation { model.history.delete(item) }
        } label: {
            Label("Delete", systemImage: "trash")
        }
    }
}
