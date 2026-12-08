import Foundation

enum SharedLinkState: String, Codable, Sendable {
    case unpaired
    case off
    case searching
    case bluetooth
    case bluetoothAndWiFi
}

enum SharedItemKind: String, Codable, Sendable {
    case text
    case link
    case image
    case file
}

struct SharedLastItem: Codable, Hashable, Sendable {
    let kind: SharedItemKind
    let preview: String
    let incoming: Bool
    let date: Date
}

struct SharedSnapshot: Codable, Hashable, Sendable {
    var pcName: String?
    var link: SharedLinkState
    var lastItem: SharedLastItem?
    var pendingCount: Int
    var updatedAt: Date

    static let empty = SharedSnapshot(pcName: nil, link: .unpaired, lastItem: nil, pendingCount: 0, updatedAt: .distantPast)

    private static var fileURL: URL {
        SharedConfig.containerURL.appendingPathComponent("snapshot.json")
    }

    static func load() -> SharedSnapshot {
        guard let data = try? Data(contentsOf: fileURL),
              let value = try? JSONDecoder().decode(SharedSnapshot.self, from: data) else { return .empty }
        return value
    }

    func save() {
        guard let data = try? JSONEncoder().encode(self) else { return }
        try? data.write(to: Self.fileURL, options: .atomic)
    }
}
