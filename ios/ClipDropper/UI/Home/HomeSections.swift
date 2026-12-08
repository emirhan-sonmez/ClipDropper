import SwiftUI
import PhotosUI

struct SendActions: View {
    let model: AppModel
    @State private var photoSelection: [PhotosPickerItem] = []
    @State private var showFiles = false

    var body: some View {
        VStack(spacing: 12) {
            Button {
                Task { await model.sendClipboard() }
            } label: {
                HStack(spacing: 14) {
                    Image(systemName: "doc.on.clipboard.fill")
                        .font(.system(size: 24, weight: .semibold))
                        .frame(width: 44, height: 44)
                        .background(.white.opacity(0.18), in: RoundedRectangle(cornerRadius: 13, style: .continuous))
                    VStack(alignment: .leading, spacing: 2) {
                        Text("Send Clipboard")
                            .font(.headline)
                        Text("Text, links and images")
                            .font(.subheadline)
                            .opacity(0.85)
                    }
                    Spacer(minLength: 0)
                    Image(systemName: "arrow.up.right")
                        .font(.headline)
                        .opacity(0.9)
                }
                .foregroundStyle(.white)
                .padding(16)
                .frame(maxWidth: .infinity)
                .background(Color.accentColor.gradient, in: RoundedRectangle(cornerRadius: 22, style: .continuous))
                .contentShape(RoundedRectangle(cornerRadius: 22, style: .continuous))
            }
            .buttonStyle(PressableStyle())
            .accessibilityHint(Text("Sends what you copied on this device to your PC"))

            HStack(spacing: 12) {
                PhotosPicker(selection: $photoSelection, maxSelectionCount: 30, selectionBehavior: .ordered, matching: .any(of: [.images, .videos]), preferredItemEncoding: .compatible) {
                    ActionTile(symbol: "photo.on.rectangle.angled", title: "Photos")
                }
                .buttonStyle(PressableStyle())
                Button {
                    showFiles = true
                } label: {
                    ActionTile(symbol: "folder.fill", title: "Files")
                }
                .buttonStyle(PressableStyle())
            }
        }
        .onChange(of: photoSelection) { _, items in
            guard !items.isEmpty else { return }
            photoSelection = []
            Task { await model.sendPhotos(items) }
        }
        .fileImporter(isPresented: $showFiles, allowedContentTypes: [.item], allowsMultipleSelection: true) { result in
            guard case .success(let urls) = result, !urls.isEmpty else { return }
            Task { await model.sendPickedFiles(urls) }
        }
    }
}

struct ActionTile: View {
    let symbol: String
    let title: LocalizedStringKey

    var body: some View {
        HStack(spacing: 12) {
            SymbolBadge(systemName: symbol, size: 40)
            Text(title)
                .font(.headline)
                .foregroundStyle(.primary)
            Spacer(minLength: 0)
        }
        .card(padding: 14)
        .contentShape(RoundedRectangle(cornerRadius: 22, style: .continuous))
    }
}

struct PressableStyle: ButtonStyle {
    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .scaleEffect(configuration.isPressed ? 0.97 : 1)
            .opacity(configuration.isPressed ? 0.92 : 1)
            .animation(.spring(response: 0.25, dampingFraction: 0.8), value: configuration.isPressed)
    }
}

struct ClipboardBanner: View {
    let model: AppModel
    let hint: ClipboardHint

    private var label: LocalizedStringKey {
        switch hint {
        case .text: return "You copied some text"
        case .link: return "You copied a link"
        case .image: return "You copied an image"
        }
    }

    private var symbol: String {
        switch hint {
        case .text: return "text.alignleft"
        case .link: return "link"
        case .image: return "photo"
        }
    }

    var body: some View {
        HStack(spacing: 12) {
            SymbolBadge(systemName: symbol, size: 38)
            VStack(alignment: .leading, spacing: 2) {
                Text(label)
                    .font(.subheadline.weight(.semibold))
                Text("Send it to your PC?")
                    .font(.caption)
                    .foregroundStyle(.secondary)
            }
            Spacer(minLength: 8)
            Button("Send") {
                Task { await model.sendClipboard() }
            }
            .buttonStyle(.borderedProminent)
            .buttonBorderShape(.capsule)
            .controlSize(.small)
            Button {
                withAnimation { model.dismissClipboardHint() }
            } label: {
                Image(systemName: "xmark")
                    .font(.caption.weight(.bold))
                    .foregroundStyle(.secondary)
                    .frame(width: 28, height: 28)
                    .background(Color.secondary.opacity(0.12), in: Circle())
            }
            .accessibilityLabel(Text("Dismiss"))
        }
        .card(padding: 14)
        .transition(.move(edge: .top).combined(with: .opacity))
    }
}

struct TransferCard: View {
    let transfer: TransferItem

    var body: some View {
        TimelineView(.periodic(from: .now, by: 0.5)) { _ in
            VStack(alignment: .leading, spacing: 10) {
                HStack(spacing: 12) {
                    SymbolBadge(systemName: transfer.incoming ? "arrow.down" : "arrow.up", size: 36)
                    VStack(alignment: .leading, spacing: 2) {
                        Text(transfer.name)
                            .font(.subheadline.weight(.semibold))
                            .lineLimit(1)
                            .truncationMode(.middle)
                        Text(detail)
                            .font(.caption)
                            .foregroundStyle(.secondary)
                            .monospacedDigit()
                    }
                    Spacer(minLength: 0)
                    if transfer.viaBluetooth {
                        Label("Bluetooth", systemImage: "dot.radiowaves.left.and.right")
                            .labelStyle(.iconOnly)
                            .foregroundStyle(.secondary)
                            .accessibilityLabel(Text("Over Bluetooth"))
                    }
                }
                ProgressView(value: transfer.fraction)
                    .tint(Color.accentColor)
            }
            .card(padding: 14)
        }
        .accessibilityElement(children: .combine)
    }

    private var detail: String {
        let done = Formatters.bytes(transfer.done)
        let total = Formatters.bytes(transfer.total)
        let speed = transfer.bytesPerSecond > 0 ? " · " + Formatters.speed(transfer.bytesPerSecond) : ""
        return String(localized: "\(done) of \(total)") + speed
    }
}

struct OutboxRow: View {
    let count: Int

    var body: some View {
        HStack(spacing: 12) {
            Image(systemName: "clock.arrow.circlepath")
                .foregroundStyle(Color.accentColor)
            Text("\(count) waiting for your PC")
                .font(.subheadline)
            Spacer()
        }
        .card(padding: 14)
        .accessibilityElement(children: .combine)
    }
}
