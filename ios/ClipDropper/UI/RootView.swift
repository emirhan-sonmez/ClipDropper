import SwiftUI

struct RootView: View {
    @Bindable var model: AppModel
    let demoScreen: String?

    var body: some View {
        content
            .tint(Color.accentColor)
    }

    @ViewBuilder
    private var content: some View {
        switch demoScreen {
        case "onboarding":
            OnboardingView(model: model, demo: true)
        case "settings":
            NavigationStack {
                SettingsView(model: model, settings: model.settings, isSheet: false)
            }
        case "history":
            NavigationStack {
                HistoryView(model: model)
            }
        case "pair":
            PairView(model: model, demo: true)
        case "home":
            HomeView(model: model)
        default:
            if model.settings.onboarded {
                HomeView(model: model)
                    .transition(.opacity)
            } else {
                OnboardingView(model: model, demo: false)
                    .transition(.opacity)
            }
        }
    }
}
