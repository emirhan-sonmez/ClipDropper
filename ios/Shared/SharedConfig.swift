import Foundation

enum SharedConfig {
    static let appGroup: String = (Bundle.main.object(forInfoDictionaryKey: "ClipAppGroup") as? String) ?? "group.com.emirhansonmez.clipdropper"

    static let keychainGroup: String? = {
        guard let value = Bundle.main.object(forInfoDictionaryKey: "ClipKeychainGroup") as? String else { return nil }
        guard !value.hasPrefix("com."), !value.hasPrefix("$("), value.contains(".") else { return nil }
        return value
    }()

    static let urlScheme = "clipdropper"
    static let sendClipboardURL = URL(string: "clipdropper://send-clipboard")!
    static let openHistoryURL = URL(string: "clipdropper://history")!

    static var containerURL: URL {
        if let url = FileManager.default.containerURL(forSecurityApplicationGroupIdentifier: appGroup) {
            return url
        }
        let fallback = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
            .appendingPathComponent("Shared", isDirectory: true)
        try? FileManager.default.createDirectory(at: fallback, withIntermediateDirectories: true)
        return fallback
    }

    static var sharedDefaults: UserDefaults {
        UserDefaults(suiteName: appGroup) ?? .standard
    }
}
