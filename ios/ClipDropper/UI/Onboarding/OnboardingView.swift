import SwiftUI

struct OnboardingView: View {
    @Bindable var model: AppModel
    let demo: Bool
    @State private var page = 0

    var body: some View {
        VStack(spacing: 0) {
            TabView(selection: $page) {
                InstallPage().tag(0)
                ScanPage().tag(1)
                DonePage().tag(2)
            }
            .tabViewStyle(.page(indexDisplayMode: .never))
            .animation(.easeInOut, value: page)

            VStack(spacing: 16) {
                PageDots(count: 3, current: page)
                primaryButton
                secondaryButton
            }
            .padding(.horizontal, 24)
            .padding(.bottom, 16)
            .readableWidth()
        }
        .background(Color.canvas.ignoresSafeArea())
        .sheet(isPresented: $model.showPairSheet, onDismiss: {
            if case .success = model.pairing {
                page = 2
            }
            model.resetPairing()
        }) {
            PairView(model: model, demo: demo)
        }
    }

    @ViewBuilder
    private var primaryButton: some View {
        switch page {
        case 0:
            Button {
                withAnimation { page = 1 }
            } label: {
                Text("Continue").frame(maxWidth: .infinity)
            }
            .buttonStyle(.borderedProminent)
            .controlSize(.large)
        case 1:
            Button {
                model.startBluetooth()
                model.showPairSheet = true
            } label: {
                Label("Scan Pairing Code", systemImage: "qrcode.viewfinder").frame(maxWidth: .infinity)
            }
            .buttonStyle(.borderedProminent)
            .controlSize(.large)
        default:
            Button {
                withAnimation { model.completeOnboarding() }
            } label: {
                Text("Start Using ClipDropper").frame(maxWidth: .infinity)
            }
            .buttonStyle(.borderedProminent)
            .controlSize(.large)
        }
    }

    @ViewBuilder
    private var secondaryButton: some View {
        if page == 1 {
            Button("Pair Later") {
                withAnimation { page = 2 }
            }
            .font(.subheadline.weight(.medium))
        } else {
            Color.clear.frame(height: 20)
        }
    }
}

struct PageDots: View {
    let count: Int
    let current: Int

    var body: some View {
        HStack(spacing: 8) {
            ForEach(0..<count, id: \.self) { index in
                Capsule()
                    .fill(index == current ? Color.accentColor : Color.secondary.opacity(0.3))
                    .frame(width: index == current ? 22 : 8, height: 8)
            }
        }
        .animation(.spring(response: 0.35, dampingFraction: 0.8), value: current)
        .accessibilityElement()
        .accessibilityLabel(Text("Step \(current + 1) of \(count)"))
    }
}

struct OnboardingHero: View {
    let symbol: String
    var useIcon = false

    var body: some View {
        ZStack {
            Circle()
                .fill(Color.accentColor.opacity(0.12))
                .frame(width: 168, height: 168)
            Circle()
                .fill(Color.accentColor.opacity(0.08))
                .frame(width: 216, height: 216)
            if useIcon {
                Image("BrandIcon")
                    .resizable()
                    .scaledToFit()
                    .frame(width: 112, height: 112)
                    .clipShape(RoundedRectangle(cornerRadius: 26, style: .continuous))
                    .shadow(color: .black.opacity(0.18), radius: 16, x: 0, y: 10)
            } else {
                Image(systemName: symbol)
                    .font(.system(size: 64, weight: .medium))
                    .foregroundStyle(Color.accentColor.gradient)
                    .symbolRenderingMode(.hierarchical)
            }
        }
        .accessibilityHidden(true)
    }
}

struct OnboardingPage<Content: View>: View {
    let symbol: String
    var useIcon = false
    let title: LocalizedStringKey
    let message: LocalizedStringKey
    @ViewBuilder var content: () -> Content

    var body: some View {
        ScrollView {
            VStack(spacing: 22) {
                OnboardingHero(symbol: symbol, useIcon: useIcon)
                    .padding(.top, 36)
                VStack(spacing: 10) {
                    Text(title)
                        .font(.largeTitle.weight(.bold))
                        .multilineTextAlignment(.center)
                    Text(message)
                        .font(.body)
                        .foregroundStyle(.secondary)
                        .multilineTextAlignment(.center)
                        .fixedSize(horizontal: false, vertical: true)
                }
                content()
            }
            .padding(.horizontal, 28)
            .padding(.bottom, 24)
            .readableWidth()
        }
        .scrollBounceBehavior(.basedOnSize)
    }
}

struct InstallPage: View {
    var body: some View {
        OnboardingPage(symbol: "drop.fill", useIcon: true, title: "Install the PC app", message: "ClipDropper links your iPhone and your Windows PC. Copy on one, paste on the other. Photos and files too.") {
            VStack(alignment: .leading, spacing: 14) {
                FeatureRow(symbol: "laptopcomputer.and.arrow.down", title: "Get ClipDropper for Windows", detail: "github.com/emirhan-sonmez/ClipDropper")
                FeatureRow(symbol: "lock.shield", title: "Private by design", detail: "Your devices talk directly. No account, no cloud.")
                FeatureRow(symbol: "bolt.horizontal", title: "Fast on Wi-Fi, works without it", detail: "Bluetooth keeps it going on guest and school networks.")
            }
            .card(padding: 18)
        }
    }
}

struct ScanPage: View {
    var body: some View {
        OnboardingPage(symbol: "qrcode.viewfinder", title: "Pair with one scan", message: "On your PC, choose Pair new iPhone and scan the code. ClipDropper will ask for a few permissions:") {
            VStack(alignment: .leading, spacing: 14) {
                FeatureRow(symbol: "dot.radiowaves.left.and.right", title: "Bluetooth", detail: "Finds your PC and keeps the link alive in the background.")
                FeatureRow(symbol: "camera", title: "Camera", detail: "Reads the pairing code. Nothing is recorded.")
                FeatureRow(symbol: "network", title: "Local Network", detail: "Sends large files straight over your Wi-Fi.")
                FeatureRow(symbol: "bell.badge", title: "Notifications", detail: "Tells you when something arrives from your PC.")
            }
            .card(padding: 18)
        }
    }
}

struct DonePage: View {
    var body: some View {
        OnboardingPage(symbol: "checkmark.seal.fill", title: "You're all set", message: "Here is how ClipDropper fits into your day.") {
            VStack(alignment: .leading, spacing: 14) {
                FeatureRow(symbol: "doc.on.clipboard", title: "Copy on your PC", detail: "It lands on this iPhone's clipboard, ready to paste.")
                FeatureRow(symbol: "square.and.arrow.up", title: "Share to ClipDropper", detail: "Send links, photos and files from any app.")
                FeatureRow(symbol: "hand.tap", title: "Back Tap or Action button", detail: "Run Send Clipboard to PC without opening the app.")
            }
            .card(padding: 18)
        }
    }
}

struct FeatureRow: View {
    let symbol: String
    let title: LocalizedStringKey
    let detail: LocalizedStringKey

    var body: some View {
        HStack(alignment: .top, spacing: 14) {
            SymbolBadge(systemName: symbol, size: 38)
            VStack(alignment: .leading, spacing: 2) {
                Text(title)
                    .font(.subheadline.weight(.semibold))
                Text(detail)
                    .font(.footnote)
                    .foregroundStyle(.secondary)
                    .fixedSize(horizontal: false, vertical: true)
            }
            Spacer(minLength: 0)
        }
        .accessibilityElement(children: .combine)
    }
}
