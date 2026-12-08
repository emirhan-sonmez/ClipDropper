import Foundation

public struct PairingInvite: Equatable, Sendable {
    public static let scheme = "clipdropper"
    public static let host = "pair"
    public static let version = 2

    public let pcId: Data
    public let pcName: String
    public let pairSecret: Data
    public let certFp: Data

    public init(pcId: Data, pcName: String, pairSecret: Data, certFp: Data) {
        self.pcId = pcId
        self.pcName = pcName
        self.pairSecret = pairSecret
        self.certFp = certFp
    }

    public var pcIdHex: String { Hex.encode(pcId) }

    public var url: String {
        var allowed = CharacterSet.alphanumerics
        allowed.insert(charactersIn: "-._~")
        let name = pcName.addingPercentEncoding(withAllowedCharacters: allowed) ?? ""
        return "\(Self.scheme)://\(Self.host)?v=\(Self.version)&pc=\(pcIdHex)&n=\(name)&s=\(Base64URL.encode(pairSecret))&fp=\(Base64URL.encode(certFp))"
    }

    public static func isPairingURL(_ url: URL) -> Bool {
        url.scheme?.lowercased() == scheme && url.host?.lowercased() == host
    }

    public static func parse(_ string: String) throws -> PairingInvite {
        let trimmed = string.trimmingCharacters(in: .whitespacesAndNewlines)
        guard let components = URLComponents(string: trimmed),
              components.scheme?.lowercased() == scheme,
              components.host?.lowercased() == host else {
            throw InviteError.notClipDropperURL
        }
        var fields: [String: String] = [:]
        for item in components.queryItems ?? [] {
            guard fields[item.name] == nil else { throw InviteError.invalidField(item.name) }
            fields[item.name] = item.value ?? ""
        }
        func field(_ name: String) throws -> String {
            guard let value = fields[name], !value.isEmpty else { throw InviteError.missingField(name) }
            return value
        }
        let version = try field("v")
        guard version == String(Self.version) else { throw InviteError.unsupportedVersion }
        let pcHex = try field("pc")
        guard pcHex.utf8.count == 32, let pcId = Hex.decode(pcHex.lowercased()) else {
            throw InviteError.invalidField("pc")
        }
        let name = try field("n").trimmingCharacters(in: .whitespacesAndNewlines)
        guard !name.isEmpty, name.utf8.count <= 64, !name.unicodeScalars.contains(where: { $0.properties.generalCategory == .control }) else {
            throw InviteError.invalidField("n")
        }
        guard let secret = Base64URL.decode(try field("s")), secret.count == 32 else {
            throw InviteError.invalidField("s")
        }
        guard let fp = Base64URL.decode(try field("fp")), fp.count == 32 else {
            throw InviteError.invalidField("fp")
        }
        return PairingInvite(pcId: pcId, pcName: name, pairSecret: secret, certFp: fp)
    }
}
