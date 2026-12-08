import SwiftUI
import QuickLook

struct HomeView: View {
    @Bindable var model: AppModel
    @State private var showSettings = false
    @State private var preview: URL?

    var body: some View {
        NavigationStack {
            ScrollView {
                VStack(alignment: .leading, spacing: 20) {
                    StatusCard(model: model)
                    if let hint = model.clipboardHint, model.isConnected || !model.pairedPCs.isEmpty {
                        ClipboardBanner(model: model, hint: hint)
                    }
                    SendActions(model: model)
                    if !model.transfers.isEmpty {
                        VStack(spacing: 10) {
                            ForEach(model.transfers) { transfer in
                                TransferCard(transfer: transfer)
                                    .transition(.opacity.combined(with: .scale(scale: 0.97)))
                            }
                        }
                    }
                    if model.pendingOutbox > 0 {
                        OutboxRow(count: model.pendingOutbox)
                    }
                    RecentSection(model: model, preview: $preview)
                }
                .padding(.horizontal, 20)
                .padding(.top, 8)
                .padding(.bottom, 40)
                .readableWidth()
                .animation(.spring(response: 0.4, dampingFraction: 0.88), value: model.transfers)
                .animation(.spring(response: 0.4, dampingFraction: 0.88), value: model.clipboardHint)
            }
            .background(Color.canvas.ignoresSafeArea())
            .navigationTitle("ClipDropper")
            .toolbar {
                ToolbarItem(placement: .topBarTrailing) {
                    Button {
                        showSettings = true
                    } label: {
                        Image(systemName: "gearshape")
                    }
                    .accessibilityLabel(Text("Settings"))
                }
            }
            .navigationDestination(isPresented: $model.showHistory) {
                HistoryView(model: model)
            }
            .refreshable {
                model.becameActive()
            }
        }
        .sheet(isPresented: $showSettings) {
            NavigationStack {
                SettingsView(model: model, settings: model.settings, isSheet: true)
            }
        }
        .sheet(isPresented: $model.showPairSheet, onDismiss: { model.resetPairing() }) {
            PairView(model: model, demo: false)
        }
        .quickLookPreview($preview)
        .overlay(alignment: .bottom) {
            if let toast = model.toast {
                ToastView(toast: toast)
                    .padding(.bottom, 12)
                    .transition(.move(edge: .bottom).combined(with: .opacity))
            }
        }
    }
}

struct RecentSection: View {
    let model: AppModel
    @Binding var preview: URL?

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            SectionHeader(title: "Recent") {
                if !model.history.items.isEmpty {
                    Button("See All") {
                        model.showHistory = true
                    }
                    .font(.subheadline.weight(.medium))
                }
            }
            if model.history.items.isEmpty {
                EmptyHistory()
            } else {
                VStack(spacing: 0) {
                    let items = Array(model.history.items.prefix(5))
                    ForEach(items) { item in
                        HistoryRow(item: item, model: model, preview: $preview)
                            .padding(.vertical, 10)
                        if item.id != items.last?.id {
                            Divider()
                                .padding(.leading, 58)
                        }
                    }
                }
                .card(padding: 14)
            }
        }
    }
}

struct EmptyHistory: View {
    var body: some View {
        VStack(spacing: 10) {
            Image(systemName: "drop.fill")
                .font(.system(size: 30, weight: .medium))
                .foregroundStyle(Color.accentColor.gradient)
            Text("Nothing here yet")
                .font(.subheadline.weight(.semibold))
            Text("Copy something on your PC or send something from here. It will show up in this list.")
                .font(.footnote)
                .foregroundStyle(.secondary)
                .multilineTextAlignment(.center)
        }
        .frame(maxWidth: .infinity)
        .padding(.vertical, 10)
        .card(padding: 18)
    }
}
