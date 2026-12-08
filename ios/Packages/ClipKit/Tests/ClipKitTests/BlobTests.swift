import Foundation
import Testing
@testable import ClipKit

@Suite struct BlobTests {
    func offer(for data: Data, kind: OfferKind = .file) -> Offer {
        Offer(id: BlobID.random(), kind: kind, name: "a.bin", mime: "application/octet-stream", size: UInt64(data.count), sha256: CD2Crypto.sha256(data))
    }

    func send(_ data: Data, offer: Offer) throws -> [InnerMessage] {
        var sender = BlobSender(offer: offer)
        var cursor = 0
        var out: [InnerMessage] = []
        while let message = try sender.next(read: { count in
            let end = min(cursor + count, data.count)
            defer { cursor = end }
            return data.subdata(in: cursor..<end)
        }) {
            out.append(message)
        }
        return out
    }

    @Test func senderAndReceiverRoundTrip() throws {
        let data = Data((0..<20_000).map { UInt8($0 % 251) })
        let o = offer(for: data)
        let messages = try send(data, offer: o)
        #expect(messages.count == 1 + 3 + 1)
        #expect(messages.first == .blobStart(o))
        #expect(messages.last == .blobEnd(o.id))
        var receiver = try BlobReceiver(offer: o)
        var assembled = Data()
        for message in messages {
            let wire = try InnerMessage.decode(message.encoded)
            if case .blobData(let id, let offset, let bytes) = wire {
                #expect(bytes.count <= 8192)
                try receiver.accept(id: id, offset: offset, bytes: bytes)
                assembled.append(bytes)
            }
            if case .blobEnd(let id) = wire {
                try receiver.finish(id: id)
            }
        }
        #expect(assembled == data)
        #expect(receiver.progress == 1)
    }

    @Test func emptyBlob() throws {
        let o = offer(for: Data())
        let messages = try send(Data(), offer: o)
        #expect(messages == [.blobStart(o), .blobEnd(o.id)])
        let receiver = try BlobReceiver(offer: o)
        try receiver.finish(id: o.id)
    }

    @Test func hashMismatchIsDetected() throws {
        let data = Data(repeating: 1, count: 100)
        let o = Offer(id: BlobID.random(), kind: .image, name: "x.png", mime: "image/png", size: 100, sha256: Data(repeating: 0, count: 32))
        var receiver = try BlobReceiver(offer: o)
        try receiver.accept(id: o.id, offset: 0, bytes: data)
        #expect(throws: BlobError.hashMismatch) { try receiver.finish(id: o.id) }
    }

    @Test func outOfOrderAndOverflowAndWrongID() throws {
        let data = Data(repeating: 2, count: 10)
        let o = offer(for: data)
        var receiver = try BlobReceiver(offer: o)
        #expect(throws: BlobError.badOffset) { try receiver.accept(id: o.id, offset: 5, bytes: data.prefix(5)) }
        #expect(throws: BlobError.unexpectedID) { try receiver.accept(id: BlobID.random(), offset: 0, bytes: data) }
        #expect(throws: BlobError.overflow) { try receiver.accept(id: o.id, offset: 0, bytes: data + Data([1])) }
        try receiver.accept(id: o.id, offset: 0, bytes: data.prefix(4))
        #expect(throws: BlobError.sizeMismatch) { try receiver.finish(id: o.id) }
        #expect(throws: BlobError.overflow) { try receiver.accept(id: o.id, offset: 4, bytes: Data(count: 8193)) }
    }

    @Test func receiverRejectsAboveFiftyMegabytes() {
        let o = Offer(id: BlobID.random(), kind: .file, name: "big", mime: "application/octet-stream", size: TransferPlanner.bleBlobLimit + 1, sha256: Data(count: 32))
        #expect(throws: BlobError.tooLarge) { try BlobReceiver(offer: o) }
    }

    @Test func senderDetectsShortSource() throws {
        let o = Offer(id: BlobID.random(), kind: .file, name: "f", mime: "application/octet-stream", size: 10, sha256: Data(count: 32))
        var sender = BlobSender(offer: o)
        _ = try sender.next(read: { _ in Data() })
        #expect(throws: BlobError.sizeMismatch) { try sender.next(read: { _ in Data() }) }
    }

    @Test func routes() {
        #expect(TransferPlanner.route(forText: String(repeating: "a", count: 4096)) == .inlineText)
        #expect(TransferPlanner.route(forText: String(repeating: "a", count: 4097)) == .lanThenBLE)
        #expect(TransferPlanner.route(kind: .image, size: 10) == .lanThenBLE)
        #expect(TransferPlanner.route(kind: .file, size: TransferPlanner.bleBlobLimit) == .lanThenBLE)
        #expect(TransferPlanner.route(kind: .file, size: TransferPlanner.bleBlobLimit + 1) == .lanOnly)
        #expect(TransferPlanner.route(kind: .file, size: TransferPlanner.lanBlobLimit + 1) == .tooLarge)
    }

    @Test func fileNames() {
        #expect(FileNames.sanitized("../../etc/passwd") == "passwd")
        #expect(FileNames.sanitized("C:\\Users\\a\\b?.txt") == "b.txt")
        #expect(FileNames.sanitized("  ") == "file")
        #expect(FileNames.sanitized("..") == "file")
        let existing: Set<String> = ["a.txt", "a (2).txt", "b"]
        #expect(FileNames.unique("a.txt", existing: existing.contains) == "a (3).txt")
        #expect(FileNames.unique("b", existing: existing.contains) == "b (2)")
        #expect(FileNames.unique("c.txt", existing: existing.contains) == "c.txt")
    }

    @Test func streamingHashMatchesOneShot() throws {
        let data = Data((0..<3_000_000).map { UInt8($0 % 256) })
        let url = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try data.write(to: url)
        defer { try? FileManager.default.removeItem(at: url) }
        let result = try StreamingSHA256.file(at: url)
        #expect(result.size == 3_000_000)
        #expect(result.digest == CD2Crypto.sha256(data))
    }
}
