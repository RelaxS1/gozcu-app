using System.Diagnostics;
using Gozcu.Core;

namespace Gozcu.App;

/// <summary>
/// Sohbet izleyicinin zamanlaması: ne zaman tam okunur, arada ne yapılır. Kabuk ve sınama aynı döngüyü kullanır.
/// 3.4.4: kullanıcı ~3 sn'dir dokunmuyorsa sayfaya sorulmaz (açık sohbet ancak girdiyle ya da bir olayla değişir);
/// yalnız olay (ön pencere/odak) ya da seyrek güvenlik okuması. 3.4.3'e kadar sohbet penceresi öndeyken her ~0,65 sn tam
/// okuma + 90 ms'de bir soru vardı — çok hesaplı Ferdium'da ve zayıf makinede sürekli işlemci (fan) yükü.
/// </summary>
sealed class ChatWatchLoop(ChatWatchLoop.ReadStep read, Func<bool> stopping)
{
    /// <summary>Tam okuma: (sohbet uygulaması mı, başlık biliniyor mu, öncekiyle aynı mı).</summary>
    public delegate (bool Active, bool HeaderKnown, bool Unchanged) ReadStep(IntPtr foreground, bool refresh);

    /// <summary>Sınama: 3.4.3 zamanlaması (girdiye bakmadan), karşılaştırma için.</summary>
    public bool Legacy { get; init; }
    public int FullReads;
    public int Probes;

    public void Run()
    {
        var own = (uint)Environment.ProcessId;
        var observedRevision = -1;
        var observedWindow = IntPtr.Zero;
        bool active = false, headerKnown = false, unchanged = false, probeChanged = false;
        long lastRead = 0;
        while (!stopping())
        {
            var watch = Stopwatch.StartNew();
            var didRead = false;
            var skipped = false;
            try
            {
                var foreground = Native.GetForegroundWindow();
                if (foreground == IntPtr.Zero || Native.ProcessId(foreground) == own)
                {
                    active = headerKnown = unchanged = false;
                }
                else
                {
                    var revision = ChatSignals.Revision;
                    var refresh = revision != observedRevision || foreground != observedWindow;
                    var since = lastRead == 0 ? long.MaxValue : Environment.TickCount64 - lastRead;
                    if (Legacy || ChatReadCadence.NeedsFullRead(refresh, probeChanged, active, headerKnown,
                            (long)Native.IdleTime().TotalMilliseconds, since))
                    {
                        probeChanged = false;
                        lastRead = Environment.TickCount64;
                        didRead = true;
                        Interlocked.Increment(ref FullReads);
                        // Okuma hata verirse sohbet uygulaması sayılmaya devam eder (eski davranış).
                        (active, unchanged) = (true, false);
                        (active, headerKnown, unchanged) = read(foreground, refresh);
                        observedRevision = revision;
                        observedWindow = foreground;
                    }
                    else
                    {
                        skipped = true;
                        unchanged = true;
                    }
                }
            }
            catch (Exception e) { Log.Write("izleyici: " + e.GetType().Name); }
            var delay = ChatReadCadence.NextDelay(active, unchanged, didRead ? watch.ElapsedMilliseconds : 0, 250, 650);
            var until = Environment.TickCount64 + delay;
            if (active && headerKnown && observedWindow != IntPtr.Zero)
            {
                // HIZ: kullanıcı dokunurken ~90 ms'de bir numaranın durduğu TEK noktaya sorulur (2–5 ms); kişi değiştiyse
                // beklemeden tam okunur. Dokunmuyorsa sorulmaz. Olay (odak/ön pencere) gelirse hemen.
                while (!stopping() && Environment.TickCount64 < until)
                {
                    if (ChatSignals.Header.WaitOne(90)) break;
                    if (Native.GetForegroundWindow() != observedWindow) break;
                    if (!Legacy && Native.IdleTime().TotalMilliseconds > ChatReadCadence.RecentInputMs) continue;
                    Interlocked.Increment(ref Probes);
                    try { if (ChatReader.HeaderLikelyChanged(observedWindow)) { probeChanged = true; break; } }
                    catch { probeChanged = true; break; }
                }
            }
            else if (skipped)
            {
                // Okuma girdi olmadığı için atlandı: kullanıcı dokunur dokunmaz (ya da olayla) yeniden karar ver.
                var input = Native.LastInputTick();
                while (!stopping() && Environment.TickCount64 < until)
                {
                    if (ChatSignals.Header.WaitOne(90)) break;
                    if (Native.GetForegroundWindow() != observedWindow || Native.LastInputTick() != input) break;
                }
            }
            else ChatSignals.Header.WaitOne(delay);
        }
    }
}
