import SwiftUI
import UniformTypeIdentifiers
import ClipKit

enum SendOutcome: Equatable {
    case sent(pcName: String)
    case queued
    case failed(String)
}

struct OutgoingFile {
    let url: URL
    let name: String
    let kind: OfferKind
    let mime: String
}

extension AppModel {
    func sendClipboard() async {
        guard !pairedPCs.isEmpty else {
            showPairSheet = true
            return
        }
        clipboardHint = nil
        guard let content = pasteboard.read() else {
            showToast(String(localized: "Your clipboard is empty."), style: .info)
            return
        }
        switch content {
        case .text(let text):
            let outcome = await sendText(text)
            report(outcome)
        case .image(let data, let type):
            let ext = type.preferredFilenameExtension ?? "png"
            let url = FileManager.default.temporaryDirectory.appendingPathComponent("Clipboard-\(Self.stamp()).\(ext)")
            do {
                try data.write(to: url)
            } catch {
                return
            }
            let outcome = await sendFile(OutgoingFile(url: url, name: url.lastPathComponent, kind: .image, mime: type.preferredMIMEType ?? "image/png"), cleanup: true)
            report(outcome)
        }
    }

    static func stamp() -> String {
        let formatter = DateFormatter()
        formatter.locale = Locale(identifier: "en_US_POSIX")
        formatter.dateFormat = "yyyy-MM-dd HH.mm.ss"
        return formatter.string(from: Date())
    }

    func report(_ outcome: SendOutcome) {
        switch outcome {
        case .sent(let name):
            Haptics.success()
            showToast(String(localized: "Sent to \(name)"))
        case .queued:
            Haptics.tap()
            showToast(String(localized: "Queued. It will be sent as soon as your PC is in range."), style: .info)
        case .failed(let message):
            Haptics.warning()
            showToast(message, style: .warning)
        }
    }

    func sendText(_ text: String, recordHistory: Bool = true) async -> SendOutcome {
        guard !text.isEmpty else { return .failed(String(localized: "Nothing to send.")) }
        let outcome = await deliverText(text)
        if case .queued = outcome {
            do {
                try OutboxStore.shared.enqueue(text: text)
            } catch {
                return .failed(String(localized: "Couldn't queue the text."))
            }
            refreshOutboxCount()
            publishSharedState()
            ble.checkHealth()
        }
        guard recordHistory else { return outcome }
        if case .failed = outcome { return outcome }
        var name = primaryPC?.pcName ?? "PC"
        if case .sent(let pcName) = outcome { name = pcName }
        history.add(HistoryItem(id: UUID(), kind: Storage.isURL(text) ? .link : .text, incoming: false, date: Date(), pcName: name, text: String(text.prefix(200_000))))
        publishSharedState()
        return outcome
    }

    func deliverText(_ text: String) async -> SendOutcome {
        guard let pc = primaryPC else { return .queued }
        let route = TransferPlanner.route(forText: text)
        if route == .inlineText, snapshot.primary != nil {
            do {
                try await ble.send(.text(text), to: pc.pcId)
                if await ble.roundTrip(to: pc.pcId) {
                    return .sent(pcName: pc.pcName)
                }
            } catch {}
        }
        let url = FileManager.default.temporaryDirectory.appendingPathComponent("text-\(UUID().uuidString).txt")
        guard (try? Data(text.utf8).write(to: url)) != nil else { return .queued }
        defer { try? FileManager.default.removeItem(at: url) }
        return await deliverFile(OutgoingFile(url: url, name: "text.txt", kind: .text, mime: "text/plain; charset=utf-8"), pc: pc, showProgress: route != .inlineText)
    }

    func sendFile(_ file: OutgoingFile, cleanup: Bool) async -> SendOutcome {
        guard let pc = primaryPC else {
            return queueFile(file, move: cleanup)
        }
        let outcome = await deliverFile(file, pc: pc, showProgress: true)
        switch outcome {
        case .sent(let name):
            recordOutgoingFile(file, pcName: name)
            if cleanup { try? FileManager.default.removeItem(at: file.url) }
            return outcome
        case .queued:
            return queueFile(file, move: cleanup)
        case .failed:
            if cleanup { try? FileManager.default.removeItem(at: file.url) }
            return outcome
        }
    }

    func queueFile(_ file: OutgoingFile, move: Bool) -> SendOutcome {
        do {
            try OutboxStore.shared.enqueue(file: file.url, name: file.name, kind: file.kind, mime: file.mime, move: move)
        } catch {
            return .failed(String(localized: "Couldn't queue \(file.name)."))
        }
        refreshOutboxCount()
        publishSharedState()
        ble.checkHealth()
        return .queued
    }

    func recordOutgoingFile(_ file: OutgoingFile, pcName: String) {
        var location: String?
        if file.kind == .image {
            let ext = file.url.pathExtension.isEmpty ? "jpg" : file.url.pathExtension
            let stored = Storage.historyMedia.appendingPathComponent("\(UUID().uuidString).\(ext)")
            if (try? FileManager.default.copyItem(at: file.url, to: stored)) != nil {
                location = "history/\(stored.lastPathComponent)"
            }
        }
        let size = (try? FileManager.default.attributesOfItem(atPath: file.url.path)[.size] as? NSNumber)?.uint64Value
        history.add(HistoryItem(id: UUID(), kind: file.kind == .image ? .image : .file, incoming: false, date: Date(), pcName: pcName, fileName: file.name, location: location, size: size))
        publishSharedState()
    }

