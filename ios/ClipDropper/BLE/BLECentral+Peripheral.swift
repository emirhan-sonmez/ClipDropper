import Foundation
import CoreBluetooth
import ClipKit

extension BLECentral: CBPeripheralDelegate {
    func link(for peripheral: CBPeripheral) -> PeerLink? {
        links[peripheral.identifier]
    }

    func peripheral(_ peripheral: CBPeripheral, didDiscoverServices error: (any Error)?) {
        guard let link = link(for: peripheral) else { return }
        guard error == nil, let service = peripheral.services?.first(where: { $0.uuid == GATT.service }) else {
            central?.cancelPeripheralConnection(peripheral)
            return
        }
        peripheral.discoverCharacteristics([GATT.info, GATT.rx, GATT.tx], for: service)
        link.stage = .discovering
    }

    func peripheral(_ peripheral: CBPeripheral, didModifyServices invalidatedServices: [CBService]) {
        guard let link = link(for: peripheral), invalidatedServices.contains(where: { $0.uuid == GATT.service }) else { return }
        let wasAuthenticated = link.isAuthenticated
        if wasAuthenticated, let pcId = link.pcId {
            if primary == pcId { primary = nil }
            emit(.disconnected(pcId: pcId))
        }
        beginDiscovery(link)
        emitSnapshot()
    }

    func peripheral(_ peripheral: CBPeripheral, didDiscoverCharacteristicsFor service: CBService, error: (any Error)?) {
        guard let link = link(for: peripheral), service.uuid == GATT.service else { return }
        let characteristics = service.characteristics ?? []
        link.info = characteristics.first { $0.uuid == GATT.info }
        link.rx = characteristics.first { $0.uuid == GATT.rx }
        link.tx = characteristics.first { $0.uuid == GATT.tx }
        guard error == nil, let info = link.info, link.rx != nil, link.tx != nil else {
            central?.cancelPeripheralConnection(peripheral)
            return
        }
        link.stage = .readingInfo
        peripheral.readValue(for: info)
    }

    func peripheral(_ peripheral: CBPeripheral, didUpdateValueFor characteristic: CBCharacteristic, error: (any Error)?) {
        guard let link = link(for: peripheral) else { return }
        if characteristic.uuid == GATT.info {
            guard error == nil, let value = characteristic.value else {
                central?.cancelPeripheralConnection(peripheral)
                return
            }
            handleInfo(value, link: link)
        } else if characteristic.uuid == GATT.tx, error == nil, let value = characteristic.value {
            handleFragment(value, link: link)
        }
    }

    func peripheral(_ peripheral: CBPeripheral, didWriteValueFor characteristic: CBCharacteristic, error: (any Error)?) {
        guard let link = link(for: peripheral), characteristic.uuid == GATT.rx, link.awaitingResponse else { return }
        link.awaitingResponse = false
        let write = link.writes.isEmpty ? nil : link.writes.removeFirst()
        if error != nil {
            write?.completion?(BLEError.writeFailed)
            central?.cancelPeripheralConnection(peripheral)
            return
        }
        write?.completion?(nil)
        pump(link)
    }

    func peripheralIsReady(toSendWriteWithoutResponse peripheral: CBPeripheral) {
        guard let link = link(for: peripheral) else { return }
        pump(link)
    }

    func handleInfo(_ value: Data, link: PeerLink) {
        guard link.stage == .readingInfo else { return }
        guard let info = try? PCInfo.decode(value), let pcId = info.pcId else {
            ignore(link)
            return
        }
        link.pcId = pcId
        link.pcName = info.n
        if let invite = pairingInvite, invite.pcId == pcId {
            link.isPairing = true
        } else if var pc = pcs[pcId], !revoked.contains(pcId) {
            link.isPairing = false
            peripheralMap.set(link.identifier, for: pcId)
            if !info.n.isEmpty, pc.pcName != info.n {
                pc.pcName = info.n
                pcs[pcId] = pc
                CredentialStore.save(pc)
            }
            if links.values.contains(where: { $0 !== link && $0.pcId == pcId && $0.isAuthenticated }) {
                drop(link)
                return
            }
        } else {
            ignore(link)
            return
        }
        guard let tx = link.tx else { return }
        link.stage = .subscribing
        if tx.isNotifying {
            beginHandshake(link)
        } else {
            link.peripheral.setNotifyValue(true, for: tx)
        }
    }

    func peripheral(_ peripheral: CBPeripheral, didUpdateNotificationStateFor characteristic: CBCharacteristic, error: (any Error)?) {
        guard let link = link(for: peripheral), characteristic.uuid == GATT.tx else { return }
        guard error == nil, characteristic.isNotifying else {
            central?.cancelPeripheralConnection(peripheral)
            return
        }
        if link.stage == .subscribing {
            beginHandshake(link)
        }
    }

