import Foundation

/// Payda hatırlatması (`projects/{pid}/reminders/{rid}` — `setReminder` yazar, çalışan yalnız kendi kaydını okur).
public struct PaydaReminder: Equatable, Sendable, Identifiable {
    public var id: String
    public var note: String
    public var dueAtMs: Double
    public var phone: String
    public var account: String
    public var done: Bool

    public init(id: String, note: String, dueAtMs: Double, phone: String, account: String, done: Bool) {
        self.id = id
        self.note = note
        self.dueAtMs = dueAtMs
        self.phone = phone
        self.account = account
        self.done = done
    }

    public var dueDate: Date { Date(timeIntervalSince1970: dueAtMs / 1000) }

    /// Kayıttaki numara (`normPhone`: rakam ve +) ile sohbetteki numara aynı kişi mi?
    public func belongs(to phone: String?) -> Bool {
        guard let phone, !self.phone.isEmpty else { return false }
        let mine = PaydaPhone.canonical(self.phone), other = PaydaPhone.canonical(phone)
        return !mine.isEmpty && mine == other
    }
}

public enum ReminderPreset: String, CaseIterable, Sendable {
    case oneHour, threeHours, tomorrow, twoDays, oneWeek

    public var label: String {
        switch self {
        case .oneHour: return "1 saat"
        case .threeHours: return "3 saat"
        case .tomorrow: return "Yarın"
        case .twoDays: return "2 gün"
        case .oneWeek: return "1 hafta"
        }
    }

    public func due(from now: Date, calendar: Calendar = .current) -> Date {
        switch self {
        case .oneHour: return now.addingTimeInterval(3_600)
        case .threeHours: return now.addingTimeInterval(3 * 3_600)
        case .tomorrow: return calendar.date(byAdding: .day, value: 1, to: now) ?? now.addingTimeInterval(86_400)
        case .twoDays: return calendar.date(byAdding: .day, value: 2, to: now) ?? now.addingTimeInterval(2 * 86_400)
        case .oneWeek: return calendar.date(byAdding: .day, value: 7, to: now) ?? now.addingTimeInterval(7 * 86_400)
        }
    }
}

public enum ReminderSchedule {
    /// Vakti gelmiş, kapanmamış ve henüz bildirilmemiş hatırlatmalar (her biri bir kez bildirilir).
    public static func due(_ reminders: [PaydaReminder], now: Date, notified: Set<String>) -> [PaydaReminder] {
        let nowMs = now.timeIntervalSince1970 * 1000
        return reminders.filter { !$0.done && $0.dueAtMs <= nowMs && !notified.contains($0.id) }
            .sorted { $0.dueAtMs < $1.dueAtMs }
    }
}

/// Bugün yazışılıp Payda'ya girilmemiş sohbetler (yalnız bu Mac'te, kullanıcının kendisi için).
public struct UnfilledChats: Codable, Equatable, Sendable {
    public var day: String
    /// kanonik numara → bugün ilk yazılan an (ms)
    public var typed: [String: Double]
    /// Gün sonu bildirimi bu gün için gönderildi mi?
    public var notifiedDay: String?

    public init(day: String = "", typed: [String: Double] = [:], notifiedDay: String? = nil) {
        self.day = day
        self.typed = typed
        self.notifiedDay = notifiedDay
    }

    public static func dayKey(_ date: Date, calendar: Calendar = .current) -> String {
        let parts = calendar.dateComponents([.year, .month, .day], from: date)
        return String(format: "%04d-%02d-%02d", parts.year ?? 0, parts.month ?? 0, parts.day ?? 0)
    }

    /// Gün değiştiyse sıfırlar. Değişiklik olduysa true.
    @discardableResult
    public mutating func roll(to now: Date, calendar: Calendar = .current) -> Bool {
        let key = Self.dayKey(now, calendar: calendar)
        guard key != day else { return false }
        day = key
        typed = [:]
        return true
    }

    @discardableResult
    public mutating func record(phone: String, at now: Date, calendar: Calendar = .current) -> Bool {
        var changed = roll(to: now, calendar: calendar)
        let key = PaydaPhone.canonical(phone)
        guard !key.isEmpty, typed[key] == nil else { return changed }
        typed[key] = now.timeIntervalSince1970 * 1000
        changed = true
        return changed
    }

    public enum RecordState: Equatable, Sendable { case unknown, none, at(Double) }

    /// Payda'da bugün kaydı (satış/görüşme) olmayanlar. Durumu henüz okunmamış numara sayılmaz.
    public func unfilled(now: Date, calendar: Calendar = .current, record: (String) -> RecordState) -> [String] {
        guard day == Self.dayKey(now, calendar: calendar) else { return [] }
        return typed.keys.sorted().filter { key in
            switch record(key) {
            case .unknown: return false
            case .none: return true
            case .at(let ms): return !calendar.isDate(Date(timeIntervalSince1970: ms / 1000), inSameDayAs: now)
            }
        }
    }

    /// Gün sonu bildirimi zamanı geldi mi (bugün için bir kez)?
    public func shouldNotify(now: Date, hour: Int, minute: Int, calendar: Calendar = .current) -> Bool {
        let key = Self.dayKey(now, calendar: calendar)
        guard notifiedDay != key, day == key else { return false }
        let parts = calendar.dateComponents([.hour, .minute], from: now)
        return (parts.hour ?? 0, parts.minute ?? 0) >= (hour, minute)
    }
}

/// Seslendirmede hesaba göre ses seçimi: elle seçim > adı hesapla eşleşen takma ad > tek ses varsa o.
public enum VoiceAliasPicker {
    public static func pick(account: String?, aliases: [String], override: String?) -> String? {
        if let override, let hit = aliases.first(where: { TextFolding.fold($0) == TextFolding.fold(override) }) { return hit }
        if let account, !account.isEmpty {
            let folded = TextFolding.fold(account)
            if let exact = aliases.first(where: { TextFolding.fold($0) == folded }) { return exact }
            if let partial = aliases.first(where: { TextFolding.lastWordMatch(of: account, in: $0) != nil
                    || TextFolding.lastWordMatch(of: $0, in: account) != nil }) { return partial }
        }
        return aliases.count == 1 ? aliases[0] : nil
    }
}
