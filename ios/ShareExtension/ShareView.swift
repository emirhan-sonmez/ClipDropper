import SwiftUI

struct ShareView: View {
    let model: ShareModel

    var body: some View {
        VStack {
            Spacer()
            VStack(spacing: 18) {
                HStack(spacing: 12) {
                    ZStack {
                        RoundedRectangle(cornerRadius: 12, style: .continuous)
                            .fill(Color.accentColor.gradient)
                        Image(systemName: "drop.fill")
                            .font(.system(size: 20, weight: .semibold))
                            .foregroundStyle(.white)
                    }
                    .frame(width: 42, height: 42)
                    .accessibilityHidden(true)
                    VStack(alignment: .leading, spacing: 2) {
                        Text("ClipDropper")
                            .font(.headline)
                        if let name = model.pcName {
                            Text("To \(name)")
                                .font(.subheadline)
                                .foregroundStyle(.secondary)
                        }
                    }
                    Spacer()
                    Button {
                        model.close()
                    } label: {
                        Image(systemName: "xmark")
                            .font(.subheadline.weight(.bold))
                            .foregroundStyle(.secondary)
                            .frame(width: 30, height: 30)
                            .background(Color.secondary.opacity(0.14), in: Circle())
                    }
                    .accessibilityLabel(Text("Close"))
                }
                if !model.summary.isEmpty {
                    Text(model.summary)
                        .font(.subheadline)
                        .lineLimit(3)
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .padding(12)
                        .background(Color.secondary.opacity(0.1), in: RoundedRectangle(cornerRadius: 14, style: .continuous))
                }
                status
            }
            .padding(20)
            .background(.regularMaterial, in: RoundedRectangle(cornerRadius: 28, style: .continuous))
            .padding(12)
            .frame(maxWidth: 520)
        }
        .frame(maxWidth: .infinity)
        .tint(Color.accentColor)
        .animation(.spring(response: 0.35, dampingFraction: 0.85), value: model.phase)
    }

    @ViewBuilder
    private var status: some View {
        switch model.phase {
        case .loading:
            HStack(spacing: 10) {
                ProgressView()
                Text("Preparing…")
            }
            .frame(maxWidth: .infinity, alignment: .leading)
        case .sending(let done, let total):
            VStack(alignment: .leading, spacing: 8) {
                Text("Sending…")
                    .font(.subheadline.weight(.medium))
                ProgressView(value: Double(done), total: Double(max(total, 1)))
            }
        case .sent(let name):
            Label {
                Text("Sent to \(name)")
            } icon: {
                Image(systemName: "checkmark.circle.fill").foregroundStyle(.green)
            }
            .font(.headline)
            .frame(maxWidth: .infinity, alignment: .leading)
        case .queued(let message):
            Label {
                Text(message)
            } icon: {
                Image(systemName: "clock.fill").foregroundStyle(Color.accentColor)
            }
            .font(.subheadline)
            .frame(maxWidth: .infinity, alignment: .leading)
        case .notPaired:
            VStack(alignment: .leading, spacing: 6) {
                Text("ClipDropper isn't paired yet")
                    .font(.headline)
                Text("Open the ClipDropper app and scan the code on your PC first.")
                    .font(.subheadline)
                    .foregroundStyle(.secondary)
            }
            .frame(maxWidth: .infinity, alignment: .leading)
        case .failed(let message):
            Label {
                Text(message)
            } icon: {
                Image(systemName: "exclamationmark.triangle.fill").foregroundStyle(.orange)
            }
            .font(.subheadline)
            .frame(maxWidth: .infinity, alignment: .leading)
        }
    }
}
