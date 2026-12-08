import Foundation
import Testing
@testable import ClipKit

@Suite struct FramingTests {
    @Test func chunkSizeIsCappedAt512() {
        #expect(Framing.chunkSize(mtu: 23) == 19)
        #expect(Framing.chunkSize(mtu: 185) == 181)
        #expect(Framing.chunkSize(mtu: 517) == 511)
        #expect(Framing.chunkSize(mtu: 1024) == 511)
        #expect(Framing.chunkSize(maximumWriteLength: 182) == 181)
    }

    @Test func emptyMessageIsOneLastFragment() throws {
        let fragments = Framing.fragments(of: Data(), chunkSize: 20)
        #expect(fragments == [Data([0x00])])
        var reassembler = Reassembler()
        #expect(try reassembler.append(fragments[0]) == Data())
    }

    @Test func exactMultipleOfChunk() throws {
        let message = Data(repeating: 0xAB, count: 40)
        let fragments = Framing.fragments(of: message, chunkSize: 20)
        #expect(fragments.count == 2)
        #expect(fragments[0].first == 0x01)
        #expect(fragments[1].first == 0x00)
        var reassembler = Reassembler()
        #expect(try reassembler.append(fragments[0]) == nil)
        #expect(try reassembler.append(fragments[1]) == message)
        #expect(reassembler.isIdle)
    }

    @Test func badFragmentFlagIsProtocolError() {
        var reassembler = Reassembler()
        #expect(throws: ProtocolError.badFragmentFlag(0x02)) { try reassembler.append(Data([0x02, 0x00])) }
        #expect(throws: ProtocolError.badFragmentFlag(0xFF)) { try reassembler.append(Data([0xFF])) }
        #expect(throws: ProtocolError.emptyFragment) { try reassembler.append(Data()) }
    }

    @Test func badFlagDropsBuffer() throws {
        var reassembler = Reassembler()
        _ = try reassembler.append(Data([0x01, 0xAA, 0xBB]))
        #expect(throws: ProtocolError.badFragmentFlag(0x07)) { try reassembler.append(Data([0x07])) }
        #expect(reassembler.isIdle)
        #expect(try reassembler.append(Data([0x00, 0xCC])) == Data([0xCC]))
    }

    @Test func oversizeMessageIsProtocolError() throws {
        var reassembler = Reassembler()
        let chunk = Data([0x01]) + Data(repeating: 0, count: 511)
        for _ in 0..<128 {
            #expect(try reassembler.append(chunk) == nil)
        }
        #expect(throws: ProtocolError.messageTooLarge) { try reassembler.append(Data([0x00]) + Data(repeating: 0, count: 129)) }
        #expect(reassembler.isIdle)
    }

    @Test func messageOfExactlyLimitIsAccepted() throws {
        var reassembler = Reassembler()
        let message = Data(repeating: 7, count: Framing.maxMessageSize)
        var result: Data?
        for fragment in Framing.fragments(of: message, chunkSize: 511) {
            result = try reassembler.append(fragment)
        }
        #expect(result == message)
    }

    @Test func innerRoundTrips() throws {
        let id = BlobID.random()
        let offer = Offer(id: id, kind: .file, name: "Rapor \"final\".pdf", mime: "application/pdf", size: 42, sha256: Data(repeating: 1, count: 32))
        let messages: [InnerMessage] = [
            .text("Merhaba"), .offer(offer), .endpoint(Endpoint(hosts: ["192.168.1.2"], port: 8443)), .ping, .pong,
            .ack(id), .blobStart(offer), .blobData(id: id, offset: 8192, bytes: Data([1, 2, 3])), .blobEnd(id),
            .pull(id), .cancel(id)
        ]
        for message in messages {
            #expect(try InnerMessage.decode(message.encoded) == message)
        }
        #expect(try InnerMessage.decode(Data([0x07, 0x01])) == .unknown(0x07))
    }

    @Test func malformedInnerMessagesThrow() {
        #expect(throws: ProtocolError.self) { try InnerMessage.decode(Data([0x02]) + Data("{}".utf8)) }
        #expect(throws: ProtocolError.self) { try InnerMessage.decode(Data([0x06]) + Data("{\"id\":\"zz\"}".utf8)) }
        #expect(throws: ProtocolError.self) { try InnerMessage.decode(Data([0x09, 0x01])) }
        #expect(throws: ProtocolError.self) { try InnerMessage.decode(Data([0x0A, 0x01])) }
        #expect(throws: ProtocolError.self) { try InnerMessage.decode(Data([0x01, 0xFF, 0xFE])) }
        #expect(throws: ProtocolError.self) { try InnerMessage.decode(Data([0x03]) + Data("{\"hosts\":[],\"port\":0}".utf8)) }
    }

    @Test func infoParses() throws {
        let info = try PCInfo.decode(Data("{\"v\":2,\"pc\":\"007e610fc6028a01594cb72f85ab63db\",\"n\":\"EMIR-PC\"}".utf8))
        #expect(info.n == "EMIR-PC")
        #expect(info.pcId == Hex.decode("007e610fc6028a01594cb72f85ab63db"))
        #expect(throws: ProtocolError.self) { try PCInfo.decode(Data("{\"v\":1,\"pc\":\"00\",\"n\":\"x\"}".utf8)) }
    }

    @Test func encodings() {
        #expect(Hex.decode("0aFf") == Data([0x0A, 0xFF]))
        #expect(Hex.decode("abc") == nil)
        #expect(Hex.decode("zz") == nil)
        #expect(Base64URL.encode(Data([0xFB, 0xFF])) == "-_8")
        #expect(Base64URL.decode("-_8") == Data([0xFB, 0xFF]))
        #expect(Base64URL.decode("a+b/") == nil)
        #expect(Base64URL.decode("abcde") == nil)
        #expect(ConstantTime.equals(Data([1, 2]), Data([1, 2])))
        #expect(!ConstantTime.equals(Data([1, 2]), Data([1, 3])))
        #expect(!ConstantTime.equals(Data([1, 2]), Data([1])))
    }
}
