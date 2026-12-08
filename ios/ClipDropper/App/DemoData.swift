import SwiftUI
import ClipKit

@MainActor
enum DemoData {
    static func model(screen: String) -> AppModel {
        let settings = AppSettings.demo(onboarded: screen != "onboarding")
        let history = HistoryStore(persist: false)
        let model = AppModel(settings: settings, history: history, ble: BLECentral(), demo: true)
        let pcId = Hex.decode("007e610fc6028a01594cb72f85ab63db") ?? Data(count: 16)
        let pc = PairedPC(pcId: pcId, pcName: "EMIR-PC", certFp: Data(count: 32), deviceKey: Data(count: 32), pairedAt: Date().addingTimeInterval(-86_400 * 12))
        let laptop = PairedPC(pcId: Data(repeating: 7, count: 16), pcName: "Studio Laptop", certFp: Data(count: 32), deviceKey: Data(count: 32), pairedAt: Date().addingTimeInterval(-86_400 * 40))
        model.pairedPCs = [pc, laptop]
        model.snapshot = BLESnapshot(power: .on, linked: [LinkedPC(pcId: pcId, name: "EMIR-PC")], primary: LinkedPC(pcId: pcId, name: "EMIR-PC"), busy: false, scanning: false, pairing: false)
        model.status = .connected(pcName: "EMIR-PC", wifi: true)
        history.replaceAll(items())
        if screen == "home" {
            model.transfers = [
                TransferItem(id: UUID(), name: "Thesis draft v4.pdf", kind: .file, incoming: true, total: 48_200_000, done: 31_700_000, startedAt: Date().addingTimeInterval(-7.2), viaBluetooth: false)
            ]
            model.clipboardHint = .link
        }
        return model
    }

    static func items() -> [HistoryItem] {
        let now = Date()
        let sunset = image(name: "demo-sunset.jpg", colors: [UIColor(red: 1, green: 0.55, blue: 0.25, alpha: 1), UIColor(red: 0.55, green: 0.2, blue: 0.45, alpha: 1)])
        let sketch = image(name: "demo-board.png", colors: [UIColor(red: 0.2, green: 0.45, blue: 0.9, alpha: 1), UIColor(red: 0.1, green: 0.8, blue: 0.7, alpha: 1)])
        return [
            HistoryItem(id: UUID(), kind: .link, incoming: true, date: now.addingTimeInterval(-40), pcName: "EMIR-PC", text: "https://developer.apple.com/documentation/corebluetooth"),
            HistoryItem(id: UUID(), kind: .image, incoming: false, date: now.addingTimeInterval(-6 * 60), pcName: "EMIR-PC", fileName: "IMG_2041.jpg", location: sunset, size: 2_400_000),
            HistoryItem(id: UUID(), kind: .text, incoming: true, date: now.addingTimeInterval(-25 * 60), pcName: "EMIR-PC", text: "Meeting moved to 15:30 — room B204. Bring the signed forms."),
            HistoryItem(id: UUID(), kind: .file, incoming: true, date: now.addingTimeInterval(-2 * 3600), pcName: "EMIR-PC", fileName: "Q4 Budget.xlsx", location: "documents/Q4 Budget.xlsx", size: 182_000),
            HistoryItem(id: UUID(), kind: .image, incoming: true, date: now.addingTimeInterval(-5 * 3600), pcName: "EMIR-PC", fileName: "Whiteboard.png", location: sketch, size: 940_000),
            HistoryItem(id: UUID(), kind: .text, incoming: false, date: now.addingTimeInterval(-27 * 3600), pcName: "Studio Laptop", text: "ssh deploy@build-01 -p 2222"),
            HistoryItem(id: UUID(), kind: .file, incoming: false, date: now.addingTimeInterval(-30 * 3600), pcName: "Studio Laptop", fileName: "Lecture 7 notes.pdf", size: 3_100_000)
        ]
    }

    static func image(name: String, colors: [UIColor]) -> String? {
        let url = FileManager.default.temporaryDirectory.appendingPathComponent(name)
        let size = CGSize(width: 240, height: 240)
        let renderer = UIGraphicsImageRenderer(size: size)
        let image = renderer.image { context in
            let cg = context.cgContext
            let gradient = CGGradient(colorsSpace: CGColorSpaceCreateDeviceRGB(), colors: colors.map(\.cgColor) as CFArray, locations: [0, 1])
            if let gradient {
                cg.drawLinearGradient(gradient, start: .zero, end: CGPoint(x: size.width, y: size.height), options: [])
            }
            UIColor.white.withAlphaComponent(0.35).setFill()
            cg.fillEllipse(in: CGRect(x: 120, y: 40, width: 70, height: 70))
            UIColor.black.withAlphaComponent(0.18).setFill()
            cg.fill(CGRect(x: 0, y: 170, width: 240, height: 70))
        }
        guard let data = image.jpegData(compressionQuality: 0.9), (try? data.write(to: url)) != nil else { return nil }
        return "absolute/" + url.path
    }
}
