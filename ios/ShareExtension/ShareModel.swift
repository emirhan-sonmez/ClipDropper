import Foundation
import Observation
import UniformTypeIdentifiers
import ClipKit

struct SharedPayload: Sendable {
    enum Content: Sendable {
        case text(String)
        case file(URL, name: String, kind: OfferKind)
    }

    let content: Content
}

@MainActor
@Observable
final class ShareModel {
    enum Phase: Equatable {
        case loading
        case sending(done: Int, total: Int)
        case sent(pcName: String)
        case queued(String)
        case notPaired
        case failed(String)
    }

    var phase: Phase = .loading
    var summary = ""
    var pcName: String?
    private let finish: @MainActor () -> Void

    init(finish: @escaping @MainActor () -> Void) {
        self.finish = finish
    }

    func close() {
        finish()
    }

    func start(providers: [NSItemProvider]) async {
        guard let pc = DirectSender.primaryPC() else {
            phase = .notPaired
            return
        }
        pcName = pc.pcName
        var payloads: [SharedPayload] = []
        for provider in providers {
            if let payload = await ShareLoader.load(provider) {
                payloads.append(payload)
            }
        }
        guard !payloads.isEmpty else {
            phase = .failed(String(localized: "There is nothing ClipDropper can send here."))
            return
        }
        summary = Self.describe(payloads)
        phase = .sending(done: 0, total: payloads.count)
        var queuedOnly = false
        var bigQueued = false
        for (index, payload) in payloads.enumerated() {
            do {
                switch payload.content {
                case .text(let text):
                    _ = try await DirectSender.sendTextOverLAN(text)
                case .file(let url, let name, let kind):
                    _ = try await DirectSender.sendOverLAN(file: url, name: name, kind: kind, mime: DirectSender.mime(for: name))
                    try? FileManager.default.removeItem(at: url)
                }
            } catch {
                do {
                    switch payload.content {
                    case .text(let text):
                        try OutboxStore.shared.enqueue(text: text)
                    case .file(let url, let name, let kind):
                        let item = try OutboxStore.shared.enqueue(file: url, name: name, kind: kind, mime: DirectSender.mime(for: name), move: true)
                        if item.size > TransferPlanner.bleBlobLimit { bigQueued = true }
                    }
                    queuedOnly = true
                } catch {
                    phase = .failed(String(localized: "Couldn't prepare the item for sending."))
                    return
                }
            }
            phase = .sending(done: index + 1, total: payloads.count)
        }
        if queuedOnly {
            phase = .queued(bigQueued
                ? String(localized: "Your PC isn't reachable over Wi-Fi. Large files wait until both devices are on the same network.")
                : String(localized: "Your PC isn't reachable over Wi-Fi. ClipDropper will send this over Bluetooth shortly."))
            try? await Task.sleep(for: .seconds(2.4))
        } else {
            phase = .sent(pcName: pc.pcName)
            try? await Task.sleep(for: .seconds(1.1))
        }
        finish()
    }

    static func describe(_ payloads: [SharedPayload]) -> String {
        if payloads.count == 1, case .text(let text) = payloads[0].content {
            return String(text.prefix(140))
        }
        if payloads.count == 1, case .file(_, let name, _) = payloads[0].content {
            return name
        }
        return String(localized: "\(payloads.count) items")
    }
}

@MainActor
enum ShareLoader {
    static func load(_ provider: NSItemProvider) async -> SharedPayload? {
        if provider.hasItemConformingToTypeIdentifier(UTType.url.identifier),
           !provider.hasItemConformingToTypeIdentifier(UTType.fileURL.identifier),
           let url = await loadURL(provider) {
            return SharedPayload(content: .text(url.absoluteString))
        }
        if provider.hasItemConformingToTypeIdentifier(UTType.image.identifier),
           let file = await loadFile(provider, type: .image) {
            return SharedPayload(content: .file(file, name: file.lastPathComponent, kind: .image))
        }
        for type in [UTType.movie, .pdf, .data, .item] where provider.hasItemConformingToTypeIdentifier(type.identifier) {
            if type == .data || type == .item, provider.hasItemConformingToTypeIdentifier(UTType.plainText.identifier) {
                break
            }
            if let file = await loadFile(provider, type: type) {
                return SharedPayload(content: .file(file, name: file.lastPathComponent, kind: .file))
            }
        }
        if provider.hasItemConformingToTypeIdentifier(UTType.plainText.identifier),
           let text = await loadText(provider), !text.isEmpty {
            return SharedPayload(content: .text(text))
        }
        return nil
    }

    static func loadURL(_ provider: NSItemProvider) async -> URL? {
        await withCheckedContinuation { continuation in
            provider.loadItem(forTypeIdentifier: UTType.url.identifier, options: nil) { item, _ in
                if let url = item as? URL {
                    continuation.resume(returning: url)
                } else if let data = item as? Data, let url = URL(dataRepresentation: data, relativeTo: nil) {
                    continuation.resume(returning: url)
                } else {
                    continuation.resume(returning: nil)
                }
            }
        }
    }

    static func loadText(_ provider: NSItemProvider) async -> String? {
        await withCheckedContinuation { continuation in
            provider.loadItem(forTypeIdentifier: UTType.plainText.identifier, options: nil) { item, _ in
                if let text = item as? String {
                    continuation.resume(returning: text)
                } else if let data = item as? Data {
                    continuation.resume(returning: String(data: data, encoding: .utf8))
                } else if let url = item as? URL, url.isFileURL {
                    continuation.resume(returning: try? String(contentsOf: url, encoding: .utf8))
                } else {
                    continuation.resume(returning: nil)
                }
            }
        }
    }

    static func loadFile(_ provider: NSItemProvider, type: UTType) async -> URL? {
        let suggested = provider.suggestedName
        return await withCheckedContinuation { continuation in
            provider.loadFileRepresentation(forTypeIdentifier: type.identifier) { url, _ in
                guard let url else {
                    continuation.resume(returning: nil)
                    return
                }
                let folder = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString, isDirectory: true)
                var name = url.lastPathComponent
                if let suggested, !suggested.isEmpty {
                    let ext = url.pathExtension
                    name = (suggested as NSString).pathExtension.isEmpty && !ext.isEmpty ? "\(suggested).\(ext)" : suggested
                }
                let destination = folder.appendingPathComponent(FileNames.sanitized(name))
                do {
                    try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
                    try FileManager.default.copyItem(at: url, to: destination)
                    continuation.resume(returning: destination)
                } catch {
                    continuation.resume(returning: nil)
                }
            }
        }
    }
}
