import Foundation
@testable import ClipKit

struct Vectors: @unchecked Sendable {
    let root: [String: Any]

    static let shared: Vectors = {
        let url = URL(fileURLWithPath: #filePath)
            .deletingLastPathComponent()
            .deletingLastPathComponent()
            .deletingLastPathComponent()
            .deletingLastPathComponent()
            .deletingLastPathComponent()
            .deletingLastPathComponent()
            .appendingPathComponent("protocol/test-vectors.json")
        let data = try! Data(contentsOf: url)
        return Vectors(root: try! JSONSerialization.jsonObject(with: data) as! [String: Any])
    }()

    func string(_ path: String) -> String {
        var node: Any = root
        for key in path.split(separator: ".") {
            node = (node as! [String: Any])[String(key)]!
        }
        return node as! String
    }

    func hex(_ path: String) -> Data {
        Hex.decode(string(path))!
    }

    func list(_ path: String) -> [Any] {
        var node: Any = root
        for key in path.split(separator: ".") {
            node = (node as! [String: Any])[String(key)]!
        }
        return node as! [Any]
    }

    var pcId: Data { hex("inputs.pcId") }
    var deviceId: Data { hex("inputs.deviceId") }
    var pairSecret: Data { hex("inputs.pairSecret") }
    var deviceKey: Data { hex("inputs.deviceKey") }
    var nonceI: Data { hex("inputs.nonceI") }
    var nonceP: Data { hex("inputs.nonceP") }
    var certFp: Data { hex("inputs.certFp") }
    var deviceName: String { string("inputs.deviceName") }
    var pcName: String { string("inputs.pcName") }

    var invite: PairingInvite {
        PairingInvite(pcId: pcId, pcName: pcName, pairSecret: pairSecret, certFp: certFp)
    }

    func fixedNonce() -> @Sendable () -> Data {
        let value = nonceI
        return { value }
    }
}
