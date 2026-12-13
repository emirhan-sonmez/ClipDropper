import UniformTypeIdentifiers
import SwiftUI
import Observation
import WidgetKit
import ClipKit

enum LinkStatus: Equatable {
    case starting
    case unpaired
    case bluetoothOff
    case unauthorized
    case searching(pcName: String?)
    case connected(pcName: String, wifi: Bool)
    case needsRepair(pcName: String)
}

enum PairingState: Equatable {
    case idle
    case connecting(pcName: String)
    case verifying(pcName: String)
    case success(pcName: String)
    case failed(String)
}

struct TransferItem: Identifiable, Equatable {
    let id: UUID
    let name: String
    let kind: OfferKind
    let incoming: Bool
    var total: UInt64
    var done: UInt64
    let startedAt: Date
    var viaBluetooth: Bool

    var fraction: Double {
        total == 0 ? 0 : min(1, Double(done) / Double(total))
    }

    var bytesPerSecond: Double {
        let elapsed = Date().timeIntervalSince(startedAt)
        return elapsed > 0.2 ? Double(done) / elapsed : 0
    }
}

struct Toast: Identifiable, Equatable {
    enum Style: Equatable {
        case success
        case info
        case warning
    }

    let id = UUID()
    let style: Style
    let message: String
}

enum PendingCopy {
    case text(String)
    case image(URL, UTType)
}

enum HomeAction: Equatable {
    case sendClipboard
}

@MainActor
@Observable
final class AppModel {
    let settings: AppSettings
    let history: HistoryStore
    let ble: BLECentral
    let pasteboard = PasteboardService()
    let notifications = NotificationService()
    let isDemo: Bool

    var status: LinkStatus = .starting
    var pairedPCs: [PairedPC] = []
    var revokedPCs: Set<Data> = []
    var pairing: PairingState = .idle
    var transfers: [TransferItem] = []
    var clipboardHint: ClipboardHint?
    var pendingCopy: PendingCopy?
    var toast: Toast?
    var pendingOutbox = 0
    var showPairSheet = false
    var showHistory = false
    var pendingAction: HomeAction?

    var snapshot = BLESnapshot()
    var lanReachable = false
    var isFlushing = false
    var lastFlush = Date.distantPast
    var incomingTasks: [BlobID: Task<Void, Never>] = [:]
    var pullTransfers: [BlobID: (transfer: UUID, activity: BackgroundActivity)] = [:]
    private var eventTask: Task<Void, Never>?
    private var toastTask: Task<Void, Never>?

    init(settings: AppSettings, history: HistoryStore, ble: BLECentral, demo: Bool) {
        self.settings = settings
        self.history = history
        self.ble = ble
        self.isDemo = demo
    }

    var primaryPC: PairedPC? {
        if let primary = snapshot.primary, let pc = pairedPCs.first(where: { $0.pcId == primary.pcId }) {
            return pc
        }
        return pairedPCs.first
    }

    var isConnected: Bool {
        if case .connected = status { return true }
        return false
    }

    func launch() {
        guard !isDemo else { return }
        pairedPCs = CredentialStore.pairedPCs()
        notifications.configure { action in
            Task { @MainActor in
                AppServices.shared.model.handleNotification(action)
            }
        }
        eventTask = Task { [weak self] in
            guard let stream = self?.ble.events else { return }
            for await event in stream {
                self?.handle(event)
            }
        }
        refreshOutboxCount()
        if settings.onboarded {
            startBluetooth()
        }
        updateStatus()
    }

    func startBluetooth() {
        guard !isDemo else { return }
        ble.start(deviceId: CredentialStore.deviceId(), deviceName: UIDevice.current.name, pcs: pairedPCs)
    }

    func becameActive() {
        guard !isDemo else { return }
        pairedPCs = CredentialStore.pairedPCs()
        ble.checkHealth()
        refreshOutboxCount()
        applyPendingCopy()
        refreshClipboardHint()
        Task { await checkLAN() }
        Task { await flushOutbox(force: true) }
        if pendingAction == .sendClipboard {
            pendingAction = nil
            Task { await sendClipboard() }
        }
    }

    func refreshClipboardHint() {
        clipboardHint = pasteboard.newContentHint()
    }

    func dismissClipboardHint() {
        pasteboard.dismissCurrent()
        clipboardHint = nil
    }

