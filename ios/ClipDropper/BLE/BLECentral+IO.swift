import Foundation
import CoreBluetooth
import ClipKit

extension BLECentral {
    func enqueueSealed(_ inner: InnerMessage, link: PeerLink, completion: ((Error?) -> Void)?) {
        guard link.isAuthenticated else {
            completion?(BLEError.notConnected)
            return
        }
        do {
            let message = try link.session.seal(inner)
            enqueue(message, link: link, reliable: false, completion: completion)
        } catch {
            completion?(error)
            central?.cancelPeripheralConnection(link.peripheral)
        }
    }

    func enqueue(_ message: Data, link: PeerLink, reliable: Bool, completion: ((Error?) -> Void)?) {
        let maximum = link.peripheral.maximumWriteValueLength(for: .withoutResponse)
        let fragments = Framing.fragments(of: message, chunkSize: Framing.chunkSize(maximumWriteLength: maximum))
        for (index, fragment) in fragments.enumerated() {
            let last = index == fragments.count - 1
            link.writes.append(PendingWrite(data: fragment, reliable: reliable, completion: last ? completion : nil))
        }
        pump(link)
    }

    func pump(_ link: PeerLink) {
        guard let rx = link.rx, link.peripheral.state == .connected else { return }
        while !link.awaitingResponse, let next = link.writes.first {
            if next.reliable {
                link.awaitingResponse = true
                link.peripheral.writeValue(next.data, for: rx, type: .withResponse)
                return
            }
            guard link.peripheral.canSendWriteWithoutResponse else { return }
            link.peripheral.writeValue(next.data, for: rx, type: .withoutResponse)
            link.writes.removeFirst()
            next.completion?(nil)
        }
    }

    func startIncoming(_ offer: Offer, link: PeerLink, pcId: Data) {
        if link.incoming != nil {
            abortIncoming(link: link, pcId: pcId, notifyPeer: true)
        }
        do {
            let receiver = try BlobReceiver(offer: offer)
            let directory = FileManager.default.temporaryDirectory.appendingPathComponent("Incoming", isDirectory: true)
            try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
            let url = directory.appendingPathComponent(offer.id.hex)
            FileManager.default.createFile(atPath: url.path, contents: nil)
            let handle = try FileHandle(forWritingTo: url)
            link.incoming = IncomingBlob(receiver: receiver, handle: handle, url: url)
            emit(.incomingProgress(pcId: pcId, offer: offer, received: 0))
        } catch {
            enqueueSealed(.cancel(offer.id), link: link, completion: nil)
            emit(.incomingFailed(pcId: pcId, offer: offer))
        }
    }

    func appendIncoming(id: BlobID, offset: UInt64, bytes: Data, link: PeerLink, pcId: Data) {
        guard let incoming = link.incoming else { return }
        do {
            try incoming.receiver.accept(id: id, offset: offset, bytes: bytes)
            try incoming.handle.write(contentsOf: bytes)
        } catch {
            abortIncoming(link: link, pcId: pcId, notifyPeer: true)
            return
        }
        let received = incoming.receiver.received
        let step = max(UInt64(65_536), incoming.receiver.offer.size / 50)
        if received - incoming.reported >= step {
            incoming.reported = received
            emit(.incomingProgress(pcId: pcId, offer: incoming.receiver.offer, received: received))
        }
    }

    func finishIncoming(id: BlobID, link: PeerLink, pcId: Data) {
        guard let incoming = link.incoming else { return }
        do {
            try incoming.receiver.finish(id: id)
            try incoming.handle.close()
            link.incoming = nil
            emit(.incomingFinished(pcId: pcId, offer: incoming.receiver.offer, file: incoming.url))
        } catch {
            abortIncoming(link: link, pcId: pcId, notifyPeer: true)
        }
    }

    func abortIncoming(link: PeerLink, pcId: Data, notifyPeer: Bool) {
        guard let incoming = link.incoming else { return }
        link.incoming = nil
        try? incoming.handle.close()
        try? FileManager.default.removeItem(at: incoming.url)
        let offer = incoming.receiver.offer
        if notifyPeer {
            enqueueSealed(.cancel(offer.id), link: link, completion: nil)
        }
        emit(.incomingFailed(pcId: pcId, offer: offer))
    }
}
