import Foundation
import UniformTypeIdentifiers
import ClipKit

enum DirectSendResult: Sendable {
    case sent(pcName: String)
    case queued
}

enum DirectSender {
    static func primaryPC() -> PairedPC? {
        CredentialStore.pairedPCs().first
    }

    static func makeOffer(file: URL, name: String, kind: OfferKind, mime: String) throws -> Offer {
        let digest = try StreamingSHA256.file(at: file)
        return Offer(id: BlobID.random(), kind: kind, name: FileNames.sanitized(name), mime: mime, size: digest.size, sha256: digest.digest)
    }

    static func mime(for name: String, fallback: String = "application/octet-stream") -> String {
        let ext = (name as NSString).pathExtension
        guard !ext.isEmpty, let type = UTType(filenameExtension: ext) else { return fallback }
        return type.preferredMIMEType ?? fallback
    }

    static func sendOverLAN(file: URL, name: String, kind: OfferKind, mime: String, progress: (@Sendable (Int64, Int64) -> Void)? = nil) async throws -> PairedPC {
        guard let pc = primaryPC(), let target = CredentialStore.lanTarget(for: pc) else { throw LANError.unreachable }
        let offer = try makeOffer(file: file, name: name, kind: kind, mime: mime)
        guard offer.size <= TransferPlanner.lanBlobLimit else { throw BlobError.tooLarge }
        try await LANClient.shared.upload(file: file, offer: offer, target: target, progress: progress)
        return pc
    }

    static func sendTextOverLAN(_ text: String) async throws -> PairedPC {
        let url = FileManager.default.temporaryDirectory.appendingPathComponent("\(UUID().uuidString).txt")
        try Data(text.utf8).write(to: url)
        defer { try? FileManager.default.removeItem(at: url) }
        return try await sendOverLAN(file: url, name: "text.txt", kind: .text, mime: "text/plain; charset=utf-8")
    }
}
