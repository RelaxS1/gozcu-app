using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Gozcu.App;

/// <summary>Gözcü'nün tam çalışması için gereken bir izin/ayar ve düzeltme düğmesi.</summary>
public sealed record Requirement(string Key, string Title, string Purpose, bool Ok, string FixLabel, Action Fix);

/// <summary>
/// Mac'teki "İzinler" bölümünün Windows karşılığı. Windows'ta Mac'teki gibi Erişilebilirlik / Ekran Kaydı izni GEREKMEZ
/// (sohbet okuma UI Automation ile izinsiz çalışır); gerçekten gerekenler: bildirimlerin açık olması, Windows açılınca
/// başlaması ve sohbet uygulamasının Gözcü'den yüksek yetkiyle (yönetici) çalışmaması — Windows yönetici penceresini
/// normal programların okumasına izin vermez. Eksik olan, Güncelle düğmesinin olduğu yerde uyarı olarak görünür (sahip).
/// </summary>
public static class Requirements
{
    static (DateTime At, List<Requirement> List)? cached;

    /// <summary>Hepsi (tamam olanlar dahil). Süreç taraması pahalı olmasın diye 10 sn saklanır.</summary>
    public static List<Requirement> All(bool fresh = false)
    {
        if (!fresh && cached is { } c && DateTime.Now - c.At < TimeSpan.FromSeconds(10)) return c.List;
        var elevated = ElevatedChatApp();
        var list = new List<Requirement>
        {
            new("bildirim", "Bildirimler", "Hatırlatma, gün sonu ve güncelleme uyarıları için Windows bildirimleri açık olmalı.",
                NotificationsEnabled(), "Bildirim ayarlarını aç", () => Open("ms-settings:notifications")),
            new("baslangic", "Windows açılınca başlat", "Gözcü kapalıyken müşteri kartı ve liste işaretleri çalışmaz.",
                SafeAutostart(), "Açılışta başlat", () => { try { Autostart.Set(true); } catch { } }),
            new("yetki", elevated is null ? "Sohbet uygulaması okunabiliyor" : $"{elevated} yönetici olarak çalışıyor",
                "WhatsApp / Ferdium yönetici olarak açıksa Windows, Gözcü'nün numarayı ve listeyi okumasına izin vermez.",
                elevated is null, "Gözcü'yü yönetici olarak yeniden aç", RestartElevated),
        };
        cached = (DateTime.Now, list);
        return list;
    }

    public static List<Requirement> Missing(bool fresh = false) => All(fresh).Where(r => !r.Ok).ToList();

    public static void Invalidate() => cached = null;

    static bool SafeAutostart() { try { return Autostart.IsEnabled; } catch { return true; } }

    static bool NotificationsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\PushNotifications");
            return key?.GetValue("ToastEnabled") is not int value || value != 0;
        }
        catch { return true; }
    }

    static void Open(string uri)
    {
        try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); } catch { }
    }

    static void RestartElevated()
    {
        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--tray") { UseShellExecute = true, Verb = "runas" });
            System.Windows.Application.Current?.Shutdown();
        }
        catch { /* kullanıcı UAC'de Hayır dedi */ }
    }

    /// <summary>Yönetici olarak çalışan sohbet uygulaması (Gözcü kendisi yönetici değilse). Yoksa null.</summary>
    static string? ElevatedChatApp()
    {
        if (IsElevated(Process.GetCurrentProcess().Handle) == true) return null;
        foreach (var name in new[] { "WhatsApp", "WhatsApp.Root", "Ferdium" })
        {
            foreach (var p in Process.GetProcessesByName(name))
            {
                try
                {
                    var handle = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, p.Id);
                    if (handle == IntPtr.Zero) continue;
                    try { if (IsElevated(handle) == true) return name == "Ferdium" ? "Ferdium" : "WhatsApp"; }
                    finally { CloseHandle(handle); }
                }
                catch { }
                finally { p.Dispose(); }
            }
        }
        return null;
    }

    /// <summary>Sürecin yetkisi yükseltilmiş mi; belirtece erişilemiyorsa (yüksek yetkili süreç) null.</summary>
    static bool? IsElevated(IntPtr process)
    {
        if (!OpenProcessToken(process, 0x0008 /* TOKEN_QUERY */, out var token)) return null;
        try
        {
            var size = Marshal.SizeOf<int>();
            var buffer = Marshal.AllocHGlobal(size);
            try
            {
                if (!GetTokenInformation(token, 20 /* TokenElevation */, buffer, size, out _)) return null;
                return Marshal.ReadInt32(buffer) != 0;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        finally { CloseHandle(token); }
    }

    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(int access, bool inherit, int pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool OpenProcessToken(IntPtr process, int access, out IntPtr token);
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool GetTokenInformation(IntPtr token, int infoClass, IntPtr info, int length, out int returned);
}