    func handle(_ event: BLEEvent) {
        switch event {
        case .snapshot(let value):
            snapshot = value
            updateStatus()
        case .authenticated(let pc):
            revokedPCs.remove(pc.pcId)
            if case .verifying = pairing {
                pairing = .success(pcName: pc.name)
                Haptics.success()
            }
            updateStatus()
            Task { await checkLAN() }
        case .disconnected:
            updateStatus()
        case .received(let pcId, let message):
            handleIncoming(message, from: pcId)
        case .wake:
            Task { await flushOutbox(force: false) }
        case .paired(let pc):
            pairedPCs = CredentialStore.pairedPCs()
            pairing = .verifying(pcName: pc.pcName)
            updateStatus()
        case .pairingFailed(let failure):
            pairing = .failed(Self.message(for: failure))
            Haptics.warning()
        case .revoked(let pcId, _):
            revokedPCs.insert(pcId)
            updateStatus()
        case .incomingProgress(_, let offer, let received):
            updatePull(offer: offer, received: received)
        case .incomingFinished(let pcId, let offer, let file):
            finishPull(pcId: pcId, offer: offer, file: file)
        case .incomingFailed(_, let offer):
            failPull(offer: offer)
        }
    }

    static func message(for failure: PairingFailure) -> String {
        switch failure {
        case .timeout:
            return String(localized: "Couldn't find your PC. Make sure ClipDropper is running and Bluetooth is on, then scan a new code.")
        case .rejected(.noActivePairing):
            return String(localized: "The pairing code has expired. Choose Pair new iPhone on your PC and scan the new code.")
        case .rejected(.badProof):
            return String(localized: "The pairing code didn't match. Scan the code that is shown on your PC right now.")
        case .rejected(.rateLimited):
            return String(localized: "Too many attempts. Start pairing again on your PC.")
        case .rejected:
            return String(localized: "Your PC declined the pairing request.")
        case .protocolError:
            return String(localized: "Something went wrong while pairing. Please try again.")
        }
    }

    func updateStatus() {
        let next: LinkStatus
        if pairedPCs.isEmpty {
            next = .unpaired
        } else if snapshot.power == .off {
            next = .bluetoothOff
        } else if snapshot.power == .unauthorized {
            next = .unauthorized
        } else if let primary = snapshot.primary {
            next = .connected(pcName: primary.name, wifi: lanReachable)
        } else if let pc = pairedPCs.first, revokedPCs.contains(pc.pcId), pairedPCs.allSatisfy({ revokedPCs.contains($0.pcId) }) {
            next = .needsRepair(pcName: pc.pcName)
        } else {
            next = .searching(pcName: pairedPCs.first?.pcName)
        }
        if next != status {
            status = next
            publishSharedState()
        }
    }

    func checkLAN() async {
        guard let pc = primaryPC, snapshot.primary != nil, let target = CredentialStore.lanTarget(for: pc) else {
            lanReachable = false
            updateStatus()
            return
        }
        let host = await LANClient.shared.reachableHost(target)
        lanReachable = host != nil
        updateStatus()
    }

    func showToast(_ message: String, style: Toast.Style = .success) {
        let value = Toast(style: style, message: message)
        withAnimation(.spring(response: 0.35, dampingFraction: 0.85)) {
            toast = value
        }
        toastTask?.cancel()
        toastTask = Task { [weak self] in
            try? await Task.sleep(for: .seconds(2.6))
            guard !Task.isCancelled else { return }
            withAnimation(.easeOut(duration: 0.25)) {
                if self?.toast?.id == value.id {
                    self?.toast = nil
                }
            }
        }
    }

    func refreshOutboxCount() {
        pendingOutbox = OutboxStore.shared.items().count
    }

    func publishSharedState() {
        guard !isDemo else { return }
        var shared = SharedSnapshot.load()
        switch status {
        case .unpaired, .starting:
            shared.link = .unpaired
            shared.pcName = nil
        case .bluetoothOff, .unauthorized:
            shared.link = .off
            shared.pcName = pairedPCs.first?.pcName
        case .searching(let name):
            shared.link = .searching
            shared.pcName = name
        case .needsRepair(let name):
            shared.link = .searching
            shared.pcName = name
        case .connected(let name, let wifi):
            shared.link = wifi ? .bluetoothAndWiFi : .bluetooth
            shared.pcName = name
        }
        if let item = history.items.first {
            let kind = SharedItemKind(rawValue: item.kind.rawValue) ?? .text
            shared.lastItem = SharedLastItem(kind: kind, preview: String(item.preview.prefix(120)), incoming: item.incoming, date: item.date)
        } else {
            shared.lastItem = nil
        }
        shared.pendingCount = pendingOutbox
        shared.updatedAt = Date()
        shared.save()
        WidgetCenter.shared.reloadAllTimelines()
    }
}
