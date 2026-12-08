import Foundation

public enum TransferRoute: Equatable, Sendable {
    case inlineText
    case lanThenBLE
    case lanOnly
    case tooLarge
}

public enum TransferPlanner {
    public static let inlineTextLimit = 4096
    public static let bleBlobLimit: UInt64 = 50 * 1024 * 1024
    public static let lanBlobLimit: UInt64 = 4 * 1024 * 1024 * 1024
    public static let blobChunkSize = 8192

    public static func route(forText text: String) -> TransferRoute {
        let size = UInt64(text.utf8.count)
        if size <= UInt64(inlineTextLimit) { return .inlineText }
        return route(kind: .text, size: size)
    }

    public static func route(kind: OfferKind, size: UInt64) -> TransferRoute {
        if kind == .text && size <= UInt64(inlineTextLimit) { return .inlineText }
        if size > lanBlobLimit { return .tooLarge }
        if size > bleBlobLimit { return .lanOnly }
        return .lanThenBLE
    }

    public static func canPullOverBLE(_ offer: Offer) -> Bool {
        offer.size <= bleBlobLimit
    }
}

public struct BlobSender: Sendable {
    public let offer: Offer
    public private(set) var offset: UInt64 = 0
    private var started = false
    private var finished = false

    public init(offer: Offer) {
        self.offer = offer
    }

    public var isFinished: Bool { finished }

    public mutating func next(read: (Int) throws -> Data) throws -> InnerMessage? {
        if finished { return nil }
        if !started {
            started = true
            return .blobStart(offer)
        }
        let remaining = offer.size - offset
        if remaining == 0 {
            finished = true
            return .blobEnd(offer.id)
        }
        let want = Int(min(UInt64(TransferPlanner.blobChunkSize), remaining))
        let chunk = try read(want)
        guard !chunk.isEmpty else { throw BlobError.sizeMismatch }
        guard chunk.count <= want else { throw BlobError.overflow }
        let message = InnerMessage.blobData(id: offer.id, offset: offset, bytes: chunk)
        offset += UInt64(chunk.count)
        return message
    }
}

public struct BlobReceiver: Sendable {
    public let offer: Offer
    public private(set) var received: UInt64 = 0
    private var hasher = StreamingSHA256()

    public init(offer: Offer, limit: UInt64 = TransferPlanner.bleBlobLimit) throws {
        guard offer.size <= limit else { throw BlobError.tooLarge }
        self.offer = offer
    }

    public var progress: Double {
        offer.size == 0 ? 1 : Double(received) / Double(offer.size)
    }

    public mutating func accept(id: BlobID, offset: UInt64, bytes: Data) throws {
        guard id == offer.id else { throw BlobError.unexpectedID }
        guard offset == received else { throw BlobError.badOffset }
        guard bytes.count <= TransferPlanner.blobChunkSize else { throw BlobError.overflow }
        guard received + UInt64(bytes.count) <= offer.size else { throw BlobError.overflow }
        hasher.update(bytes)
        received += UInt64(bytes.count)
    }

    public func finish(id: BlobID) throws {
        guard id == offer.id else { throw BlobError.unexpectedID }
        guard received == offer.size else { throw BlobError.sizeMismatch }
        guard ConstantTime.equals(hasher.finalize(), offer.sha256) else { throw BlobError.hashMismatch }
    }
}

public enum FileNames {
    public static func sanitized(_ name: String, fallback: String = "file") -> String {
        let base = name.split(whereSeparator: { $0 == "/" || $0 == "\\" }).last.map(String.init) ?? ""
        let invalid = CharacterSet(charactersIn: ":*?\"<>|").union(.controlCharacters)
        var cleaned = String(String.UnicodeScalarView(base.unicodeScalars.filter { !invalid.contains($0) }))
        cleaned = cleaned.trimmingCharacters(in: .whitespacesAndNewlines.union(CharacterSet(charactersIn: ".")))
        if cleaned.isEmpty { cleaned = fallback }
        if cleaned.utf8.count > 200 {
            var truncated = ""
            for character in cleaned {
                if truncated.utf8.count + String(character).utf8.count > 200 { break }
                truncated.append(character)
            }
            cleaned = truncated
        }
        return cleaned
    }

    public static func unique(_ name: String, existing: (String) -> Bool) -> String {
        guard existing(name) else { return name }
        let ns = name as NSString
        let ext = ns.pathExtension
        let stem = ns.deletingPathExtension
        var index = 2
        while true {
            let candidate = ext.isEmpty ? "\(stem) (\(index))" : "\(stem) (\(index)).\(ext)"
            if !existing(candidate) { return candidate }
            index += 1
        }
    }
}