    func deliverFile(_ file: OutgoingFile, pc: PairedPC, showProgress: Bool) async -> SendOutcome {
        let offer: Offer
        do {
            offer = try DirectSender.makeOffer(file: file.url, name: file.name, kind: file.kind, mime: file.mime)
        } catch {
            return .failed(String(localized: "Couldn't read \(file.name)."))
        }
        if TransferPlanner.route(kind: offer.kind, size: offer.size) == .tooLarge {
            return .failed(String(localized: "\(file.name) is larger than 4 GB."))
        }
        let activity = BackgroundActivity("send-\(offer.id.hex)")
        defer { activity.end() }
        let transferId = UUID()
        if showProgress {
            transfers.append(TransferItem(id: transferId, name: file.name, kind: file.kind, incoming: false, total: offer.size, done: 0, startedAt: Date(), viaBluetooth: false))
        }
        defer { finishTransfer(transferId) }
        if let target = CredentialStore.lanTarget(for: pc) {
            let progress: @Sendable (Int64, Int64) -> Void = { [weak self] done, _ in
                Task { @MainActor in self?.progress(transferId, done: UInt64(max(0, done))) }
            }
            do {
                try await LANClient.shared.upload(file: file.url, offer: offer, target: target, progress: progress)
                return .sent(pcName: pc.pcName)
            } catch {}
        }
        guard snapshot.linked.contains(where: { $0.pcId == pc.pcId }) else { return .queued }
        guard offer.size <= TransferPlanner.bleBlobLimit else {
            return .failed(String(localized: "\(file.name) is too large for Bluetooth. Connect both devices to the same Wi-Fi."))
        }
        if let index = transfers.firstIndex(where: { $0.id == transferId }) {
            transfers[index].viaBluetooth = true
            transfers[index].done = 0
        }
        return await streamOverBluetooth(file: file.url, offer: offer, pc: pc, transferId: transferId)
    }

    func streamOverBluetooth(file: URL, offer: Offer, pc: PairedPC, transferId: UUID) async -> SendOutcome {
        guard let handle = try? FileHandle(forReadingFrom: file) else { return .queued }
        defer { try? handle.close() }
        var sender = BlobSender(offer: offer)
        let ackWaiter = Task { await ble.waitForAck(offer.id, timeout: 600) }
        do {
            while let message = try sender.next(read: { count in try handle.read(upToCount: count) ?? Data() }) {
                try await ble.send(message, to: pc.pcId)
                progress(transferId, done: sender.offset)
            }
        } catch {
            ackWaiter.cancel()
            try? await ble.send(.cancel(offer.id), to: pc.pcId)
            return .queued
        }
        let acknowledged = await withTaskGroup(of: Bool.self) { group in
            group.addTask { await ackWaiter.value }
            group.addTask {
                try? await Task.sleep(for: .seconds(45))
                return false
            }
            let first = await group.next() ?? false
            group.cancelAll()
            return first
        }
        return acknowledged ? .sent(pcName: pc.pcName) : .queued
    }

    func flushOutbox(force: Bool) async {
        guard !isDemo, !isFlushing else { return }
        guard force || Date().timeIntervalSince(lastFlush) > 5 else { return }
        let items = OutboxStore.shared.items()
        refreshOutboxCount()
        guard !items.isEmpty, let pc = primaryPC else { return }
        let reachable = snapshot.linked.contains { $0.pcId == pc.pcId } || CredentialStore.lanTarget(for: pc) != nil
        guard reachable else { return }
        isFlushing = true
        lastFlush = Date()
        let activity = BackgroundActivity("flush-outbox")
        defer {
            isFlushing = false
            activity.end()
            refreshOutboxCount()
            publishSharedState()
        }
        var sent = 0
        for item in items {
            let url = OutboxStore.shared.payloadURL(item)
            let outcome: SendOutcome
            if item.kind == .text, let text = try? String(contentsOf: url, encoding: .utf8) {
                outcome = await deliverText(text)
            } else {
                outcome = await deliverFile(OutgoingFile(url: url, name: item.name, kind: item.kind, mime: item.mime), pc: pc, showProgress: true)
            }
            switch outcome {
            case .sent(let name):
                if item.kind != .text {
                    recordOutgoingFile(OutgoingFile(url: url, name: item.name, kind: item.kind, mime: item.mime), pcName: name)
                }
                OutboxStore.shared.remove(item)
                sent += 1
            case .failed:
                OutboxStore.shared.remove(item)
            case .queued:
                return
            }
        }
        if sent > 0, BackgroundActivity.isActive {
            showToast(String(localized: "Sent \(sent) queued items"))
        }
    }

    func sendFiles(_ files: [OutgoingFile], cleanup: Bool) async {
        guard !files.isEmpty else { return }
        var sent = 0
        var queued = 0
        var lastName = primaryPC?.pcName ?? "PC"
        var failure: String?
        for file in files {
            switch await sendFile(file, cleanup: cleanup) {
            case .sent(let name):
                sent += 1
                lastName = name
            case .queued:
                queued += 1
            case .failed(let message):
                failure = message
            }
        }
        if let failure, sent == 0, queued == 0 {
            report(.failed(failure))
        } else if queued > 0 && sent == 0 {
            report(.queued)
        } else if files.count == 1 {
            report(.sent(pcName: lastName))
        } else {
            Haptics.success()
            showToast(String(localized: "Sent \(sent) of \(files.count) items to \(lastName)"))
        }
    }
}
