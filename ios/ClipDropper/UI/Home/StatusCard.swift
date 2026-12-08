import SwiftUI

struct LinkIndicator: View {
    let connected: Bool
    let searching: Bool
    let symbol: String
    @State private var pulse = false
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    var body: some View {
        ZStack {
            if searching && !reduceMotion {
                ForEach(0..<2, id: \.self) { ring in
                    Circle()
                        .stroke(Color.accentColor.opacity(0.35), lineWidth: 1.5)
                        .scaleEffect(pulse ? 1.6 : 0.9)
                        .opacity(pulse ? 0 : 0.9)
                        .animation(.easeOut(duration: 2.2).repeatForever(autoreverses: false).delay(Double(ring) * 1.1), value: pulse)
                }
            }
            if connected {
                Circle()
                    .fill(Color.accentColor.opacity(0.22))
                    .blur(radius: 10)
                    .scaleEffect(pulse && !reduceMotion ? 1.18 : 0.96)
                    .animation(reduceMotion ? nil : .easeInOut(duration: 2.4).repeatForever(autoreverses: true), value: pulse)
            }
            Circle()
                .fill(connected ? AnyShapeStyle(Color.accentColor.gradient) : AnyShapeStyle(Color.accentColor.opacity(0.13)))
            Image(systemName: symbol)
                .font(.system(size: 24, weight: .semibold))
                .foregroundStyle(connected ? Color.white : Color.accentColor)
                .symbolRenderingMode(.hierarchical)
        }
        .frame(width: 60, height: 60)
        .onAppear { pulse = true }
        .accessibilityHidden(true)
    }
}

struct StatusCard: View {
    let model: AppModel

    private var title: String {
        switch model.status {
        case .starting: return String(localized: "Starting…")
        case .unpaired: return String(localized: "Not paired yet")
        case .bluetoothOff: return String(localized: "Bluetooth is off")
        case .unauthorized: return String(localized: "Bluetooth access needed")
        case .searching(let name): return name ?? String(localized: "Your PC")
        case .connected(let name, _): return name
        case .needsRepair(let name): return name
        }
    }

    private var subtitle: String {
        switch model.status {
        case .starting: return String(localized: "Getting ready")
        case .unpaired: return String(localized: "Pair with your PC to start syncing.")
        case .bluetoothOff: return String(localized: "Turn on Bluetooth to reach your PC.")
        case .unauthorized: return String(localized: "Allow Bluetooth so ClipDropper can find your PC.")
        case .searching: return String(localized: "Looking for your PC…")
        case .connected(_, let wifi): return wifi ? String(localized: "Bluetooth + Wi-Fi") : String(localized: "Bluetooth")
        case .needsRepair: return String(localized: "This PC no longer recognizes this device. Pair again.")
        }
    }

    private var symbol: String {
        switch model.status {
        case .unpaired, .starting: return "drop.fill"
        case .bluetoothOff, .unauthorized: return "antenna.radiowaves.left.and.right.slash"
        case .needsRepair: return "exclamationmark.triangle.fill"
        case .searching, .connected: return "laptopcomputer"
        }
    }

    private var isConnected: Bool {
        if case .connected = model.status { return true }
        return false
    }

    private var isSearching: Bool {
        if case .searching = model.status { return true }
        return false
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            HStack(spacing: 16) {
                LinkIndicator(connected: isConnected, searching: isSearching, symbol: symbol)
                VStack(alignment: .leading, spacing: 5) {
                    Text(title)
                        .font(.title3.weight(.semibold))
                        .lineLimit(2)
                    HStack(spacing: 6) {
                        if case .connected(_, let wifi) = model.status {
                            Image(systemName: "dot.radiowaves.left.and.right")
                            if wifi {
                                Image(systemName: "wifi")
                            }
                        }
                        Text(subtitle)
                    }
                    .font(.subheadline)
                    .foregroundStyle(isConnected ? Color.accentColor : Color.secondary)
                }
                Spacer(minLength: 0)
            }
            .accessibilityElement(children: .combine)
            .accessibilityLabel(Text("\(title), \(subtitle)"))
            actionButton
        }
        .card(padding: 18)
        .animation(.spring(response: 0.4, dampingFraction: 0.9), value: model.status)
    }

    @ViewBuilder
    private var actionButton: some View {
        switch model.status {
        case .unpaired:
            Button {
                model.showPairSheet = true
            } label: {
                Label("Pair with PC", systemImage: "qrcode.viewfinder")
                    .frame(maxWidth: .infinity)
            }
            .buttonStyle(.borderedProminent)
            .controlSize(.large)
        case .needsRepair:
            Button {
                model.showPairSheet = true
            } label: {
                Label("Pair Again", systemImage: "qrcode.viewfinder")
                    .frame(maxWidth: .infinity)
            }
            .buttonStyle(.borderedProminent)
            .controlSize(.large)
        case .unauthorized:
            Button {
                if let url = URL(string: UIApplication.openSettingsURLString) {
                    UIApplication.shared.open(url)
                }
            } label: {
                Label("Open Settings", systemImage: "gear")
                    .frame(maxWidth: .infinity)
            }
            .buttonStyle(.bordered)
            .controlSize(.large)
        default:
            EmptyView()
        }
    }
}
