namespace Gozcu.Core;

/// <summary>Foreground monitoring falls back to polling when an accessibility provider omits events.</summary>
public static class ChatReadCadence
{
    public static int NextDelay(bool active, bool unchanged, long elapsedMilliseconds, int activeDelay, int quietDelay)
    {
        if (!active) return 1500;
        var interval = unchanged ? quietDelay : activeDelay;
        // Use at most a third of the worker's time for repeated slow reads in the absence of events.
        var recovery = Math.Clamp(elapsedMilliseconds, 0, 1000) * 2;
        return (int)Math.Max(interval, recovery);
    }

    /// <summary>Bu kadar süre girdi yoksa kullanıcı dokunmuyor sayılır (sohbet ancak girdiyle değişir).</summary>
    public const int RecentInputMs = 3000;

    /// <summary>
    /// Sohbet izleyici tam okumalı mı? 3.4.3'e kadar sohbet penceresi öndeyken her ~0,65 sn tam okunuyordu (kullanıcı dokunmasa
    /// da) — yavaş makinede ve çok hesaplı Ferdium'da sürekli işlemci yükü. Açık sohbet ancak kullanıcı girdisiyle ya da bir olayla
    /// (ön pencere, odak) değişir: girdi yokken yalnız seyrek güvenlik okuması yapılır.
    /// </summary>
    public static bool NeedsFullRead(bool changed, bool probeChanged, bool wasActive, bool headerKnown, long idleMilliseconds, long sinceReadMilliseconds)
    {
        if (changed || probeChanged || !wasActive) return true;
        var recent = idleMilliseconds <= RecentInputMs;
        var safety = headerKnown ? (recent ? 2000 : 30000) : (recent ? 0 : 15000);
        return sinceReadMilliseconds >= safety;
    }

    /// <summary>Liste işaretleri: girdi yokken ve olay gelmemişken en çok 10 sn'de bir okunur (yeni mesaj sırayı değiştirebilir).</summary>
    public static bool ListNeedsRead(bool changed, long idleMilliseconds, long sinceReadMilliseconds) =>
        changed || idleMilliseconds <= RecentInputMs || sinceReadMilliseconds >= 10000;
}
