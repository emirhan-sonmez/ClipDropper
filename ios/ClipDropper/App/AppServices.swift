import SwiftUI

struct DemoConfig {
    let screen: String

    static func fromLaunchArguments() -> DemoConfig? {
        let args = ProcessInfo.processInfo.arguments
        guard args.contains("-demo") else { return nil }
        var screen = "home"
        if let index = args.firstIndex(of: "-screen"), index + 1 < args.count {
            screen = args[index + 1]
        }
        return DemoConfig(screen: screen)
    }
}

@MainActor
final class AppServices {
    static let shared = AppServices()

    let demo: DemoConfig?
    let model: AppModel

    private init() {
        let demo = DemoConfig.fromLaunchArguments()
        self.demo = demo
        if let demo {
            model = DemoData.model(screen: demo.screen)
        } else {
            model = AppModel(settings: AppSettings(), history: HistoryStore(), ble: BLECentral(), demo: false)
        }
    }
}

final class AppDelegate: NSObject, UIApplicationDelegate {
    func application(_ application: UIApplication, didFinishLaunchingWithOptions launchOptions: [UIApplication.LaunchOptionsKey: Any]? = nil) -> Bool {
        AppServices.shared.model.launch()
        return true
    }
}

@main
struct ClipDropperApp: App {
    @UIApplicationDelegateAdaptor(AppDelegate.self) private var delegate
    @Environment(\.scenePhase) private var scenePhase

    var body: some Scene {
        WindowGroup {
            RootView(model: AppServices.shared.model, demoScreen: AppServices.shared.demo?.screen)
                .onOpenURL { url in
                    AppServices.shared.model.handleURL(url)
                }
        }
        .onChange(of: scenePhase) { _, phase in
            if phase == .active {
                AppServices.shared.model.becameActive()
            }
        }
    }
}
