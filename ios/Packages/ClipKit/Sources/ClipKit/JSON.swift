import Foundation

enum CompactJSON {
    static func string(_ value: String) -> String {
        var out = "\""
        for scalar in value.unicodeScalars {
            switch scalar {
            case "\"": out += "\\\""
            case "\\": out += "\\\\"
            case "\n": out += "\\n"
            case "\r": out += "\\r"
            case "\t": out += "\\t"
            case "\u{08}": out += "\\b"
            case "\u{0C}": out += "\\f"
            default:
                if scalar.value < 0x20 {
                    let hex = Hex.encode([UInt8(scalar.value)])
                    out += "\\u00" + hex
                } else {
                    out.unicodeScalars.append(scalar)
                }
            }
        }
        out += "\""
        return out
    }

    static func object(_ pairs: [(String, String)]) -> Data {
        let body = pairs.map { "\(string($0.0)):\($0.1)" }.joined(separator: ",")
        return Data("{\(body)}".utf8)
    }

    static func decode<T: Decodable>(_ type: T.Type, from data: Data) throws -> T {
        do {
            return try JSONDecoder().decode(type, from: data)
        } catch {
            throw ProtocolError.malformed("json")
        }
    }
}

public enum OfferKind: String, Codable, Sendable, CaseIterable {
    case text
    case image
    case file
}

public struct Offer: Equatable, Sendable, Codable {
    public let id: BlobID
    public let kind: OfferKind
    public let name: String
    public let mime: String
    public let size: UInt64
    public let sha256: Data

    public init(id: BlobID, kind: OfferKind, name: String, mime: String, size: UInt64, sha256: Data) {
        self.id = id
        self.kind = kind
        self.name = name
        self.mime = mime
        self.size = size
        self.sha256 = sha256
    }

    enum CodingKeys: String, CodingKey {
        case id, kind, name, mime, size, sha256
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        guard let id = BlobID(hex: try c.decode(String.self, forKey: .id)) else {
            throw ProtocolError.malformed("offer.id")
        }
        guard let digest = Base64URL.decode(try c.decode(String.self, forKey: .sha256)), digest.count == 32 else {
            throw ProtocolError.malformed("offer.sha256")
        }
        self.id = id
        self.kind = try c.decode(OfferKind.self, forKey: .kind)
        self.name = try c.decodeIfPresent(String.self, forKey: .name) ?? ""
        self.mime = try c.decodeIfPresent(String.self, forKey: .mime) ?? "application/octet-stream"
        self.size = try c.decode(UInt64.self, forKey: .size)
        self.sha256 = digest
    }

    public func encode(to encoder: Encoder) throws {
        var c = encoder.container(keyedBy: CodingKeys.self)
        try c.encode(id.hex, forKey: .id)
        try c.encode(kind, forKey: .kind)
        try c.encode(name, forKey: .name)
        try c.encode(mime, forKey: .mime)
        try c.encode(size, forKey: .size)
        try c.encode(Base64URL.encode(sha256), forKey: .sha256)
    }

    public var json: Data {
        CompactJSON.object([
            ("id", CompactJSON.string(id.hex)),
            ("kind", CompactJSON.string(kind.rawValue)),
            ("name", CompactJSON.string(name)),
            ("mime", CompactJSON.string(mime)),
            ("size", String(size)),
            ("sha256", CompactJSON.string(Base64URL.encode(sha256)))
        ])
    }

    public static func decode(_ data: Data) throws -> Offer {
        try CompactJSON.decode(Offer.self, from: data)
    }
}

public struct Endpoint: Equatable, Sendable, Codable {
    public let hosts: [String]
    public let port: Int

    public init(hosts: [String], port: Int) {
        self.hosts = hosts
        self.port = port
    }

    public var json: Data {
        let list = "[" + hosts.map(CompactJSON.string).joined(separator: ",") + "]"
        return CompactJSON.object([("hosts", list), ("port", String(port))])
    }

    public static func decode(_ data: Data) throws -> Endpoint {
        let value = try CompactJSON.decode(Endpoint.self, from: data)
        guard (1...65_535).contains(value.port) else { throw ProtocolError.malformed("endpoint.port") }
        let hosts = value.hosts.filter { !$0.isEmpty && $0.utf8.count <= 255 }
        return Endpoint(hosts: hosts, port: value.port)
    }
}

struct IDRef: Codable {
    let id: String

    static func encode(_ id: BlobID) -> Data {
        CompactJSON.object([("id", CompactJSON.string(id.hex))])
    }

    static func decode(_ data: Data) throws -> BlobID {
        let ref = try CompactJSON.decode(IDRef.self, from: data)
        guard let id = BlobID(hex: ref.id) else { throw ProtocolError.malformed("id") }
        return id
    }
}

public struct PCInfo: Equatable, Sendable, Codable {
    public let v: Int
    public let pc: String
    public let n: String

    public init(v: Int, pc: String, n: String) {
        self.v = v
        self.pc = pc
        self.n = n
    }

    public var pcId: Data? {
        guard pc.utf8.count == 32 else { return nil }
        return Hex.decode(pc.lowercased())
    }

    public static func decode(_ data: Data) throws -> PCInfo {
        let info = try CompactJSON.decode(PCInfo.self, from: data)
        guard info.v == 2, info.pcId != nil else { throw ProtocolError.malformed("info") }
        return info
    }
}
