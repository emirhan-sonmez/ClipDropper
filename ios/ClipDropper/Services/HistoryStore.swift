import Foundation
import Observation
import ClipKit

struct HistoryItem: Codable, Identifiable, Hashable, Sendable {
    enum Kind: String, Codable, Sendable {
        case text
        case link
        case image
        case file
    }

    let id: UUID
    let kind: Kind
    let incoming: Bool
    let date: Date
    let pcName: String
    var text: String?
    var fileName: String?
    var location: String?
    var size: UInt64?

    var preview: String {
        switch kind {
        case .text, .link:
            let value = (text ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
            return String(value.prefix(300)).replacingOccurrences(of: "\n", with: " ")
        case .image, .file:
            return fileName ?? ""
        }
    }

    var linkURL: URL? {
        guard kind == .link, let text else { return nil }
        return URL(string: text.trimmingCharacters(in: .whitespacesAndNewlines))
    }
}

enum Storage {
    static var documents: URL {
        FileManager.default.urls(for: .documentDirectory, in: .userDomainMask)[0]
    }

    static var historyMedia: URL {
        let url = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
            .appendingPathComponent("History", isDirectory: true)
        try? FileManager.default.createDirectory(at: url, withIntermediateDirectories: true)
        return url
    }

    static func resolve(_ location: String?) -> URL? {
        guard let location else { return nil }
        let parts = location.split(separator: "/", maxSplits: 1).map(String.init)
        guard parts.count == 2 else { return nil }
        switch parts[0] {
        case "documents": return documents.appendingPathComponent(parts[1])
        case "history": return historyMedia.appendingPathComponent(parts[1])
        case "absolute": return URL(fileURLWithPath: parts[1])
        default: return nil
        }
    }

    static func saveToDocuments(_ file: URL, name: String) throws -> URL {
        let clean = FileNames.sanitized(name)
        let manager = FileManager.default
        let unique = FileNames.unique(clean) { manager.fileExists(atPath: documents.appendingPathComponent($0).path) }
        let destination = documents.appendingPathComponent(unique)
        try manager.moveItem(at: file, to: destination)
        return destination
    }

    static func isURL(_ text: String) -> Bool {
        let trimmed = text.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.contains(where: \.isWhitespace), let url = URL(string: trimmed), let scheme = url.scheme?.lowercased() else { return false }
        return (scheme == "http" || scheme == "https") && url.host != nil
    }
}

@MainActor
@Observable
final class HistoryStore {
    static let limit = 100

    private(set) var items: [HistoryItem] = []
    private let fileURL: URL?

    init(persist: Bool = true) {
        if persist {
            fileURL = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
                .appendingPathComponent("history.json")
            load()
        } else {
            fileURL = nil
        }
    }

    private func load() {
        guard let fileURL, let data = try? Data(contentsOf: fileURL),
              let decoded = try? JSONDecoder().decode([HistoryItem].self, from: data) else { return }
        items = decoded
    }

    private func save() {
        guard let fileURL else { return }
        try? FileManager.default.createDirectory(at: fileURL.deletingLastPathComponent(), withIntermediateDirectories: true)
        guard let data = try? JSONEncoder().encode(items) else { return }
        try? data.write(to: fileURL, options: [.atomic, .completeFileProtectionUntilFirstUserAuthentication])
    }

    func add(_ item: HistoryItem) {
        var updated = [item] + items
        if updated.count > Self.limit {
            for dropped in updated[Self.limit...] {
                removeMedia(dropped)
            }
            updated = Array(updated.prefix(Self.limit))
        }
        items = updated
        save()
    }

    func replaceAll(_ newItems: [HistoryItem]) {
        items = newItems
    }

    func delete(_ item: HistoryItem) {
        items.removeAll { $0.id == item.id }
        removeMedia(item)
        save()
    }

    func clear() {
        for item in items {
            removeMedia(item)
        }
        items = []
        save()
    }

    private func removeMedia(_ item: HistoryItem) {
        guard let location = item.location, location.hasPrefix("history/"), let url = Storage.resolve(location) else { return }
        try? FileManager.default.removeItem(at: url)
    }
}
