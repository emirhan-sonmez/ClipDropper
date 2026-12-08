import Foundation
import CoreBluetooth
import ClipKit

extension BLECentral: CBCentralManagerDelegate {
    func centralManager(_ central: CBCentralManager, willRestoreState dict: [String: Any]) {
        self.central = central
        let restored = dict[CBCentralManagerRestoredStatePeripheralsKey] as? [CBPeripheral] ?? []
        for peripheral in restored {
            peripheral.delegate = self
            if links[peripheral.identifier] == nil {
                links[peripheral.identifier] = PeerLink(peripheral: peripheral, deviceId: deviceId)
            }
        }
    }

    func centralManagerDidUpdateState(_ central: CBCentralManager) {
        if central.state == .poweredOn {
            for link in links.values {
                switch link.peripheral.state {
                case .connected:
                    if link.stage == .connecting {
                        beginDiscovery(link)
                    }
                case .disconnected:
                    link.reset(deviceId: deviceId)
                    central.connect(link.peripheral, options: nil)
                default:
                    break
                }
            }
            ensureConnections()
        } else {
            isScanning = false
            for link in links.values {
                let wasAuthenticated = link.isAuthenticated
                link.reset(deviceId: deviceId)
                if wasAuthenticated, let pcId = link.pcId {
                    emit(.disconnected(pcId: pcId))
                }
            }
            primary = nil
        }
        emitSnapshot()
    }

    func ensureConnections() {
        guard let central, central.state == .poweredOn else { return }
        for (pcId, _) in pcs where !revoked.contains(pcId) {
            guard let identifier = peripheralMap.identifier(for: pcId), links[identifier] == nil else { continue }
            for peripheral in central.retrievePeripherals(withIdentifiers: [identifier]) {
                connect(peripheral)
            }
        }
        if !pcs.isEmpty || pairingInvite != nil {
            for peripheral in central.retrieveConnectedPeripherals(withServices: [GATT.service]) where links[peripheral.identifier] == nil {
                connect(peripheral)
            }
        }
        for link in links.values where link.peripheral.state == .disconnected && shouldKeep(link) {
            central.connect(link.peripheral, options: nil)
        }
        updateScan()
    }

    func connect(_ peripheral: CBPeripheral) {
        peripheral.delegate = self
        let link = links[peripheral.identifier] ?? PeerLink(peripheral: peripheral, deviceId: deviceId)
        links[peripheral.identifier] = link
        central?.connect(peripheral, options: nil)
    }

    func shouldKeep(_ link: PeerLink) -> Bool {
        if link.isPairing || pairingInvite != nil { return true }
        guard let pcId = link.pcId else {
            return pcs.keys.contains { peripheralMap.identifier(for: $0) == link.identifier }
        }
        return pcs[pcId] != nil && !revoked.contains(pcId)
    }

    func updateScan() {
        guard let central, central.state == .poweredOn else {
            isScanning = false
            return
        }
        let linkedIds = Set(links.values.filter { $0.isAuthenticated }.compactMap(\.pcId))
        let missing = pcs.keys.contains { !revoked.contains($0) && !linkedIds.contains($0) }
        let want = pairingInvite != nil || missing
        if want && !isScanning {
            central.scanForPeripherals(withServices: [GATT.service], options: [CBCentralManagerScanOptionAllowDuplicatesKey: false])
            isScanning = true
        } else if !want && isScanning {
            central.stopScan()
            isScanning = false
        }
        emitSnapshot()
    }

    func centralManager(_ central: CBCentralManager, didDiscover peripheral: CBPeripheral, advertisementData: [String: Any], rssi RSSI: NSNumber) {
        guard links[peripheral.identifier] == nil else { return }
        if pairingInvite == nil, let until = ignored[peripheral.identifier], until > Date() { return }
        connect(peripheral)
    }

    func centralManager(_ central: CBCentralManager, didConnect peripheral: CBPeripheral) {
        guard let link = links[peripheral.identifier] else {
            central.cancelPeripheralConnection(peripheral)
            return
        }
        beginDiscovery(link)
        emitSnapshot()
    }

    func beginDiscovery(_ link: PeerLink) {
        link.reset(deviceId: deviceId)
        link.stage = .discovering
        link.peripheral.delegate = self
        link.peripheral.discoverServices([GATT.service])
    }

    func centralManager(_ central: CBCentralManager, didFailToConnect peripheral: CBPeripheral, error: (any Error)?) {
        handleDisconnect(peripheral)
    }

    func centralManager(_ central: CBCentralManager, didDisconnectPeripheral peripheral: CBPeripheral, error: (any Error)?) {
        handleDisconnect(peripheral)
    }

    func handleDisconnect(_ peripheral: CBPeripheral) {
        guard let link = links[peripheral.identifier] else { return }
        let wasAuthenticated = link.isAuthenticated
        let pcId = link.pcId
        if let incoming = link.incoming, let pcId {
            emit(.incomingFailed(pcId: pcId, offer: incoming.receiver.offer))
        }
        link.reset(deviceId: deviceId)
        if wasAuthenticated, let pcId {
            if primary == pcId { primary = nil }
            resolveWaiters(false) { kind in
                if case .pong(let id) = kind { return id == pcId }
                return false
            }
            emit(.disconnected(pcId: pcId))
        }
        if shouldKeep(link), central?.state == .poweredOn {
            central?.connect(peripheral, options: nil)
        } else {
            links[peripheral.identifier] = nil
        }
        updateScan()
        emitSnapshot()
    }

    func drop(_ link: PeerLink) {
        link.reset(deviceId: deviceId)
        links[link.identifier] = nil
        central?.cancelPeripheralConnection(link.peripheral)
    }

    func ignore(_ link: PeerLink) {
        ignored[link.identifier] = Date().addingTimeInterval(Self.ignoreUnknownFor)
        drop(link)
        updateScan()
    }
}
