import SwiftUI
import UniformTypeIdentifiers
import ClipKit

extension AppModel {
    func pcName(_ pcId: Data) -> String {
        pairedPCs.first { $0.pcId == pcId }?.pcName ?? snapshot.linked.first { $0.pcId == pcId }?.name ?? "PC"
    }

    func handleIncoming(_ message: InnerMessage, from pcId: Data) {
        switch message {
        case .text(let text):
            receiveText(text, from: pcId)
        case .offer(let offer):
            receiveOffer(offer, from: pcId)
        case .endpoint(let endpoint):
            CredentialStore.saveEndpoint(endpoint, for: pcId)
            Task {
                await LANClient.shared.forget(pcId)
                await checkLAN()
                await flushOutbox(force: false)
            }
        case .cancel(let id):
            incomingTasks[id]?.cancel()
            incomingTasks[id] = nil
        default:
            break
        }
    }

    func receiveText(_ text: String, from pcId: Data) {
        let name = pcName(pcId)
        let copied = settings.autoCopy && copyOrDefer(.text(text))
        let isLink = Storage.isURL(text)
        history.add(HistoryItem(id: UUID(), kind: isLink ? .link : .text, incoming: true, date: Date(), pcName: name, text: String(text.prefix(200_000))))
        publishSharedState()
        announceIncoming(
            title: copied ? String(localized: "Copied from \(name)") : String(localized: "Text from \(name)"),
            body: settings.autoCopy && !copied ? String(localized: "Tap to copy: \(String(text.prefix(160)))") : String(text.prefix(180)),
            category: isLink ? NotificationService.linkCategory : NotificationService.textCategory,
            info: isLink ? ["link": text.trimmingCharacters(in: .whitespacesAndNewlines)] : [:],
            attachment: nil
        )
    }

    func copyOrDefer(_ item: PendingCopy) -> Bool {
        guard BackgroundActivity.isActive else {
            pendingCopy = item
            return false
        }
        pendingCopy = nil
        write(item)
        return true
    }

    func applyPendingCopy() {
        guard let item = pendingCopy else { return }
        pendingCopy = nil
        write(item)
        Haptics.success()
        showToast(String(localized: "Copied"))
    }

    private func write(_ item: PendingCopy) {
        switch item {
        case .text(let text):
            pasteboard.setText(text)
        case .image(let url, let type):
            pasteboard.setImage(file: url, type: type)
        }
    }

    func announceIncoming(title: String, body: String, category: String, info: [String: String], attachment: URL?) {
        if BackgroundActivity.isActive {
            Haptics.success()
            showToast(title)
        } else if settings.notifications {
            notifications.post(title: title, body: body, category: category, info: info, attachment: attachment)
        }
    }

    func receiveOffer(_ offer: Offer, from pcId: Data) {
        guard let pc = pairedPCs.first(where: { $0.pcId == pcId }) else { return }
        let activity = BackgroundActivity("receive-\(offer.id.hex)")
        let transferId = UUID()
        transfers.append(TransferItem(id: transferId, name: displayName(offer), kind: offer.kind, incoming: true, total: offer.size, done: 0, startedAt: Date(), viaBluetooth: false))
        let task = Task { [weak self] in
            guard let self else { return }
            let destination = FileManager.default.temporaryDirectory.appendingPathComponent("dl-\(offer.id.hex)")
            do {
                guard let target = CredentialStore.lanTarget(for: pc) else { throw LANError.unreachable }
                let progress: @Sendable (Int64, Int64) -> Void = { done, _ in
                    Task { @MainActor in self.progress(transferId, done: UInt64(max(0, done))) }
                }
                _ = try await LANClient.shared.download(id: offer.id, target: target, to: destination, progress: progress)
                let digest = try StreamingSHA256.file(at: destination)
                guard digest.size == offer.size, ConstantTime.equals(digest.digest, offer.sha256) else { throw BlobError.hashMismatch }
                await self.apply(offer, file: destination, pcId: pcId)
                self.finishTransfer(transferId)
                activity.end()
            } catch is CancellationError {
                try? FileManager.default.removeItem(at: destination)
                self.finishTransfer(transferId)
                activity.end()
            } catch {
                try? FileManager.default.removeItem(at: destination)
                if Task.isCancelled {
                    self.finishTransfer(transferId)
                    activity.end()
                } else {
                    await self.pullOverBluetooth(offer, pcId: pcId, transferId: transferId, activity: activity)
                }
            }
            self.incomingTasks[offer.id] = nil
        }
        incomingTasks[offer.id] = task
    }

