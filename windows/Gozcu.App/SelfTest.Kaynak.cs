using System.Diagnostics;
using Gozcu.Core;

namespace Gozcu.App;

public static partial class SelfTest
{
    /// <summary>Kaynak ölçümü (fan şikâyeti, 10 Ara 2026): ölçüm doğru mu, uyarı ne zaman gider, rapor ekinde ne var.</summary>
    static async Task KaynakTest(Report r)
    {
        // 1) Meşgul bir iş parçacığı Gözcü'ye yazılır; süreçler ada göre toplanır; makine ve bellek yüzdeleri makul.
        var spin = Task.Run(() => { var sw = Stopwatch.StartNew(); while (sw.ElapsedMilliseconds < 1700) { } });
        var olcum = await Task.Run(() => Kaynak.AnlikOlc(TimeSpan.FromSeconds(1.2)));
        await spin;
        var tek = (olcum?.Gozcu ?? 0) * Kaynak.Cekirdek;
        r.Check(olcum is not null && olcum.Sistem is > 0 and <= 100 && olcum.Gruplar.Any(g => g.Ad == "Gözcü") && tek >= 50
                && olcum.Gruplar.Count >= 10 && olcum.BellekYuzde is > 0 and <= 100 && olcum.GozcuMb > 10,
            "kaynak: süreç listesi tek çağrıyla ölçüldü, meşgul iş parçacığı Gözcü'ye yazıldı",
            olcum is null ? "ölçüm yok" : $"makine %{olcum.Sistem} · Gözcü tek çekirdeğin %{tek:0}'i, {olcum.GozcuMb} MB · {olcum.Gruplar.Count} uygulama · "
                + $"bellek %{olcum.BellekYuzde} · en çok: {string.Join(", ", olcum.Gruplar.Take(4).Select(g => $"{g.Ad} %{g.Cpu}"))}");

        // 2) Kendiliğinden uyarı: 5 dk %90 → işlemci uyarısı (en çok kullananlarla); Gözcü tek çekirdeğin %40'ı → Gözcü uyarısı.
        static List<Kaynak.Aralik> Seri(double sistem, double gozcu) => [.. Enumerable.Range(0, 10).Select(_ =>
            new Kaynak.Aralik(DateTime.Now, 30, sistem, gozcu, 150, 60, 4,
                [new Kaynak.Grup("Ferdium", 50, 2400, 14), new Kaynak.Grup("claude", 20, 900, 9), new Kaynak.Grup("Gözcü", gozcu, 150, 1)]))];
        var yuksek = Kaynak.Degerlendir(Seri(90, 0.5), 4);
        var agir = Kaynak.Degerlendir(Seri(30, 10), 4);
        var sakin = Kaynak.Degerlendir(Seri(40, 1), 4);
        var kisa = Kaynak.Degerlendir(Seri(95, 20).Take(5).ToList(), 4);
        r.Check(yuksek.Count == 1 && yuksek[0].Imza == "kaynak/islemci-yuksek" && yuksek[0].Ozet.Contains("Ferdium ×14 %50") && yuksek[0].Ozet.Contains("claude ×9 %20")
                && agir.Any(x => x.Imza == "kaynak/gozcu-yuk") && sakin.Count == 0 && kisa.Count == 0,
            "kaynak: 5 dk yüksek işlemci ve ağır Gözcü kendiliğinden rapor edilir (sakin makinede ve kısa sıçramada rapor yok)",
            string.Join(" | ", yuksek.Concat(agir).Select(x => x.Ozet)));

        // 3) Rapor eki: son dakikaların ortalaması ve en çok kullananlar (yalnız süreç adı).
        var ek = Kaynak.Ozet(Seri(90, 0.5), olcum).ToJsonString();
        r.Check(ek.Contains("\"sonDakikalar\"") && ek.Contains("\"simdi\"") && ek.Contains("\"enCok\"") && ek.Contains("Ferdium"),
            "kaynak: rapor eki son 5 dk ortalamasını ve şu anki ölçümü taşıyor", RaporMetni.Bas(ek, 300));
    }

