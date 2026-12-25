using System.Windows;

namespace Gozcu.App;

public static partial class SelfTest
{
    static async Task StartupGateTest(Report report, string dir, byte[] package, string digest)
    {
        var ready = new Requirement("sınama", "Gözcü izinleri", "Gerekli izinler", true, "İzin ver", () => { });
        var denied = ready with { Ok = false };
        var autostart = denied with { Key = "baslangic", RequiredAtLaunch = false };
        void NoExit() { }
        var launches = 0;
        void OpenTools() => launches++;

        var outdatedFeed = new FakeGitHub(package, digest);
        var outdated = new StartupGate(new Updater(outdatedFeed), OpenTools, () => [ready], NoExit);
        await outdated.VerifyAsync();
        try
        {
            report.Check(outdated.IsVisible && launches == 0 && outdatedFeed.Urls.Count == 1,
                "açılış denetimi: yeni sürümde araçlar açılmadı, yükleyici indirilmedi");
            outdated.UpdateLayout();
            if (outdated.Content is FrameworkElement content)
                SavePng(content, Path.Combine(dir, "acilis-denetimi.png"));
        }
        finally { outdated.Close(); }

        // Zorunlu güncelleme: düğmeye basmadan iner ve kurulur; deneme hakkı bittiyse düğme kalır, döngü olmaz.
        var autoFeed = new FakeGitHub(package, new string('0', 64));   // özet tutmaz: indirilir ama hiçbir zaman çalıştırılmaz
        var asked = new List<string>();
        var auto = new StartupGate(new Updater(autoFeed), OpenTools, () => [ready], NoExit, version => { asked.Add(version); return asked.Count == 1; });
        await auto.VerifyAsync();
        var downloads = autoFeed.Urls.Count(u => u.EndsWith(".exe"));
        await auto.VerifyAsync();
        try
        {
            report.Check(downloads == 1 && autoFeed.Urls.Count(u => u.EndsWith(".exe")) == 1 && asked.SequenceEqual(["99.0.0", "99.0.0"]) && launches == 0 && auto.IsVisible,
                "açılış denetimi: zorunlu güncelleme tıklamadan başladı; ikinci kez hak yokken kendiliğinden denenmedi", $"{downloads} indirme · {string.Join(",", asked)}");
        }
        finally { auto.Close(); }

        var currentFeed = new FakeGitHub(package, digest, Updater.CurrentVersion, includesPackage: false);
        var granted = false;
        var permissions = new StartupGate(new Updater(currentFeed), OpenTools, () => [granted ? ready : denied, autostart], NoExit);
        await permissions.VerifyAsync();
        report.Check(permissions.IsVisible && launches == 0, "açılış denetimi: eksik izinde yalnız onarım ekranı açıldı");
        granted = true;
        await permissions.VerifyAsync();
        report.Check(!permissions.IsVisible && launches == 1 && currentFeed.Urls.Count == 2,
            "açılış denetimi: güncel sürüm ve izinler doğrulanınca paket eksik olsa da araçlar bir kez açıldı");

        var missingPackageFeed = new FakeGitHub(package, digest, includesPackage: false);
        var missingPackage = new StartupGate(new Updater(missingPackageFeed), OpenTools, () => [ready], NoExit);
        await missingPackage.VerifyAsync();
        try
        {
            report.Check(missingPackage.IsVisible && launches == 1 && missingPackageFeed.Urls.Count == 1,
                "açılış denetimi: daha yeni sürümün paketi yokken araçlar açılmadı");
        }
        finally { missingPackage.Close(); }

        var offline = new StartupGate(new Updater(new FakeGitHub(package, digest, online: false)),
            OpenTools, () => [ready], NoExit);
        await offline.VerifyAsync();
        try
        {
            report.Check(offline.IsVisible && launches == 1, "açılış denetimi: sürüm doğrulanamadığında araçlar açılmadı");
        }
        finally { offline.Close(); }
    }
}
