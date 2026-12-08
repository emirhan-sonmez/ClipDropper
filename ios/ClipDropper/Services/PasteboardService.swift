import UIKit
import UniformTypeIdentifiers

enum ClipboardHint: Equatable, Sendable {
    case text
    case link
    case image
}

enum ClipboardContent {
    case text(String)
    case image(Data, UTType)
}

@MainActor
final class PasteboardService {
    private var ownChangeCount: Int?
    private var lastSeenChangeCount: Int

    init() {
        lastSeenChangeCount = UserDefaults.standard.integer(forKey: "lastSeenChangeCount")
    }

    func setText(_ text: String) {
        UIPasteboard.general.string = text
        markOwnWrite()
    }

    func setImage(file: URL, type: UTType) {
        guard let data = try? Data(contentsOf: file, options: .mappedIfSafe) else { return }
        let identifier = type.conforms(to: .image) ? type.identifier : UTType.png.identifier
        UIPasteboard.general.setItems([[identifier: data]])
        markOwnWrite()
    }

    private func markOwnWrite() {
        ownChangeCount = UIPasteboard.general.changeCount
        remember(UIPasteboard.general.changeCount)
    }

    private func remember(_ count: Int) {
        lastSeenChangeCount = count
        UserDefaults.standard.set(count, forKey: "lastSeenChangeCount")
    }

    func newContentHint() -> ClipboardHint? {
        let board = UIPasteboard.general
        let count = board.changeCount
        guard count != lastSeenChangeCount, count != ownChangeCount else { return nil }
        if board.hasImages { return .image }
        if board.hasURLs { return .link }
        if board.hasStrings { return .text }
        return nil
    }

    func dismissCurrent() {
        remember(UIPasteboard.general.changeCount)
    }

    func read() -> ClipboardContent? {
        let board = UIPasteboard.general
        remember(board.changeCount)
        if board.hasImages {
            for type in [UTType.png, .jpeg, .heic, .gif, .tiff] {
                if let data = board.data(forPasteboardType: type.identifier) {
                    return .image(data, type)
                }
            }
            if let image = board.image, let data = image.pngData() {
                return .image(data, .png)
            }
        }
        if let url = board.url, !url.isFileURL {
            return .text(url.absoluteString)
        }
        if let string = board.string, !string.isEmpty {
            return .text(string)
        }
        return nil
    }
}
