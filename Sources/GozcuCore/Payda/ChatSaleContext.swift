import Foundation

/// Bir sohbet için Gözcü'nün YALNIZ kullanıcının kendi yazdıklarından topladığı satış ipuçları.
/// Bellekte durur; diske yazılmaz.
public struct ChatSaleContext: Equatable, Sendable {
    public var conversation: String
    /// Kullanıcının bu sohbette yazdığı son metin (genişletilen hazır yanıtlar dahil), en çok `limit` karakter.
    public var typedTail: String = ""
    /// Bu sohbette kullanılan hazır yanıtların başlıkları (sırayla).
    public var usedReplyTitles: [String] = []
    /// Bu sohbette kullanılan hazır yanıtların metinleri (fiyat listesi satırını bulmak için).
    public var usedReplyContents: [String] = []
    public var updatedAt: Date

    public static let limit = 1_500

    public init(conversation: String, updatedAt: Date = Date()) {
        self.conversation = conversation
        self.updatedAt = updatedAt
    }
}

/// Sohbet başına bağlamları tutar; eski olanları atar.
public struct ChatContextTracker: Sendable {
    public private(set) var contexts: [String: ChatSaleContext] = [:]
    public var maxAge: TimeInterval = 6 * 3600

    public init() {}

    public mutating func record(typed text: String, conversation: String, now: Date = Date()) {
        guard !text.isEmpty else { return }
        var context = contexts[conversation] ?? ChatSaleContext(conversation: conversation, updatedAt: now)
        if text == "\u{8}" {
            if !context.typedTail.isEmpty { context.typedTail.removeLast() }
        } else {
            context.typedTail += text
            if context.typedTail.count > ChatSaleContext.limit {
                context.typedTail = String(context.typedTail.suffix(ChatSaleContext.limit))
            }
        }
        context.updatedAt = now
        contexts[conversation] = context
        purge(now: now)
    }

    public mutating func record(reply title: String, content: String, conversation: String, now: Date = Date()) {
        var context = contexts[conversation] ?? ChatSaleContext(conversation: conversation, updatedAt: now)
        context.usedReplyTitles.append(title)
        context.usedReplyContents.append(content)
        if context.usedReplyTitles.count > 30 {
            context.usedReplyTitles.removeFirst()
            context.usedReplyContents.removeFirst()
        }
        contexts[conversation] = context
        record(typed: content, conversation: conversation, now: now)
    }

    public func context(for conversation: String) -> ChatSaleContext? { contexts[conversation] }

    /// Kayıt yapıldıktan sonra o sohbetin ipuçları sıfırlanır (bir sonraki satış eskiyi görmesin).
    public mutating func clear(_ conversation: String) { contexts[conversation] = nil }

    public mutating func purge(now: Date = Date()) {
        contexts = contexts.filter { now.timeIntervalSince($0.value.updatedAt) <= maxAge }
    }
}
