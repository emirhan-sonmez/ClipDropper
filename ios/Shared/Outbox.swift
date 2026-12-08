import Foundation
import ClipKit

struct OutboxItem: Codable, Identifiable, Hashable, Sendable {
    let id: UUID
    let kind: OfferKind
    let name: String
    let mime: String
    let size: UInt64
    let payload: String
    let createdAt: Date
}

final class OutboxStore: Sendable {
    static let shared = OutboxStore()
    static let maxItems = 50

    let root: URL

    init(root: URL = SharedConfig.containerURL.appendingPathComponent("Outbox", isDirectory: true)) {
        self.root = root
        try? FileManager.default.createDirectory(at: root, withIntermediateDirectories: true)
    }

    private func manifestURL(_ id: UUID) -> URL {
        root.appendingPathComponent("\(id.uuidString).json")
    }

    func payloadURL(_ item: OutboxItem) -> URL {
        root.appendingPathComponent(item.payload)
    }

    @discardableResult
    func enqueue(text: String) throws -> OutboxItem {
        let id = UUID()
        let payload = "\(id.uuidString).txt"
        let data = Data(text.utf8)
        try data.write(to: root.appendingPathComponent(payload), options: .atomic)
        return try commit(OutboxItem(id: id, kind: .text, name: "text.txt", mime: "text/plain; charset=utf-8", size: UInt64(data.count), payload: payload, createdAt: Date()))
    }

    @discardableResult
    func enqueue(file: URL, name: String, kind: OfferKind, mime: String, move: Bool) throws -> OutboxItem {
        let id = UUID()
        let ext = (name as NSString).pathExtension
        let payload = ext.isEmpty ? "\(id.uuidString).bin" : "\(id.uuidString).\(ext)"
        let destination = root.appendingPathComponent(payload)
        if move {
            try FileManager.default.moveItem(at: file, to: destination)
        } else {
            try FileManager.default.copyItem(at: file, to: destination)
        }
        let size = (try? FileManager.default.attributesOfItem(atPath: destination.path)[.size] as? NSNumber)?.uint64Value ?? 0
        return try commit(OutboxItem(id: id, kind: kind, name: name, mime: mime, size: size, payload: payload, createdAt: Date()))
    }

    private func commit(_ item: OutboxItem) throws -> OutboxItem {
        let data = try JSONEncoder().encode(item)
        try data.write(to: manifestURL(item.id), options: .atomic)
        trim()
        return item
    }

    func items() -> [OutboxItem] {
        let files = (try? FileManager.default.contentsOfDirectory(at: root, includingPropertiesForKeys: nil)) ?? []
        return files
            .filter { $0.pathExtension == "json" }
            .compactMap { try? Data(contentsOf: $0) }
            .compactMap { try? JSONDecoder().decode(OutboxItem.self, from: $0) }
            .filter { FileManager.default.fileExists(atPath: payloadURL($0).path) }
            .sorted { $0.createdAt < $1.createdAt }
    }

    var isEmpty: Bool { items().isEmpty }

    func remove(_ item: OutboxItem) {
        try? FileManager.default.removeItem(at: manifestURL(item.id))
        try? FileManager.default.removeItem(at: payloadURL(item))
    }

    private func trim() {
        let all = items()
        guard all.count > Self.maxItems else { return }
        for item in all.prefix(all.count - Self.maxItems) {
            remove(item)
        }
    }
}
