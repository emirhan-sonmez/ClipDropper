import Foundation

public enum MessageType: UInt8, Sendable {
    case hello = 0x01
    case challenge = 0x02
    case unknownDevice = 0x03
    case auth = 0x04
    case welcome = 0x05
    case denied = 0x06
    case pair = 0x10
    case pairOK = 0x11
    case pairFail = 0x12
    case sealed = 0x20
}

public enum PairFailReason: Equatable, Sendable {
    case noActivePairing
    case badProof
    case rateLimited
    case other(UInt8)

    init(code: UInt8) {
        switch code {
        case 1: self = .noActivePairing
        case 2: self = .badProof
        case 3: self = .rateLimited
        default: self = .other(code)
        }
    }
}

public enum OuterMessage {
    public static let nonceLength = 16
    public static let idLength = 16
    public static let macLength = 32
    public static let sealedKeyLength = 48
    public static let maxDeviceNameBytes = 64

    public static func hello(deviceId: Data, nonceI: Data) -> Data {
        Data([MessageType.hello.rawValue]) + deviceId + nonceI
    }

    public static func challenge(nonceP: Data) -> Data {
        Data([MessageType.challenge.rawValue]) + nonceP
    }

    public static func auth(mac: Data) -> Data {
        Data([MessageType.auth.rawValue]) + mac
    }

    public static func welcome(mac: Data) -> Data {
        Data([MessageType.welcome.rawValue]) + mac
    }

    public static func pair(deviceId: Data, nonceI: Data, proof: Data, deviceName: String) -> Data {
        Data([MessageType.pair.rawValue]) + deviceId + nonceI + proof + Data(truncatedName(deviceName).utf8)
    }

    public static func pairOK(nonceP: Data, sealedKey: Data) -> Data {
        Data([MessageType.pairOK.rawValue]) + nonceP + sealedKey
    }

    public static func truncatedName(_ name: String) -> String {
        var result = ""
        var bytes = 0
        for character in name {
            let length = String(character).utf8.count
            if bytes + length > maxDeviceNameBytes { break }
            result.append(character)
            bytes += length
        }
        return result
    }
}

public enum InnerType: UInt8, Sendable {
    case text = 0x01
    case offer = 0x02
    case endpoint = 0x03
    case ping = 0x04
    case pong = 0x05
    case ack = 0x06
    case blobStart = 0x08
    case blobData = 0x09
    case blobEnd = 0x0A
    case pull = 0x0B
    case cancel = 0x0C
}

public enum InnerMessage: Equatable, Sendable {
    case text(String)
    case offer(Offer)
    case endpoint(Endpoint)
    case ping
    case pong
    case ack(BlobID)
    case blobStart(Offer)
    case blobData(id: BlobID, offset: UInt64, bytes: Data)
    case blobEnd(BlobID)
    case pull(BlobID)
    case cancel(BlobID)
    case unknown(UInt8)

    public var encoded: Data {
        switch self {
        case .text(let text): return frame(.text, Data(text.utf8))
        case .offer(let offer): return frame(.offer, offer.json)
        case .endpoint(let endpoint): return frame(.endpoint, endpoint.json)
        case .ping: return frame(.ping, Data())
        case .pong: return frame(.pong, Data())
        case .ack(let id): return frame(.ack, IDRef.encode(id))
        case .blobStart(let offer): return frame(.blobStart, offer.json)
        case .blobData(let id, let offset, let bytes): return frame(.blobData, id.bytes + Data(bigEndian: offset) + bytes)
        case .blobEnd(let id): return frame(.blobEnd, id.bytes)
        case .pull(let id): return frame(.pull, IDRef.encode(id))
        case .cancel(let id): return frame(.cancel, IDRef.encode(id))
        case .unknown(let type): return Data([type])
        }
    }

    private func frame(_ type: InnerType, _ body: Data) -> Data {
        Data([type.rawValue]) + body
    }

    public static func decode(_ data: Data) throws -> InnerMessage {
        guard let first = data.first else { throw ProtocolError.emptyMessage }
        let body = data.tail(from: 1)
        guard let type = InnerType(rawValue: first) else { return .unknown(first) }
        switch type {
        case .text:
            guard let text = String(data: body, encoding: .utf8) else { throw ProtocolError.malformed("text") }
            return .text(text)
        case .offer: return .offer(try Offer.decode(body))
        case .endpoint: return .endpoint(try Endpoint.decode(body))
        case .ping: return .ping
        case .pong: return .pong
        case .ack: return .ack(try IDRef.decode(body))
        case .blobStart: return .blobStart(try Offer.decode(body))
        case .blobData:
            guard body.count >= BlobID.length + 8, let id = BlobID(bytes: body.slice(0, BlobID.length)) else {
                throw ProtocolError.malformed("blobData")
            }
            let offset = body.readUInt64BE(at: BlobID.length)
            return .blobData(id: id, offset: offset, bytes: body.tail(from: BlobID.length + 8))
        case .blobEnd:
            guard body.count == BlobID.length, let id = BlobID(bytes: body) else { throw ProtocolError.malformed("blobEnd") }
            return .blobEnd(id)
        case .pull: return .pull(try IDRef.decode(body))
        case .cancel: return .cancel(try IDRef.decode(body))
        }
    }
}
