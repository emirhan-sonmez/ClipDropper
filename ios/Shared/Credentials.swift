import Foundation
import ClipKit

struct PairedPC: Codable, Hashable, Sendable, Identifiable {
    let pcId: Data
    var pcName: String
    let certFp: Data
    let deviceKey: Data
    let pairedAt: Date

    var id: String { Hex.encode(pcId) }
}

struct StoredEndpoint: Codable, Hashable, Sendable {
    let hosts: [String]
    let port: Int
    let updatedAt: Date
}

enum CredentialStore {
    private static let pcs = Keychain(service: "com.emirhansonmez.clipdropper.pc")
    private static let device = Keychain(service: "com.emirhansonmez.clipdropper.device")
    private static let endpoints = Keychain(service: "com.emirhansonmez.clipdropper.endpoint")
    private static let lock = NSLock()

    static func deviceId() -> Data {
        lock.lock()
        defer { lock.unlock() }
        if let existing = device.read("deviceId"), existing.count == 16 {
            return existing
        }
        let fresh = SecureRandom.bytes(16)
        device.write(fresh, account: "deviceId")
        return fresh
    }

    static func pairedPCs() -> [PairedPC] {
        pcs.accounts()
            .compactMap { pcs.read($0) }
            .compactMap { try? JSONDecoder().decode(PairedPC.self, from: $0) }
            .sorted { $0.pairedAt > $1.pairedAt }
    }

    static func pc(_ pcId: Data) -> PairedPC? {
        pcs.read(Hex.encode(pcId)).flatMap { try? JSONDecoder().decode(PairedPC.self, from: $0) }
    }

    static func save(_ pc: PairedPC) {
        guard let data = try? JSONEncoder().encode(pc) else { return }
        pcs.write(data, account: pc.id)
    }

    static func remove(_ pcId: Data) {
        pcs.delete(Hex.encode(pcId))
        endpoints.delete(Hex.encode(pcId))
    }

    static func endpoint(for pcId: Data) -> StoredEndpoint? {
        endpoints.read(Hex.encode(pcId)).flatMap { try? JSONDecoder().decode(StoredEndpoint.self, from: $0) }
    }

    static func saveEndpoint(_ endpoint: Endpoint, for pcId: Data) {
        let stored = StoredEndpoint(hosts: endpoint.hosts, port: endpoint.port, updatedAt: Date())
        guard let data = try? JSONEncoder().encode(stored) else { return }
        endpoints.write(data, account: Hex.encode(pcId))
    }

    static func lanTarget(for pc: PairedPC) -> LANTarget? {
        guard let endpoint = endpoint(for: pc.pcId), !endpoint.hosts.isEmpty else { return nil }
        return LANTarget(
            pcId: pc.pcId,
            hosts: endpoint.hosts,
            port: endpoint.port,
            certFp: pc.certFp,
            authorization: HTTPAuth.authorization(deviceId: deviceId(), deviceKey: pc.deviceKey)
        )
    }
}
