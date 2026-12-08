import Foundation
import CoreBluetooth
import ClipKit

final class BLECentral: NSObject, @unchecked Sendable {
    static let restoreIdentifier = "com.emirhansonmez.clipdropper.central"
    static let handshakeTimeout: TimeInterval = 5
    static let pairingTimeout: TimeInterval = 60
    static let ignoreUnknownFor: TimeInterval = 600

    enum WaitKind {
        case pong(Data)
        case ack(BlobID)
        case connection
    }

    struct Waiter {
        let kind: WaitKind
        let resolve: (Bool) -> Void
    }

    let events: AsyncStream<BLEEvent>
    let queue = DispatchQueue(label: "com.emirhansonmez.clipdropper.ble", qos: .userInitiated)

    let continuation: AsyncStream<BLEEvent>.Continuation
    var central: CBCentralManager?
    var links: [UUID: PeerLink] = [:]
    var pcs: [Data: PairedPC] = [:]
    var revoked: Set<Data> = []
    var ignored: [UUID: Date] = [:]
    var deviceId = Data(count: 16)
    var deviceName = "iPhone"
    var pairingInvite: PairingInvite?
    var pairingDeadline: DispatchWorkItem?
    var primary: Data?
    var waiters: [UUID: Waiter] = [:]
    var lastSnapshot = BLESnapshot()
    var isScanning = false
    let peripheralMap = PeripheralMap()

    override init() {
        let (stream, continuation) = AsyncStream.makeStream(of: BLEEvent.self, bufferingPolicy: .unbounded)
        self.events = stream
        self.continuation = continuation
        super.init()
    }

    func start(deviceId: Data, deviceName: String, pcs: [PairedPC]) {
        queue.async {
            self.deviceId = deviceId
            self.deviceName = deviceName
            self.pcs = Dictionary(pcs.map { ($0.pcId, $0) }, uniquingKeysWith: { a, _ in a })
            guard self.central == nil else { return }
            self.central = CBCentralManager(delegate: self, queue: self.queue, options: [
                CBCentralManagerOptionRestoreIdentifierKey: Self.restoreIdentifier,
                CBCentralManagerOptionShowPowerAlertKey: false
            ])
        }
    }

    func update(pcs list: [PairedPC]) {
        queue.async {
            let fresh = Dictionary(list.map { ($0.pcId, $0) }, uniquingKeysWith: { a, _ in a })
            let removed = Set(self.pcs.keys).subtracting(fresh.keys)
            self.pcs = fresh
            for pcId in removed {
                self.revoked.remove(pcId)
                self.peripheralMap.remove(pcId)
                for link in self.links.values where link.pcId == pcId {
                    self.drop(link)
                }
            }
            self.ensureConnections()
        }
    }

    func pair(_ invite: PairingInvite) {
        queue.async {
            self.pairingDeadline?.cancel()
            self.pairingInvite = invite
            self.revoked.remove(invite.pcId)
            let deadline = DispatchWorkItem { [weak self] in
                guard let self, self.pairingInvite != nil else { return }
                self.finishPairing()
                self.emit(.pairingFailed(.timeout))
            }
            self.pairingDeadline = deadline
            self.queue.asyncAfter(deadline: .now() + Self.pairingTimeout, execute: deadline)
            for link in self.links.values where link.pcId == invite.pcId {
                if link.isAuthenticated || link.stage == .handshaking {
                    self.central?.cancelPeripheralConnection(link.peripheral)
                } else if link.stage == .subscribing || link.stage == .readingInfo {
                    link.isPairing = true
                }
            }
            self.ensureConnections()
            self.emitSnapshot()
        }
    }

    func cancelPairing() {
        queue.async {
            self.finishPairing()
            self.emitSnapshot()
        }
    }

    func finishPairing() {
        pairingDeadline?.cancel()
        pairingDeadline = nil
        pairingInvite = nil
        for link in links.values where link.isPairing {
            link.isPairing = false
            if let pcId = link.pcId, pcs[pcId] == nil {
                drop(link)
            }
        }
        updateScan()
    }

    func checkHealth() {
        queue.async {
            self.ensureConnections()
            for link in self.links.values where link.isAuthenticated && !link.probing {
                guard Date().timeIntervalSince(link.lastInbound) > 20 else { continue }
                self.probe(link)
            }
        }
    }

    func probe(_ link: PeerLink) {
        guard let pcId = link.pcId else { return }
        link.probing = true
        addWaiter(.pong(pcId), timeout: 6) { [weak self, weak link] alive in
            guard let self, let link else { return }
            link.probing = false
            if !alive, link.isAuthenticated, link.pcId == pcId {
                self.central?.cancelPeripheralConnection(link.peripheral)
            }
        }
        enqueueSealed(.ping, link: link, completion: nil)
    }

