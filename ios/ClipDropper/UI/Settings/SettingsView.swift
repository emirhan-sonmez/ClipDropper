import SwiftUI

struct SettingsView: View {
    let model: AppModel
    @Bindable var settings: AppSettings
    let isSheet: Bool
    @Environment(\.dismiss) private var dismiss
    @State private var pendingForget: PairedPC?

    var body: some View {
        Form {
            Section {
                if model.pairedPCs.isEmpty {
                    Text("No PCs paired yet.")
                        .foregroundStyle(.secondary)
                }
                ForEach(model.pairedPCs) { pc in
                    PairedPCRow(pc: pc, connected: model.snapshot.linked.contains { $0.pcId == pc.pcId }, revoked: model.revokedPCs.contains(pc.pcId))
                        .swipeActions {
                            Button("Forget", role: .destructive) {
                                pendingForget = pc
                            }
                        }
                        .contextMenu {
                            Button(role: .destructive) {
                                pendingForget = pc
                            } label: {
                                Label("Forget This PC", systemImage: "trash")
                            }
                        }
                }
                Button {
                    model.showPairSheet = true
                    if isSheet { dismiss() }
                } label: {
                    Label("Pair New PC", systemImage: "plus.circle.fill")
                }
            } header: {
                Text("Paired PCs")
            } footer: {
                Text("Swipe left on a PC to forget it. You can pair it again at any time.")
            }

            Section {
                Toggle(isOn: $settings.autoCopy) {
                    Label("Copy Incoming Items", systemImage: "doc.on.clipboard")
                }
                Toggle(isOn: $settings.notifications) {
                    Label("Notifications", systemImage: "bell.badge")
                }
                .onChange(of: settings.notifications) { _, enabled in
                    if enabled { model.notifications.requestAuthorization() }
                }
                Button {
                    if let url = URL(string: "shareddocuments://" + Storage.documents.path) {
                        UIApplication.shared.open(url)
                    }
                } label: {
                    LabeledContent {
                        Image(systemName: "arrow.up.forward.app")
                            .foregroundStyle(.secondary)
                    } label: {
                        Label("Received Files", systemImage: "folder")
                    }
                }
                .foregroundStyle(.primary)
            } header: {
                Text("Receiving")
            } footer: {
                Text("Text and images from your PC go straight to the clipboard. Files are saved in Files › On My iPhone › ClipDropper.")
            }

            Section {
                InfoRow(symbol: "square.and.arrow.up", title: "Share Sheet", detail: "Share anything to ClipDropper to send it to your PC.")
                InfoRow(symbol: "hand.tap", title: "Back Tap & Action Button", detail: "Run the Send Clipboard to PC shortcut from Settings › Accessibility › Touch › Back Tap, or assign it to the Action button.")
                InfoRow(symbol: "switch.2", title: "Control Center", detail: "Add the Send Clipboard control from the controls gallery.")
            } header: {
                Text("Send Without Opening the App")
            }

            Section {
                LabeledContent("Version", value: Self.version)
                Link(destination: URL(string: "https://github.com/emirhan-sonmez/ClipDropper")!) {
                    Label("Source Code", systemImage: "chevron.left.forwardslash.chevron.right")
                }
                NavigationLink {
                    LicenseView()
                } label: {
                    Label("Licence", systemImage: "doc.text")
                }
            } header: {
                Text("About")
            } footer: {
                Text("ClipDropper talks only to your own PC. Pairing and every message are end-to-end encrypted; nothing goes through a server.")
            }
        }
        .scrollContentBackground(.hidden)
        .background(Color.canvas.ignoresSafeArea())
        .navigationTitle("Settings")
        .toolbar {
            if isSheet {
                ToolbarItem(placement: .confirmationAction) {
                    Button("Done") { dismiss() }
                }
            }
        }
        .confirmationDialog(
            "Forget this PC?",
            isPresented: Binding(get: { pendingForget != nil }, set: { if !$0 { pendingForget = nil } }),
            titleVisibility: .visible,
            presenting: pendingForget
        ) { pc in
            Button("Forget \(pc.pcName)", role: .destructive) {
                model.forget(pc)
            }
        } message: { pc in
            Text("You will need to scan a new code on \(pc.pcName) to pair again.")
        }
    }

    static var version: String {
        let short = Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "2.0"
        let build = Bundle.main.object(forInfoDictionaryKey: "CFBundleVersion") as? String ?? "1"
        return "\(short) (\(build))"
    }
}

struct PairedPCRow: View {
    let pc: PairedPC
    let connected: Bool
    let revoked: Bool

    var body: some View {
        HStack(spacing: 12) {
            SymbolBadge(systemName: "laptopcomputer", size: 38, filled: connected)
            VStack(alignment: .leading, spacing: 2) {
                Text(pc.pcName)
                    .font(.body.weight(.medium))
                Group {
                    if revoked {
                        Text("Needs pairing again")
                            .foregroundStyle(.orange)
                    } else if connected {
                        Text("Connected")
                            .foregroundStyle(Color.accentColor)
                    } else {
                        Text("Paired \(pc.pairedAt.formatted(date: .abbreviated, time: .omitted))")
                            .foregroundStyle(.secondary)
                    }
                }
                .font(.caption)
            }
        }
        .padding(.vertical, 2)
        .accessibilityElement(children: .combine)
    }
}

struct InfoRow: View {
    let symbol: String
    let title: LocalizedStringKey
    let detail: LocalizedStringKey

    var body: some View {
        HStack(alignment: .top, spacing: 12) {
            Image(systemName: symbol)
                .font(.body.weight(.semibold))
                .foregroundStyle(Color.accentColor)
                .frame(width: 28)
            VStack(alignment: .leading, spacing: 3) {
                Text(title)
                    .font(.subheadline.weight(.semibold))
                Text(detail)
                    .font(.footnote)
                    .foregroundStyle(.secondary)
                    .fixedSize(horizontal: false, vertical: true)
            }
        }
        .padding(.vertical, 2)
        .accessibilityElement(children: .combine)
    }
}

struct LicenseView: View {
    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 16) {
                Text("ClipDropper is free and open-source software, released under the MIT Licence.")
                    .font(.body)
                Text(Self.mit)
                    .font(.footnote.monospaced())
                    .foregroundStyle(.secondary)
                    .textSelection(.enabled)
                Text("The iOS app uses only Apple system frameworks.")
                    .font(.footnote)
                    .foregroundStyle(.secondary)
            }
            .padding(20)
            .readableWidth()
        }
        .background(Color.canvas.ignoresSafeArea())
        .navigationTitle("Licence")
        .navigationBarTitleDisplayMode(.inline)
    }

    static let mit = """
    MIT License

    Copyright (c) 2026 Emirhan Sonmez

    Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files (the "Software"), to deal in the Software without restriction, including without limitation the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is furnished to do so, subject to the following conditions:

    The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.

    THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
    """
}