    /// <summary>
    /// Ferdium önde, sohbet açık, kullanıcı dokunmuyor: 3.4.3 zamanlaması ile 3.4.4'ü aynı sayfada, aynı sürede karşılaştırır
    /// (Gözcü + Ferdium işlemci süresi, tam okuma ve soru sayısı). Sonra kullanıcı dokunup sohbet değişince tepki süresi.
    /// </summary>
    static async Task IdleCostTest(Report r, IntPtr hwnd, Func<string, Task<bool>> command)
    {
        Native.SetForegroundWindow(hwnd);
        for (var i = 0; i < 50 && Native.IdleTime().TotalMilliseconds < ChatReadCadence.RecentInputMs + 500; i++) await Task.Delay(100);
        var eski = await WatchCost(hwnd, legacy: true, seconds: 10);
        var yeni = await WatchCost(hwnd, legacy: false, seconds: 10);
        var eskiToplam = eski.GozcuMs + eski.AppMs;
        var yeniToplam = yeni.GozcuMs + yeni.AppMs;
        string Ozet((int Reads, int Probes, double GozcuMs, double AppMs, bool Known) x) =>
            $"{x.Reads} tam okuma, {x.Probes} soru, Gözcü {x.GozcuMs:0} ms + Ferdium {x.AppMs:0} ms işlemci";
        r.Check(eski.Known && yeni.Known && eski.Reads >= 5 && yeni.Reads <= 2 && yeni.Probes == 0 && yeniToplam <= eskiToplam * 0.5,
            "kaynak: kullanıcı dokunmazken sohbet sayfasına sorulmuyor (10 sn, Ferdium önde, sohbet açık)",
            $"3.4.3: {Ozet(eski)} → 3.4.4: {Ozet(yeni)}");

        // Tepki: kullanıcı dokunup başka sohbete geçince beklemeden okunur.
        var gordu = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
        var sure = Stopwatch.StartNew();
        using var dur = new CancellationTokenSource();
        var dongu = new ChatWatchLoop((fg, refresh) =>
        {
            var chat = ChatReader.Read(fg, refreshHeader: refresh);
            if (chat?.ChatName == "Anna Müller") gordu.TrySetResult(sure.ElapsedMilliseconds);
            return (chat is not null, chat is not null && (chat.Phone is not null || chat.ChatName is not null), false);
        }, () => dur.IsCancellationRequested);
        var thread = new Thread(dongu.Run) { IsBackground = true, Name = "sınama izleyici (tepki)" };
        thread.SetApartmentState(ApartmentState.MTA);
        thread.Start();
        await Task.Delay(4500);   // ilk okuma + girdi yok → sessiz
        var sessizOkuma = dongu.FullReads;
        mouse_event(0x0001, 1, 0, 0, IntPtr.Zero);
        mouse_event(0x0001, -1, 0, 0, IntPtr.Zero);
        sure.Restart();
        var gonderildi = await command("sohbet 3 3");
        var bitti = await Task.WhenAny(gordu.Task, Task.Delay(4000));
        dur.Cancel();
        ChatSignals.Header.Set();
        thread.Join(3000);
        r.Check(gonderildi && bitti == gordu.Task && gordu.Task.Result < 1500,
            "kaynak: kullanıcı dokunup başka sohbete geçince 3.4.4 de hemen okudu",
            $"{(bitti == gordu.Task ? $"{gordu.Task.Result} ms" : "OKUNMADI")} · sessizken {sessizOkuma} tam okuma · {ChatReader.LastTrace}");
    }

    static async Task<(int Reads, int Probes, double GozcuMs, double AppMs, bool Known)> WatchCost(IntPtr hwnd, bool legacy, int seconds)
    {
        var known = false;
        using var dur = new CancellationTokenSource();
        var dongu = new ChatWatchLoop((fg, refresh) =>
        {
            var chat = ChatReader.Read(fg, refreshHeader: refresh);
            var bilinen = chat is not null && (chat.Phone is not null || chat.ChatName is not null);
            known |= bilinen;
            return (chat is not null, bilinen, false);
        }, () => dur.IsCancellationRequested) { Legacy = legacy };
        static double Uygulama()
        {
            double toplam = 0;
            foreach (var p in Process.GetProcessesByName("Ferdium"))
                using (p)
                    try { toplam += p.TotalProcessorTime.TotalMilliseconds; } catch { }
            return toplam;
        }
        using var ben = Process.GetCurrentProcess();
        var g0 = ben.TotalProcessorTime.TotalMilliseconds;
        var a0 = Uygulama();
        var thread = new Thread(dongu.Run) { IsBackground = true, Name = "sınama izleyici" };
        thread.SetApartmentState(ApartmentState.MTA);
        thread.Start();
        await Task.Delay(seconds * 1000);
        dur.Cancel();
        ChatSignals.Header.Set();
        thread.Join(5000);
        ben.Refresh();
        return (dongu.FullReads, dongu.Probes, ben.TotalProcessorTime.TotalMilliseconds - g0, Uygulama() - a0, known);
    }
}
