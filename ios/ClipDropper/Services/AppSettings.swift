import Foundation
import Observation

@MainActor
@Observable
final class AppSettings {
    private let defaults: UserDefaults

    var autoCopy: Bool {
        didSet { defaults.set(autoCopy, forKey: "autoCopy") }
    }

    var notifications: Bool {
        didSet { defaults.set(notifications, forKey: "notifications") }
    }

    var onboarded: Bool {
        didSet { defaults.set(onboarded, forKey: "onboarded") }
    }

    init(defaults: UserDefaults = .standard) {
        self.defaults = defaults
        defaults.register(defaults: ["autoCopy": true, "notifications": true, "onboarded": false])
        autoCopy = defaults.bool(forKey: "autoCopy")
        notifications = defaults.bool(forKey: "notifications")
        onboarded = defaults.bool(forKey: "onboarded")
    }

    static func demo(onboarded: Bool) -> AppSettings {
        let defaults = UserDefaults(suiteName: "demo-\(UUID().uuidString)") ?? .standard
        let settings = AppSettings(defaults: defaults)
        settings.onboarded = onboarded
        return settings
    }
}
