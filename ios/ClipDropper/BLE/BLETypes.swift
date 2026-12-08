import Foundation
import CoreBluetooth
import ClipKit

enum GATT {
    static var service: CBUUID { CBUUID(string: "26b16ef3-bdc2-4e87-a246-b5f711da04a6") }
    static var info: CBUUID { CBUUID(string: "89c5b021-399b-4a70-808d-e635661cc200") }
    static var rx: CBUUID { CBUUID(string: "9050329b-66fc-4b96-a270-c429cfac879d") }
    static var tx: CBUUID { CBUUID(string: "28aa3bac-a91b-4d3c-956c-f723ec43e818") }
}

enum BLEPower: Sendable, Equatable {
    case unknown
    case off
    case unauthorized
    case unsupported
    case on
}

struct LinkedPC: Sendable, Equatable, Hashable {
    let pcId: Data
    let name: String
}

struct BLESnapshot: Sendable, Equatable {
    var power: BLEPower = .unknown
    var linked: [LinkedPC] = []
    var primary: LinkedPC?
    var busy = false
    var scanning = false
    var pairing = false
}

enum PairingFailure: Sendable, Equatable {
    case timeout
    case rejected(PairFailReason)
    case protocolError
}

enum BLEEvent: Sendable {
    case snapshot(BLESnapshot)
    case authenticated(LinkedPC)
    case disconnected(pcId: Data)
    case received(pcId: Data, message: InnerMessage)
    case wake
    case paired(PairedPC)
    case pairingFailed(PairingFailure)
    case revoked(pcId: Data, unknown: Bool)
    case incomingProgress(pcId: Data, offer: Offer, received: UInt64)
    case incomingFinished(pcId: Data, offer: Offer, file: URL)
    case incomingFailed(pcId: Data, offer: Offer)
}

enum BLEError: Error, Sendable {
    case notConnected
    case disconnected
    case timeout
    case writeFailed
}

struct PendingWrite {
    let data: Data
    let reliable: Bool
    let completion: ((Error?) -> Void)?
}

final class IncomingBlob: @unchecked Sendable {
    var receiver: BlobReceiver
    let handle: FileHandle
    let url: URL
    var reported: UInt64 = 0

    init(receiver: BlobReceiver, handle: FileHandle, url: URL) {
        self.receiver = receiver
        self.handle = handle
        self.url = url
    }
}

final class PeerLink: @unchecked Sendable {
    enum Stage: Equatable {
        case connecting
        case discovering
        case readingInfo
        case subscribing
        case handshaking
        case authenticated
    }

    let peripheral: CBPeripheral
    var stage: Stage = .connecting
    var pcId: Data?
    var pcName: String?
    var isPairing = false
    var info: CBCharacteristic?
    var rx: CBCharacteristic?
    var tx: CBCharacteristic?
    var session: ClientSession
    var reassembler = Reassembler()
    var writes: [PendingWrite] = []
    var awaitingResponse = false
    var lastInbound = Date()
    var handshakeAttempts = 0
    var handshakeTimer: DispatchWorkItem?
    var probing = false
    var incoming: IncomingBlob?

    init(peripheral: CBPeripheral, deviceId: Data) {
        self.peripheral = peripheral
        self.session = ClientSession(deviceId: deviceId)
    }

    var identifier: UUID { peripheral.identifier }
    var isAuthenticated: Bool { stage == .authenticated }

    func reset(deviceId: Data) {
        stage = .connecting
        session = ClientSession(deviceId: deviceId)
        reassembler.reset()
        awaitingResponse = false
        handshakeTimer?.cancel()
        handshakeTimer = nil
        handshakeAttempts = 0
        probing = false
        info = nil
        rx = nil
        tx = nil
        let pending = writes
        writes = []
        for write in pending {
            write.completion?(BLEError.disconnected)
        }
        if let incoming {
            try? incoming.handle.close()
            try? FileManager.default.removeItem(at: incoming.url)
            self.incoming = nil
        }
    }
}

struct PeripheralMap {
    private let key = "peripheralMap"

    func identifier(for pcId: Data) -> UUID? {
        let map = UserDefaults.standard.dictionary(forKey: key) as? [String: String] ?? [:]
        return map[Hex.encode(pcId)].flatMap(UUID.init(uuidString:))
    }

    func set(_ identifier: UUID, for pcId: Data) {
        var map = UserDefaults.standard.dictionary(forKey: key) as? [String: String] ?? [:]
        map[Hex.encode(pcId)] = identifier.uuidString
        UserDefaults.standard.set(map, forKey: key)
    }

    func remove(_ pcId: Data) {
        var map = UserDefaults.standard.dictionary(forKey: key) as? [String: String] ?? [:]
        map[Hex.encode(pcId)] = nil
        UserDefaults.standard.set(map, forKey: key)
    }
}
