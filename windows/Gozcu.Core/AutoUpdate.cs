namespace Gozcu.Core;

/// <summary>
/// Güncelleme zorunludur ve arka planda kendiliğinden kurulur (sahip 2026-12-25: "arkaplanda otomatik güncellesin, eski değil
/// yeniler görünsün"). Kural: paket önceden iner; Gözcü ancak kullanıcı bir işin ortasında değilken kapanıp yenisi açılır.
/// </summary>
public static class AutoUpdate
{
    public static readonly TimeSpan CheckEvery = TimeSpan.FromMinutes(20);
    public const int MaxAttempts = 2;
    static readonly TimeSpan RetryAfter = TimeSpan.FromHours(6);

    /// <param name="waited">Paket hazır olduğundan beri geçen süre.</param>
    /// <param name="idle">Klavye/fareye son dokunuştan beri geçen süre.</param>
    /// <param name="busy">Form, kayıt, çeviri, video ya da oto tıklama sürüyor.</param>
    public static bool MayInstall(TimeSpan waited, TimeSpan idle, bool busy)
    {
        // Açık unutulmuş bir form güncellemeyi sonsuza dek durduramaz.
        if (busy) return waited >= TimeSpan.FromHours(2) && idle >= TimeSpan.FromMinutes(10);
        if (idle >= TimeSpan.FromMinutes(1)) return true;
        if (waited >= TimeSpan.FromMinutes(15) && idle >= TimeSpan.FromSeconds(5)) return true;
        return waited >= TimeSpan.FromHours(1);
    }

    /// <summary>Kurulum bu makinede tamamlanamıyorsa Gözcü kapanıp açılma döngüsüne girmesin: aynı sürüm 6 saatte en çok iki kez denenir.</summary>
    public static bool AttemptAllowed(string version, string? lastVersion, int attempts, DateTimeOffset lastAt, DateTimeOffset now) =>
        version != lastVersion || attempts < MaxAttempts || now - lastAt >= RetryAfter || lastAt > now;
}
