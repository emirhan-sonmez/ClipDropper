import SwiftUI
import Photos
import UniformTypeIdentifiers
import ClipKit

extension AppModel {
    func startPairing(_ invite: PairingInvite) {
        guard !isDemo else { return }
        startBluetooth()
        pairing = .connecting(pcName: invite.pcName)
        ble.pair(invite)
    }

    func cancelPairing() {
        if case .connecting = pairing {
            ble.cancelPairing()
        }
        pairing = .idle
    }

    func resetPairing() {
        pairing = .idle
    }

    func handleScanned(_ string: String) -> Bool {
        guard let invite = try? PairingInvite.parse(string) else { return false }
        startPairing(invite)
        return true
    }

    func handleURL(_ url: URL) {
        if PairingInvite.isPairingURL(url) {
            showPairSheet = true
            if !handleScanned(url.absoluteString) {
                pairing = .failed(String(localized: "This pairing code isn't valid. Scan the code shown on your PC."))
            }
            return
        }
        switch url.host?.lowercased() {
        case "send-clipboard":
            pendingAction = .sendClipboard
            if BackgroundActivity.isActive {
                pendingAction = nil
                Task { await sendClipboard() }
            }
        case "history":
            showHistory = true
        default:
            break
        }
    }

    func forget(_ pc: PairedPC) {
        CredentialStore.remove(pc.pcId)
        pairedPCs = CredentialStore.pairedPCs()
        revokedPCs.remove(pc.pcId)
        ble.update(pcs: pairedPCs)
        Task { await LANClient.shared.forget(pc.pcId) }
        updateStatus()
        publishSharedState()
    }

    func completeOnboarding() {
        settings.onboarded = true
        startBluetooth()
        notifications.requestAuthorization()
        updateStatus()
    }

    func handleNotification(_ action: NotificationAction) {
        switch action {
        case .openLink(let url):
            UIApplication.shared.open(url)
        case .savePhoto(let location):
            guard let url = Storage.resolve(location) else { return }
            PHPhotoLibrary.shared().performChanges({
                PHAssetCreationRequest.forAsset().addResource(with: .photo, fileURL: url, options: nil)
            }, completionHandler: { _, _ in })
        case .openFile:
            showHistory = true
        case .openHistory:
            showHistory = true
        }
    }

    func copy(_ item: HistoryItem) {
        switch item.kind {
        case .text, .link:
            guard let text = item.text else { return }
            pasteboard.setText(text)
            Haptics.success()
            showToast(String(localized: "Copied"))
        case .image:
            guard let url = Storage.resolve(item.location) else { return }
            pasteboard.setImage(file: url, type: UTType(filenameExtension: url.pathExtension) ?? .png)
            Haptics.success()
            showToast(String(localized: "Image copied"))
        case .file:
            break
        }
    }

    func resend(_ item: HistoryItem) async {
        switch item.kind {
        case .text, .link:
            guard let text = item.text else { return }
            report(await sendText(text, recordHistory: false))
        case .image, .file:
            guard let url = Storage.resolve(item.location), FileManager.default.fileExists(atPath: url.path) else { return }
            let name = item.fileName ?? url.lastPathComponent
            let outcome = await sendFile(OutgoingFile(url: url, name: name, kind: item.kind == .image ? .image : .file, mime: DirectSender.mime(for: name)), cleanup: false)
            report(outcome)
        }
    }

    func sendFromIntent(text: String) async -> SendOutcome {
        if snapshot.primary == nil {
            _ = await ble.waitForConnection(timeout: 8)
        }
        return await sendText(text)
    }
}
