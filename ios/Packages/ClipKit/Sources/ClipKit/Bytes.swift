import Foundation

public enum Hex {
    private static let digits = Array("0123456789abcdef".utf8)

    public static func encode<D: DataProtocol>(_ data: D) -> String {
        var out = [UInt8]()
        out.reserveCapacity(data.count * 2)
        for byte in data {
            out.append(digits[Int(byte >> 4)])
            out.append(digits[Int(byte & 0x0F)])
        }
        return String(decoding: out, as: UTF8.self)
    }

    public static func decode(_ string: String) -> Data? {
        let chars = Array(string.utf8)
        guard chars.count % 2 == 0 else { return nil }
        var out = Data(capacity: chars.count / 2)
        var index = 0
        while index < chars.count {
            guard let high = nibble(chars[index]), let low = nibble(chars[index + 1]) else { return nil }
            out.append(high << 4 | low)
            index += 2
        }
        return out
    }

    private static func nibble(_ c: UInt8) -> UInt8? {
        switch c {
        case UInt8(ascii: "0")...UInt8(ascii: "9"): return c - UInt8(ascii: "0")
        case UInt8(ascii: "a")...UInt8(ascii: "f"): return c - UInt8(ascii: "a") + 10
        case UInt8(ascii: "A")...UInt8(ascii: "F"): return c - UInt8(ascii: "A") + 10
        default: return nil
        }
    }
}

public enum Base64URL {
    public static func encode<D: DataProtocol>(_ data: D) -> String {
        Data(data).base64EncodedString()
            .replacingOccurrences(of: "+", with: "-")
            .replacingOccurrences(of: "/", with: "_")
            .replacingOccurrences(of: "=", with: "")
    }

    public static func decode(_ string: String) -> Data? {
        let allowed = Set("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_".utf8)
        guard string.utf8.allSatisfy({ allowed.contains($0) }) else { return nil }
        guard string.utf8.count % 4 != 1 else { return nil }
        var base = string
            .replacingOccurrences(of: "-", with: "+")
            .replacingOccurrences(of: "_", with: "/")
        let pad = (4 - base.utf8.count % 4) % 4
        base += String(repeating: "=", count: pad)
        return Data(base64Encoded: base)
    }
}

public enum ConstantTime {
    public static func equals<A: DataProtocol, B: DataProtocol>(_ a: A, _ b: B) -> Bool {
        let x = Array(a)
        let y = Array(b)
        guard x.count == y.count else { return false }
        var diff: UInt8 = 0
        for i in 0..<x.count {
            diff |= x[i] ^ y[i]
        }
        return diff == 0
    }
}

extension Data {
    init(bigEndian value: UInt64) {
        var be = value.bigEndian
        self = Swift.withUnsafeBytes(of: &be) { Data($0) }
    }

    func readUInt64BE(at offset: Int) -> UInt64 {
        var value: UInt64 = 0
        for i in 0..<8 {
            value = value << 8 | UInt64(self[self.startIndex + offset + i])
        }
        return value
    }

    func slice(_ from: Int, _ count: Int) -> Data {
        let start = startIndex + from
        return Data(self[start..<(start + count)])
    }

    func tail(from: Int) -> Data {
        Data(self[(startIndex + from)...])
    }
}

public struct BlobID: Hashable, Sendable, CustomStringConvertible {
    public static let length = 16
    public let bytes: Data

    public init?(bytes: Data) {
        guard bytes.count == Self.length else { return nil }
        self.bytes = Data(bytes)
    }

    public init?(hex: String) {
        guard hex.utf8.count == Self.length * 2, let data = Hex.decode(hex.lowercased()) else { return nil }
        self.bytes = data
    }

    public static func random() -> BlobID {
        BlobID(bytes: SecureRandom.bytes(length))!
    }

    public var hex: String { Hex.encode(bytes) }
    public var description: String { hex }
}

public enum SecureRandom {
    public static func bytes(_ count: Int) -> Data {
        var generator = SystemRandomNumberGenerator()
        var out = Data(count: count)
        for i in 0..<count {
            out[i] = UInt8.random(in: 0...255, using: &generator)
        }
        return out
    }
}
