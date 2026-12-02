using System.Diagnostics;
using System.Net.Http;
using System.Security.Cryptography;
using Gozcu.Core;

namespace Gozcu.App;

/// <summary>
/// Yeni sürüm uyarısı: açılıştan 20 sn sonra ve 6 saatte bir GitHub'daki son sürüme bakar. Yeni kurulum paketi varsa
/// bildirim (balon) gösterir; "Güncelle" paketi indirir, SHA-256'yı doğrular, sessiz kurar ve Gözcü'yü yeniden açar.
/// Ağa yalnız bu sorgu ve indirme için çıkar.
/// </summary>
public sealed class Updater
{
    public const string AssetPrefix = "Gozcu-Kurulum-";
    public const string AssetSuffix = ".exe";
    /// <summary>Kurulum paketine verilen bağımsız değişkenler: sessiz, açık Gözcü'yü kapatır, bitince yeniden açar.</summary>
    public const string InstallerArguments = "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS /RELAUNCH=1";

    readonly HttpClient http;
    public ReleaseUpdate? Available { get; private set; }
    public bool Busy { get; private set; }
    public event Action? Changed;

    public Updater(HttpMessageHandler? handler = null)
    {
        http = handler is null ? new HttpClient() : new HttpClient(handler);
        http.Timeout = TimeSpan.FromMinutes(5);
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Gozcu-Guncelleme");
    }

    public static string CurrentVersion => typeof(Updater).Assembly.GetName().Version?.ToString(3) ?? "0";

    /// <summary>Son sürümü sorar; yeniyse <see cref="Available"/> dolar.</summary>
    public async Task<string> CheckAsync()
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, ReleaseUpdate.LatestUrl);
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var response = await http.SendAsync(request);
            if (!response.IsSuccessStatusCode) return "Güncelleme sunucusuna ulaşılamadı.";
            var found = ReleaseUpdate.Parse(await response.Content.ReadAsStringAsync(), AssetPrefix, AssetSuffix);
            Available = found is not null && ReleaseUpdate.IsNewer(found.Version, CurrentVersion) ? found : null;
            Changed?.Invoke();
            return Available is { } u ? $"Yeni sürüm var: {u.Version}" : $"Gözcü güncel ({CurrentVersion}).";
        }
        catch (Exception e)
        {
            Log.Write("güncelleme denetimi: " + e.GetType().Name);
            return "Güncelleme sunucusuna ulaşılamadı.";
        }
    }

    /// <summary>Paketi indirir ve SHA-256'yı doğrular. Tutmazsa dosyayı siler ve hata fırlatır.</summary>
    public async Task<string> DownloadAsync(ReleaseUpdate update, string folder)
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, update.AssetName);
        using (var response = await http.GetAsync(update.DownloadUrl, HttpCompletionOption.ResponseHeadersRead))
        {
            response.EnsureSuccessStatusCode();
            await using var file = File.Create(path);
            await response.Content.CopyToAsync(file);
        }
        if (update.Sha256 is { } expected)
        {
            string actual;
            await using (var stream = File.OpenRead(path)) actual = Convert.ToHexString(await SHA256.HashDataAsync(stream)).ToLowerInvariant();
            if (actual != expected)
            {
                File.Delete(path);
                throw new InvalidDataException("İndirilen dosya bozuk (SHA-256 tutmadı); kurulmadı.");
            }
        }
        return path;
    }

    /// <summary>İndir → doğrula → kurulumu başlat → Gözcü'yü kapat (kurulum bitince yeniden açar). Hata metni ya da null.</summary>
    public async Task<string?> InstallAsync(Action exit)
    {
        if (Available is not { } update || Busy) return null;
        Busy = true;
        Changed?.Invoke();
        try
        {
            var path = await DownloadAsync(update, Path.Combine(Path.GetTempPath(), "Gozcu-Guncelleme"));
            Process.Start(new ProcessStartInfo(path, InstallerArguments) { UseShellExecute = true });
            Log.Write($"güncelleme başlatıldı: {CurrentVersion} → {update.Version}");
            exit();
            return null;
        }
        catch (Exception e)
        {
            Log.Write("güncelleme: " + e.Message);
            return e is InvalidDataException ? e.Message : "Güncelleme indirilemedi: " + e.Message;
        }
        finally
        {
            Busy = false;
            Changed?.Invoke();
        }
    }
}
