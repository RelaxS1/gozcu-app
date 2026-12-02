import Foundation
import UserNotifications

/// Payda hatırlatmaları ve gün sonu özeti için yerel bildirim (yalnız bu Mac'e, kullanıcının kendisine).
/// İzin ilk bildirimde bir kez sorulur; reddedilirse sessizce atlanır (kart yine gösterir).
final class PaydaNotifier: NSObject, UNUserNotificationCenterDelegate, @unchecked Sendable {
    static let reminderCategory = "PAYDA_HATIRLATMA"
    static let doneAction = "PAYDA_TAMAM"

    /// "Tamamlandı" düğmesine basılan hatırlatmanın kimliği (ana iş parçacığında çağrılır).
    var onReminderDone: (@MainActor @Sendable (String) -> Void)?
    /// "Gözcü X hazır" bildirimine tıklandı → güncelle.
    var onUpdateTapped: (@MainActor @Sendable () -> Void)?
    private let center: UNUserNotificationCenter?

    override init() {
        // UNUserNotificationCenter yalnız .app paketinde çalışır; `swift run` ikilisinde çağrılırsa süreç çöker.
        if Bundle.main.bundleURL.pathExtension == "app", Bundle.main.bundleIdentifier != nil {
            center = UNUserNotificationCenter.current()
        } else {
            center = nil
        }
        super.init()
        guard let center else { return }
        center.delegate = self
        let done = UNNotificationAction(identifier: Self.doneAction, title: "Tamamlandı", options: [])
        center.setNotificationCategories([UNNotificationCategory(identifier: Self.reminderCategory, actions: [done],
                                                                 intentIdentifiers: [], options: [])])
    }

    var available: Bool { center != nil }

    func post(id: String, title: String, body: String, reminderID: String? = nil) {
        guard let center else { PaydaBridge.log("bildirim gönderilmedi: uygulama paketi dışında çalışıyor"); return }
        Task {
            let granted = (try? await center.requestAuthorization(options: [.alert, .sound])) ?? false
            guard granted else { PaydaBridge.log("bildirim izni yok"); return }
            let content = UNMutableNotificationContent()
            content.title = title
            content.body = body
            content.sound = .default
            if let reminderID {
                content.categoryIdentifier = Self.reminderCategory
                content.userInfo = ["reminderID": reminderID]
            }
            try? await center.add(UNNotificationRequest(identifier: id, content: content, trigger: nil))
        }
    }

    func userNotificationCenter(_ center: UNUserNotificationCenter, willPresent notification: UNNotification) async
        -> UNNotificationPresentationOptions { [.banner, .sound] }

    func userNotificationCenter(_ center: UNUserNotificationCenter, didReceive response: UNNotificationResponse) async {
        if response.notification.request.identifier.hasPrefix("gozcu-guncelleme-"),
           response.actionIdentifier == UNNotificationDefaultActionIdentifier, let handler = onUpdateTapped {
            await handler()
            return
        }
        guard response.actionIdentifier == Self.doneAction,
              let id = response.notification.request.content.userInfo["reminderID"] as? String, let handler = onReminderDone else { return }
        await handler(id)
    }
}