    func beginHandshake(_ link: PeerLink) {
        guard let pcId = link.pcId else { return }
        link.handshakeTimer?.cancel()
        link.session = ClientSession(deviceId: deviceId)
        link.reassembler.reset()
        link.stage = .handshaking
        let message: Data
        if link.isPairing, let invite = pairingInvite {
            message = link.session.startPairing(invite: invite, deviceName: deviceName)
        } else if let pc = pcs[pcId] {
            message = link.session.startAuthentication(deviceKey: pc.deviceKey)
        } else {
            drop(link)
            return
        }
        enqueue(message, link: link, reliable: true, completion: nil)
        scheduleHandshakeTimeout(link)
        emitSnapshot()
    }

    func scheduleHandshakeTimeout(_ link: PeerLink) {
        link.handshakeTimer?.cancel()
        let timer = DispatchWorkItem { [weak self, weak link] in
            guard let self, let link, link.stage == .handshaking else { return }
            link.handshakeAttempts += 1
            if link.handshakeAttempts < 3 {
                self.beginHandshake(link)
            } else {
                self.central?.cancelPeripheralConnection(link.peripheral)
            }
        }
        link.handshakeTimer = timer
        queue.asyncAfter(deadline: .now() + Self.handshakeTimeout, execute: timer)
    }

    func handleFragment(_ fragment: Data, link: PeerLink) {
        do {
            guard let message = try link.reassembler.append(fragment) else { return }
            handleMessage(message, link: link)
        } catch {
            protocolFailure(link)
        }
    }

    func handleMessage(_ message: Data, link: PeerLink) {
        link.lastInbound = Date()
        guard link.stage == .handshaking || link.stage == .authenticated else { return }
        if !link.isAuthenticated, message.first == MessageType.sealed.rawValue { return }
        do {
            let events = try link.session.receive(message)
            for event in events {
                handleSessionEvent(event, link: link)
            }
        } catch {
            protocolFailure(link)
        }
    }

    func protocolFailure(_ link: PeerLink) {
        if link.isPairing {
            finishPairing()
            emit(.pairingFailed(.protocolError))
        }
        central?.cancelPeripheralConnection(link.peripheral)
    }

    func handleSessionEvent(_ event: SessionEvent, link: PeerLink) {
        guard let pcId = link.pcId else { return }
        switch event {
        case .send(let data):
            enqueue(data, link: link, reliable: true, completion: nil)
            scheduleHandshakeTimeout(link)
        case .paired(let deviceKey):
            guard let invite = pairingInvite, invite.pcId == pcId else { return }
            let pc = PairedPC(pcId: pcId, pcName: link.pcName ?? invite.pcName, certFp: invite.certFp, deviceKey: deviceKey, pairedAt: Date())
            CredentialStore.save(pc)
            pcs[pcId] = pc
            revoked.remove(pcId)
            peripheralMap.set(link.identifier, for: pcId)
            link.isPairing = false
            pairingDeadline?.cancel()
            pairingDeadline = nil
            pairingInvite = nil
            emit(.paired(pc))
        case .authenticated:
            link.handshakeTimer?.cancel()
            link.handshakeTimer = nil
            link.handshakeAttempts = 0
            link.stage = .authenticated
            link.lastInbound = Date()
            primary = pcId
            for other in links.values where other !== link && other.pcId == pcId {
                drop(other)
            }
            let linked = LinkedPC(pcId: pcId, name: link.pcName ?? pcs[pcId]?.pcName ?? "PC")
            emit(.authenticated(linked))
            resolveWaiters(true) { kind in
                if case .connection = kind { return true }
                return false
            }
            updateScan()
            emitSnapshot()
            emit(.wake)
        case .unknownDevice, .denied:
            revoked.insert(pcId)
            emit(.revoked(pcId: pcId, unknown: event == .unknownDevice))
            drop(link)
            updateScan()
            emitSnapshot()
        case .pairFailed(let reason):
            finishPairing()
            emit(.pairingFailed(.rejected(reason)))
            if pcs[pcId] != nil, !revoked.contains(pcId) {
                beginHandshake(link)
            } else {
                drop(link)
            }
            emitSnapshot()
        case .received(let inner):
            handleInner(inner, link: link, pcId: pcId)
        }
    }

    func handleInner(_ inner: InnerMessage, link: PeerLink, pcId: Data) {
        switch inner {
        case .ping:
            enqueueSealed(.pong, link: link, completion: nil)
            emit(.wake)
        case .pong:
            resolveWaiters(true) { kind in
                if case .pong(let id) = kind { return id == pcId }
                return false
            }
        case .ack(let id):
            resolveWaiters(true) { kind in
                if case .ack(let waiting) = kind { return waiting == id }
                return false
            }
            emit(.received(pcId: pcId, message: inner))
        case .blobStart(let offer):
            startIncoming(offer, link: link, pcId: pcId)
        case .blobData(let id, let offset, let bytes):
            appendIncoming(id: id, offset: offset, bytes: bytes, link: link, pcId: pcId)
        case .blobEnd(let id):
            finishIncoming(id: id, link: link, pcId: pcId)
        case .cancel(let id):
            if let incoming = link.incoming, incoming.receiver.offer.id == id {
                abortIncoming(link: link, pcId: pcId, notifyPeer: false)
            }
            emit(.received(pcId: pcId, message: inner))
        case .unknown:
            break
        default:
            emit(.received(pcId: pcId, message: inner))
        }
    }
}