    func displayName(_ offer: Offer) -> String {
        switch offer.kind {
        case .text: return String(localized: "Text")
        case .image: return offer.name.isEmpty ? String(localized: "Image") : offer.name
        case .file: return offer.name.isEmpty ? String(localized: "File") : offer.name
        }
    }

    func pullOverBluetooth(_ offer: Offer, pcId: Data, transferId: UUID, activity: BackgroundActivity) async {
        guard TransferPlanner.canPullOverBLE(offer) else {
            finishTransfer(transferId)
            activity.end()
            reportFailure(String(localized: "\(displayName(offer)) is too large for Bluetooth. Connect both devices to the same Wi-Fi."))
            return
        }
        if let index = transfers.firstIndex(where: { $0.id == transferId }) {
            transfers[index].viaBluetooth = true
        }
        pullTransfers[offer.id] = (transferId, activity)
        do {
            try await ble.send(.pull(offer.id), to: pcId)
        } catch {
            failPull(offer: offer)
        }
    }

    func updatePull(offer: Offer, received: UInt64) {
        guard let entry = pullTransfers[offer.id] else { return }
        progress(entry.transfer, done: received)
    }

    func finishPull(pcId: Data, offer: Offer, file: URL) {
        let entry = pullTransfers.removeValue(forKey: offer.id)
        Task {
            await apply(offer, file: file, pcId: pcId)
            if let entry {
                finishTransfer(entry.transfer)
                entry.activity.end()
            }
        }
    }

    func failPull(offer: Offer) {
        guard let entry = pullTransfers.removeValue(forKey: offer.id) else { return }
        finishTransfer(entry.transfer)
        entry.activity.end()
        reportFailure(String(localized: "Couldn't receive \(displayName(offer)). Try sending it again from your PC."))
    }

    func reportFailure(_ message: String) {
        if BackgroundActivity.isActive {
            Haptics.warning()
            showToast(message, style: .warning)
        } else if settings.notifications {
            notifications.post(title: String(localized: "Transfer failed"), body: message, category: NotificationService.textCategory)
        }
    }

    func progress(_ id: UUID, done: UInt64) {
        guard let index = transfers.firstIndex(where: { $0.id == id }) else { return }
        transfers[index].done = done
    }

    func finishTransfer(_ id: UUID) {
        withAnimation(.easeInOut(duration: 0.3)) {
            transfers.removeAll { $0.id == id }
        }
    }

    func apply(_ offer: Offer, file: URL, pcId: Data) async {
        let name = pcName(pcId)
        switch offer.kind {
        case .text:
            let text = (try? String(contentsOf: file, encoding: .utf8)) ?? ""
            try? FileManager.default.removeItem(at: file)
            receiveText(text, from: pcId)
        case .image:
            let ext = Self.fileExtension(for: offer)
            let stored = Storage.historyMedia.appendingPathComponent("\(UUID().uuidString).\(ext)")
            do {
                try FileManager.default.moveItem(at: file, to: stored)
            } catch {
                return
            }
            let copied = settings.autoCopy && copyOrDefer(.image(stored, UTType(mimeType: offer.mime) ?? .png))
            let location = "history/\(stored.lastPathComponent)"
            history.add(HistoryItem(id: UUID(), kind: .image, incoming: true, date: Date(), pcName: name, fileName: offer.name, location: location, size: offer.size))
            publishSharedState()
            announceIncoming(
                title: copied ? String(localized: "Image copied from \(name)") : String(localized: "Image from \(name)"),
                body: settings.autoCopy && !copied ? String(localized: "Tap to copy the image") : offer.name,
                category: NotificationService.imageCategory,
                info: ["location": location],
                attachment: stored
            )
        case .file:
            guard let saved = try? Storage.saveToDocuments(file, name: offer.name.isEmpty ? "file" : offer.name) else { return }
            let location = "documents/\(saved.lastPathComponent)"
            history.add(HistoryItem(id: UUID(), kind: .file, incoming: true, date: Date(), pcName: name, fileName: saved.lastPathComponent, location: location, size: offer.size))
            publishSharedState()
            announceIncoming(
                title: String(localized: "Saved \(saved.lastPathComponent)"),
                body: String(localized: "From \(name) · Files › ClipDropper"),
                category: NotificationService.fileCategory,
                info: ["location": location],
                attachment: nil
            )
        }
        try? await ble.send(.ack(offer.id), to: pcId)
    }

    static func fileExtension(for offer: Offer) -> String {
        let ext = (offer.name as NSString).pathExtension
        if !ext.isEmpty { return ext.lowercased() }
        return UTType(mimeType: offer.mime)?.preferredFilenameExtension ?? "png"
    }
}
