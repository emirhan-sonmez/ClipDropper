import SwiftUI
import QuickLook

struct HistoryView: View {
    let model: AppModel
    @State private var preview: URL?
    @State private var confirmClear = false

    var body: some View {
        List {
            if model.history.items.isEmpty {
                EmptyHistory()
                    .listRowBackground(Color.clear)
                    .listRowInsets(EdgeInsets(top: 12, leading: 0, bottom: 12, trailing: 0))
            } else {
                ForEach(sections, id: \.title) { section in
                    Section {
                        ForEach(section.items) { item in
                            HistoryRow(item: item, model: model, preview: $preview)
                                .listRowBackground(Color.card)
                                .swipeActions(edge: .trailing, allowsFullSwipe: true) {
                                    Button(role: .destructive) {
                                        withAnimation { model.history.delete(item) }
                                    } label: {
                                        Label("Delete", systemImage: "trash")
                                    }
                                }
                                .swipeActions(edge: .leading) {
                                    if item.kind != .file {
                                        Button {
                                            model.copy(item)
                                        } label: {
                                            Label("Copy", systemImage: "doc.on.doc")
                                        }
                                        .tint(Color.accentColor)
                                    }
                                }
                        }
                    } header: {
                        Text(section.title)
                    }
                }
            }
        }
        .scrollContentBackground(.hidden)
        .background(Color.canvas.ignoresSafeArea())
        .navigationTitle("History")
        .toolbar {
            if !model.history.items.isEmpty {
                ToolbarItem(placement: .topBarTrailing) {
                    Button("Clear", role: .destructive) {
                        confirmClear = true
                    }
                }
            }
        }
        .confirmationDialog("Clear all history?", isPresented: $confirmClear, titleVisibility: .visible) {
            Button("Clear History", role: .destructive) {
                withAnimation { model.history.clear() }
            }
        } message: {
            Text("Received files stay in the Files app.")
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

    private struct DaySection {
        let title: String
        let items: [HistoryItem]
    }

    private var sections: [DaySection] {
        let calendar = Calendar.current
        let grouped = Dictionary(grouping: model.history.items) { calendar.startOfDay(for: $0.date) }
        return grouped.keys.sorted(by: >).map { day in
            let title: String
            if calendar.isDateInToday(day) {
                title = String(localized: "Today")
            } else if calendar.isDateInYesterday(day) {
                title = String(localized: "Yesterday")
            } else {
                title = day.formatted(.dateTime.weekday(.wide).day().month(.wide))
            }
            return DaySection(title: title, items: grouped[day] ?? [])
        }
    }
}
