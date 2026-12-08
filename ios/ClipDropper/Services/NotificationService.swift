import Foundation
import UserNotifications

enum NotificationAction: Sendable {
    case openLink(URL)
    case savePhoto(String)
    case openFile(String)
    case openHistory
}

final class NotificationService: NSObject, UNUserNotificationCenterDelegate, @unchecked Sendable {
    static let textCategory = "cd.text"
    static let linkCategory = "cd.link"
    static let imageCategory = "cd.image"
    static let fileCategory = "cd.file"

    private let lock = NSLock()
    private var handler: (@Sendable (NotificationAction) -> Void)?

    func configure(handler: @escaping @Sendable (NotificationAction) -> Void) {
        lock.lock()
        self.handler = handler
        lock.unlock()
        let center = UNUserNotificationCenter.current()
        center.delegate = self
        let open = UNNotificationAction(identifier: "open-link", title: String(localized: "Open Link"), options: [.foreground])
        let save = UNNotificationAction(identifier: "save-photo", title: String(localized: "Save to Photos"), options: [])
        let show = UNNotificationAction(identifier: "open-file", title: String(localized: "Open"), options: [.foreground])
        center.setNotificationCategories([
            UNNotificationCategory(identifier: Self.textCategory, actions: [], intentIdentifiers: []),
            UNNotificationCategory(identifier: Self.linkCategory, actions: [open], intentIdentifiers: []),
            UNNotificationCategory(identifier: Self.imageCategory, actions: [save], intentIdentifiers: []),
            UNNotificationCategory(identifier: Self.fileCategory, actions: [show], intentIdentifiers: [])
        ])
    }

    func requestAuthorization() {
        UNUserNotificationCenter.current().requestAuthorization(options: [.alert, .sound, .badge]) { _, _ in }
    }

    func post(title: String, body: String, category: String, info: [String: String] = [:], attachment: URL? = nil) {
        let content = UNMutableNotificationContent()
        content.title = title
        content.body = body
        content.categoryIdentifier = category
        content.userInfo = info
        content.threadIdentifier = "clipdropper"
        content.relevanceScore = 0.5
        if let attachment {
            let copy = FileManager.default.temporaryDirectory.appendingPathComponent("notify-\(UUID().uuidString).\(attachment.pathExtension)")
            if (try? FileManager.default.copyItem(at: attachment, to: copy)) != nil,
               let item = try? UNNotificationAttachment(identifier: "media", url: copy) {
                content.attachments = [item]
            }
        }
        let request = UNNotificationRequest(identifier: UUID().uuidString, content: content, trigger: nil)
        UNUserNotificationCenter.current().add(request) { _ in }
    }

    func userNotificationCenter(_ center: UNUserNotificationCenter, willPresent notification: UNNotification, withCompletionHandler completionHandler: @escaping @Sendable (UNNotificationPresentationOptions) -> Void) {
        completionHandler([.banner, .list])
    }

    func userNotificationCenter(_ center: UNUserNotificationCenter, didReceive response: UNNotificationResponse, withCompletionHandler completionHandler: @escaping @Sendable () -> Void) {
        defer { completionHandler() }
        let info = response.notification.request.content.userInfo
        let action: NotificationAction
        switch response.actionIdentifier {
        case "open-link":
            guard let link = info["link"] as? String, let url = URL(string: link) else { return }
            action = .openLink(url)
        case "save-photo":
            guard let location = info["location"] as? String else { return }
            action = .savePhoto(location)
        case "open-file":
            guard let location = info["location"] as? String else { return }
            action = .openFile(location)
        default:
            action = .openHistory
        }
        let handler = lock.withLock { self.handler }
        handler?(action)
    }
}
