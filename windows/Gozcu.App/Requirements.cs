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
    sealed record Snapshot(long At, List<Requirement> List);
    static Snapshot? cached;

    /// <summary>Hepsi (tamam olanlar dahil). Süreç taraması pahalı olmasın diye 10 sn saklanır.</summary>
    public static List<Requirement> All(bool fresh = false)
    {
        if (!fresh && Volatile.Read(ref cached) is { } c && Stopwatch.GetElapsedTime(c.At) < TimeSpan.FromSeconds(10)) return c.List;
        var elevated = ElevatedChatApp();
        var list = new List<Requirement>
        {
            new("bildirim", "Bildirimler", "Hatırlatma, gün sonu ve güncelleme uyarıları için Windows bildirimleri açık olmalı.",
                NotificationsEnabled(), "Bildirim ayarlarını aç", () => Open("ms-settings:notifications")),
            new("baslangic", "Windows açılınca başlat", "Gözcü kapalıyken müşteri kartı ve liste işaretleri çalışmaz.",
                SafeAutostart(), "Açılışta başlat", () => { try { Autostart.Set(true); } catch { } }),
            new("yetki", elevated is null ? "Yönetici yetkisi çakışması algılanmadı" : $"{elevated} yönetici olarak çalışıyor",
                "Sohbet uygulamasını normal yetkiyle açabilirsin. Yönetici yetkisiyle açık kalması gerekiyorsa Gözcü’yü aynı yetkiyle yeniden aç.",
                elevated is null, "Gözcü'yü yönetici olarak yeniden aç", RestartElevated),
        };
        Volatile.Write(ref cached, new Snapshot(Stopwatch.GetTimestamp(), list));
        return list;
    }

    public static List<Requirement> Missing(bool fresh = false) => All(fresh).Where(r => !r.Ok).ToList();

    public static void Invalidate() => Volatile.Write(ref cached, null);

    static bool SafeAutostart() { try { return Autostart.IsEnabled; } catch { return false; } }

    static bool NotificationsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\PushNotifications");
            return key?.GetValue("ToastEnabled") is not int value || value != 0;
        }
        catch { return false; }
    }

    static void Open(string uri)
    {
        try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); } catch { }
    }

    static void RestartElevated()
    {
        try
        {
            using var started = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--wait-for-instance")
                { UseShellExecute = true, Verb = "runas" });
            if (started is not null) System.Windows.Application.Current?.Shutdown();
        }
        catch { /* kullanıcı UAC'de Hayır dedi */ }
    }

    /// <summary>Yönetici olarak çalışan sohbet uygulaması (Gözcü kendisi yönetici değilse). Yoksa null.</summary>
    static string? ElevatedChatApp()
    {
        using var current = Process.GetCurrentProcess();
        if (IsElevated(current.Handle) == true) return null;
        var session = current.SessionId;
        foreach (var name in new[] { "WhatsApp", "WhatsApp.Root", "WhatsAppDesktop", "WhatsApp Beta", "Ferdium", "CokluWhatsApp", "Telegram" })
        {
            var processes = Process.GetProcessesByName(name);
            try
            {
                foreach (var process in processes)
                {
                    try
                    {
                        if (process.SessionId != session) continue;
                        var handle = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, process.Id);
                        if (handle == IntPtr.Zero) continue;
                        try
                        {
                            if (IsElevated(handle) == true)
                                return name.StartsWith("WhatsApp", StringComparison.OrdinalIgnoreCase) ? "WhatsApp" : name;
                        }
                        finally { CloseHandle(handle); }
                    }
                    catch (InvalidOperationException) { }
                    catch (System.ComponentModel.Win32Exception) { }
                }
            }
            finally { foreach (var process in processes) process.Dispose(); }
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