    func send(_ message: InnerMessage, to pcId: Data? = nil) async throws {
        try await withCheckedThrowingContinuation { (continuation: CheckedContinuation<Void, Error>) in
            queue.async {
                guard let link = self.authenticatedLink(pcId) else {
                    continuation.resume(throwing: BLEError.notConnected)
                    return
                }
                self.enqueueSealed(message, link: link) { error in
                    if let error {
                        continuation.resume(throwing: error)
                    } else {
                        continuation.resume()
                    }
                }
            }
        }
    }

    func roundTrip(to pcId: Data? = nil, timeout: TimeInterval = 6) async -> Bool {
        await withCheckedContinuation { (continuation: CheckedContinuation<Bool, Never>) in
            queue.async {
                guard let link = self.authenticatedLink(pcId), let id = link.pcId else {
                    continuation.resume(returning: false)
                    return
                }
                self.addWaiter(.pong(id), timeout: timeout) { continuation.resume(returning: $0) }
                self.enqueueSealed(.ping, link: link, completion: nil)
            }
        }
    }

    func waitForAck(_ id: BlobID, timeout: TimeInterval) async -> Bool {
        await withCheckedContinuation { (continuation: CheckedContinuation<Bool, Never>) in
            queue.async {
                self.addWaiter(.ack(id), timeout: timeout) { continuation.resume(returning: $0) }
            }
        }
    }

    func waitForConnection(timeout: TimeInterval) async -> LinkedPC? {
        let ready = await withCheckedContinuation { (continuation: CheckedContinuation<Bool, Never>) in
            queue.async {
                if self.authenticatedLink(nil) != nil {
                    continuation.resume(returning: true)
                    return
                }
                self.ensureConnections()
                self.addWaiter(.connection, timeout: timeout) { continuation.resume(returning: $0) }
            }
        }
        guard ready else { return nil }
        return queue.sync { lastSnapshot.primary ?? currentPrimary() }
    }

    func currentPrimary() -> LinkedPC? {
        guard let link = authenticatedLink(nil), let pcId = link.pcId else { return nil }
        return LinkedPC(pcId: pcId, name: link.pcName ?? pcs[pcId]?.pcName ?? "PC")
    }

    func authenticatedLink(_ pcId: Data?) -> PeerLink? {
        let ready = links.values.filter { $0.isAuthenticated }
        if let pcId {
            return ready.first { $0.pcId == pcId }
        }
        if let primary, let link = ready.first(where: { $0.pcId == primary }) {
            return link
        }
        return ready.first
    }

    func addWaiter(_ kind: WaitKind, timeout: TimeInterval, resolve: @escaping (Bool) -> Void) {
        let token = UUID()
        waiters[token] = Waiter(kind: kind, resolve: resolve)
        queue.asyncAfter(deadline: .now() + timeout) { [weak self] in
            guard let self, let waiter = self.waiters.removeValue(forKey: token) else { return }
            waiter.resolve(false)
        }
    }

    func resolveWaiters(_ value: Bool, where matches: (WaitKind) -> Bool) {
        let matching = waiters.filter { matches($0.value.kind) }
        for (token, waiter) in matching {
            waiters[token] = nil
            waiter.resolve(value)
        }
    }

    func emit(_ event: BLEEvent) {
        continuation.yield(event)
    }

    func emitSnapshot() {
        var snapshot = BLESnapshot()
        switch central?.state {
        case .poweredOn: snapshot.power = .on
        case .poweredOff: snapshot.power = .off
        case .unauthorized: snapshot.power = .unauthorized
        case .unsupported: snapshot.power = .unsupported
        default: snapshot.power = .unknown
        }
        snapshot.linked = links.values
            .filter { $0.isAuthenticated }
            .compactMap { link in link.pcId.map { LinkedPC(pcId: $0, name: link.pcName ?? pcs[$0]?.pcName ?? "PC") } }
            .sorted { $0.name < $1.name }
        snapshot.primary = currentPrimary()
        snapshot.busy = links.values.contains { link in
            guard !link.isAuthenticated, link.peripheral.state != .disconnected else { return false }
            if link.isPairing { return true }
            guard let pcId = link.pcId else { return false }
            return pcs[pcId] != nil
        }
        snapshot.scanning = isScanning
        snapshot.pairing = pairingInvite != nil
        guard snapshot != lastSnapshot else { return }
        lastSnapshot = snapshot
        emit(.snapshot(snapshot))
    }
}
