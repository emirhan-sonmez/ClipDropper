import Foundation

public enum Framing {
    public static let maxMessageSize = 65_536
    public static let maxATTPayload = 512
    public static let moreFlag: UInt8 = 0x01
    public static let lastFlag: UInt8 = 0x00

    public static func chunkSize(mtu: Int) -> Int {
        chunkSize(maximumWriteLength: mtu - 3)
    }

    public static func chunkSize(maximumWriteLength: Int) -> Int {
        max(1, min(maximumWriteLength, maxATTPayload) - 1)
    }

    public static func fragments(of message: Data, chunkSize: Int) -> [Data] {
        precondition(chunkSize > 0)
        guard !message.isEmpty else { return [Data([lastFlag])] }
        var result: [Data] = []
        var offset = message.startIndex
        while offset < message.endIndex {
            let end = min(offset + chunkSize, message.endIndex)
            var fragment = Data(capacity: end - offset + 1)
            fragment.append(end < message.endIndex ? moreFlag : lastFlag)
            fragment.append(message[offset..<end])
            result.append(fragment)
            offset = end
        }
        return result
    }
}

public struct Reassembler: Sendable {
    private var buffer = Data()
    public let limit: Int

    public init(limit: Int = Framing.maxMessageSize) {
        self.limit = limit
    }

    public var isIdle: Bool { buffer.isEmpty }

    public mutating func reset() {
        buffer = Data()
    }

    public mutating func append(_ fragment: Data) throws -> Data? {
        guard let flag = fragment.first else {
            reset()
            throw ProtocolError.emptyFragment
        }
        guard flag == Framing.moreFlag || flag == Framing.lastFlag else {
            reset()
            throw ProtocolError.badFragmentFlag(flag)
        }
        let chunk = fragment.dropFirst()
        guard buffer.count + chunk.count <= limit else {
            reset()
            throw ProtocolError.messageTooLarge
        }
        buffer.append(contentsOf: chunk)
        guard flag == Framing.lastFlag else { return nil }
        let message = buffer
        buffer = Data()
        return message
    }
}
