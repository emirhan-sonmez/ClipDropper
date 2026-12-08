import SwiftUI

struct PairView: View {
    @Bindable var model: AppModel
    let demo: Bool
    @Environment(\.dismiss) private var dismiss
    @State private var camera: CameraAccess = .undetermined
    @State private var invalidCode = false

    var body: some View {
        NavigationStack {
            ScrollView {
                VStack(spacing: 24) {
                    viewfinder
                    stateView
                    steps
                }
                .padding(20)
                .readableWidth()
            }
            .background(Color.canvas.ignoresSafeArea())
            .navigationTitle("Pair with PC")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) {
                    Button(isFinished ? "Done" : "Cancel") {
                        if !isFinished { model.cancelPairing() }
                        dismiss()
                    }
                }
            }
        }
        .task {
            guard !demo else { return }
            camera = CameraAccess.current
            if camera == .undetermined {
                camera = await CameraAccess.request() ? .granted : .denied
            }
        }
    }

    private var isFinished: Bool {
        if case .success = model.pairing { return true }
        return false
    }

    private var isBusy: Bool {
        switch model.pairing {
        case .connecting, .verifying: return true
        default: return false
        }
    }

    @ViewBuilder
    private var viewfinder: some View {
        ZStack {
            if !demo && camera == .granted && model.pairing == .idle {
                QRScannerView { code in
                    if model.handleScanned(code) {
                        Haptics.success()
                        return true
                    }
                    Haptics.warning()
                    invalidCode = true
                    return false
                }
            } else {
                LinearGradient(colors: [Color.accentColor.opacity(0.18), Color.accentColor.opacity(0.05)], startPoint: .topLeading, endPoint: .bottomTrailing)
                Image(systemName: placeholderSymbol)
                    .font(.system(size: 76, weight: .light))
                    .foregroundStyle(Color.accentColor.opacity(0.85))
                    .symbolEffect(.pulse, isActive: isBusy)
            }
            ViewfinderFrame()
                .padding(36)
        }
        .aspectRatio(1, contentMode: .fit)
        .frame(maxWidth: 360)
        .clipShape(RoundedRectangle(cornerRadius: 28, style: .continuous))
        .overlay(RoundedRectangle(cornerRadius: 28, style: .continuous).strokeBorder(Color.cardStroke, lineWidth: 1))
        .accessibilityElement()
        .accessibilityLabel(Text("Camera viewfinder for the pairing code"))
    }

    private var placeholderSymbol: String {
        switch model.pairing {
        case .success: return "checkmark.circle.fill"
        case .failed: return "exclamationmark.triangle"
        case .connecting, .verifying: return "dot.radiowaves.left.and.right"
        case .idle: return camera == .denied ? "camera.fill" : "qrcode"
        }
    }

    @ViewBuilder
    private var stateView: some View {
        switch model.pairing {
        case .idle:
            if camera == .denied && !demo {
                VStack(spacing: 12) {
                    Text("Camera access is off")
                        .font(.headline)
                    Text("Allow camera access in Settings to scan the code, or open the code with the iPhone Camera app.")
                        .font(.subheadline)
                        .foregroundStyle(.secondary)
                        .multilineTextAlignment(.center)
                    Button("Open Settings") {
                        if let url = URL(string: UIApplication.openSettingsURLString) {
                            UIApplication.shared.open(url)
                        }
                    }
                    .buttonStyle(.bordered)
                }
            } else {
                VStack(spacing: 6) {
                    Text("Scan the code on your PC")
                        .font(.title3.weight(.semibold))
                    Group {
                        if invalidCode {
                            Text("That isn't a ClipDropper pairing code.")
                                .foregroundStyle(Color.orange)
                        } else {
                            Text("Pairing uses Bluetooth, so no Wi-Fi is needed.")
                                .foregroundStyle(.secondary)
                        }
                    }
                    .font(.subheadline)
                    .multilineTextAlignment(.center)
                }
            }
        case .connecting(let name):
            progressLabel(String(localized: "Connecting to \(name)…"))
        case .verifying(let name):
            progressLabel(String(localized: "Securing the connection to \(name)…"))
        case .success(let name):
            VStack(spacing: 14) {
                Text("Paired with \(name)")
                    .font(.title3.weight(.semibold))
                Text("Copy something on your PC — it's ready to paste here.")
                    .font(.subheadline)
                    .foregroundStyle(.secondary)
                    .multilineTextAlignment(.center)
                Button {
                    dismiss()
                } label: {
                    Text("Done").frame(maxWidth: .infinity)
                }
                .buttonStyle(.borderedProminent)
                .controlSize(.large)
            }
        case .failed(let message):
            VStack(spacing: 14) {
                Text(message)
                    .font(.subheadline)
                    .multilineTextAlignment(.center)
                Button {
                    invalidCode = false
                    model.resetPairing()
                } label: {
                    Text("Scan Again").frame(maxWidth: .infinity)
                }
                .buttonStyle(.borderedProminent)
                .controlSize(.large)
            }
        }
    }

    private func progressLabel(_ text: String) -> some View {
        HStack(spacing: 10) {
            ProgressView()
            Text(text)
                .font(.headline)
        }
        .accessibilityElement(children: .combine)
    }

    private var steps: some View {
        VStack(alignment: .leading, spacing: 14) {
            StepRow(number: 1, text: "Open ClipDropper on your Windows PC.")
            StepRow(number: 2, text: "Choose Pair new iPhone from the tray menu.")
            StepRow(number: 3, text: "Point this camera at the code. It works for two minutes.")
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .card(padding: 18)
    }
}

struct StepRow: View {
    let number: Int
    let text: LocalizedStringKey

    var body: some View {
        HStack(alignment: .firstTextBaseline, spacing: 12) {
            Text("\(number)")
                .font(.subheadline.weight(.bold))
                .foregroundStyle(Color.accentColor)
                .frame(width: 26, height: 26)
                .background(Color.accentColor.opacity(0.14), in: Circle())
            Text(text)
                .font(.subheadline)
                .fixedSize(horizontal: false, vertical: true)
        }
        .accessibilityElement(children: .combine)
    }
}

struct ViewfinderFrame: View {
    var body: some View {
        GeometryReader { proxy in
            let length = min(proxy.size.width, proxy.size.height) * 0.18
            ZStack {
                ForEach(0..<4, id: \.self) { corner in
                    CornerShape(length: length)
                        .stroke(Color.white.opacity(0.95), style: StrokeStyle(lineWidth: 4, lineCap: .round, lineJoin: .round))
                        .shadow(color: .black.opacity(0.25), radius: 4)
                        .rotationEffect(.degrees(Double(corner) * 90))
                }
            }
        }
        .accessibilityHidden(true)
    }
}

struct CornerShape: Shape {
    let length: CGFloat

    func path(in rect: CGRect) -> Path {
        var path = Path()
        path.move(to: CGPoint(x: rect.minX, y: rect.minY + length))
        path.addLine(to: CGPoint(x: rect.minX, y: rect.minY + 12))
        path.addQuadCurve(to: CGPoint(x: rect.minX + 12, y: rect.minY), control: CGPoint(x: rect.minX, y: rect.minY))
        path.addLine(to: CGPoint(x: rect.minX + length, y: rect.minY))
        return path
    }
}
