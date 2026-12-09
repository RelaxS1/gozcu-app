using System.Diagnostics;
using System.Windows.Automation;

namespace Gozcu.App;

public static partial class SelfTest
{
    /// <summary>
    /// GERÇEK WhatsApp masaüstü (Store paketi, CI'da kurulur; oturum açılmamış giriş ekranı): web sayfası uygulama
    /// penceresinin UIA ağacında yok, WebView2'nin kendi penceresinde. Okuyucu sayfayı bulmalı ("açık görünüm YOK"
    /// değil), giriş ekranında numara/ad uydurmamalı. Kurulum yapılamadıysa (Store yok) sınama atlanır.
    /// </summary>
    static async Task WhatsAppDesktopTest(Report r)
    {
        var aumid = Environment.GetEnvironmentVariable("GOZCU_SINAMA_WHATSAPP");
        if (string.IsNullOrWhiteSpace(aumid)) { r.Note("WhatsApp masaüstü kurulamadı (Store), gerçek uygulama sınaması atlandı"); return; }
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"shell:AppsFolder\\{aumid}") { UseShellExecute = true });
            var host = IntPtr.Zero;
            for (var i = 0; i < 120 && host == IntPtr.Zero; i++)
            {
                await Task.Delay(500);
                host = Process.GetProcessesByName("WhatsApp.Root").Select(p => p.MainWindowHandle).FirstOrDefault(h => h != IntPtr.Zero);
            }
            if (host == IntPtr.Zero) { r.Check(false, "WhatsApp masaüstü açıldı", "pencere 60 sn içinde gelmedi"); return; }

            // Sayfa yüklenene dek: içerik penceresinde belge ve yazı.
            var content = host;
            var how = "";
            var docs = 0;
            for (var i = 0; i < 60; i++)
            {
                Native.SetForegroundWindow(host);
                await Task.Delay(500);
                content = ChatContentWindow.For(host, out how);
                if (content == host) continue;
                try
                {
                    docs = await Task.Run(() => AutomationElement.FromHandle(content).FindAll(TreeScope.Descendants,
                        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document)).Count);
                }
                catch { docs = 0; }
                if (docs > 0) break;
            }
            var hostDocs = await Task.Run(() => AutomationElement.FromHandle(host).FindAll(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document)).Count);
            r.Check(content != host && docs > 0,
                "WhatsApp masaüstü: sayfa WebView2'nin kendi penceresinde bulundu (uygulama penceresinin ağacında yok)",
                $"{how} · içerik penceresinde {docs} belge, uygulama penceresinde {hostDocs}");

            Native.SetForegroundWindow(host);
            await Task.Delay(800);
            var (phone, name) = await Task.Run(() => ChatReader.ReadHeader(host, refresh: true));
            var trace = ChatReader.LastTrace;
            r.Check(!trace.Contains("açık görünüm YOK", StringComparison.Ordinal) && trace.Contains("sayfa:", StringComparison.Ordinal),
                "WhatsApp masaüstü: başlık okuyucusu sayfayı buluyor", trace);
            r.Check(phone is null && name is null, "WhatsApp masaüstü giriş ekranında numara / ad uydurulmadı",
                $"numara {(phone is null ? "yok" : "VAR")}, ad {(name is null ? "yok" : "VAR: " + name)}");
            var rows = await Task.Run(() => ChatReader.ListRows(host));
            r.Check(rows is not null && !ChatReader.LastListTrace.Contains("görünüm yok", StringComparison.Ordinal),
                "WhatsApp masaüstü: liste okuyucusu sayfayı buluyor", ChatReader.LastListTrace);
            var dump = await Task.Run(() => ChatDiagnostics.Dump(host));
            r.Check(dump.Contains("WebView2 penceresi", StringComparison.Ordinal) && !dump.Contains("açık sayfa (Document): YOK", StringComparison.Ordinal),
                "WhatsApp masaüstü: tanı dökümü içerik penceresini gösteriyor",
                string.Join(" | ", dump.Split('\n').Skip(2).Take(3).Select(l => l.Trim())));
        }
        catch (Exception e) { r.Check(false, "WhatsApp masaüstü sınaması durdu", e.GetType().Name + ": " + e.Message); }
        finally
        {
            foreach (var p in Process.GetProcessesByName("WhatsApp.Root")) { try { p.Kill(true); } catch { } }
        }
    }
}
