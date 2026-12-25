using System.Diagnostics;
using System.Net.Http;
using System.Security.Cryptography;
using Gozcu.Core;

namespace Gozcu.App;

/// <summary>
/// Açılışta ve kullanım sırasında son kararlı sürümü denetler, paketi arka planda indirir. Kurulumun ne zaman başlayacağına
/// kabuk karar verir (bkz. <see cref="AutoUpdate"/>); kullanıcı düğmeyle hemen de başlatabilir.
/// </summary>
public sealed class Updater
{
    public const string AssetPrefix = "Gozcu-Kurulum-";
    public const string AssetSuffix = ".exe";
    /// <summary>Kurulum paketine verilen bağımsız değişkenler: sessiz, açık Gözcü'yü kapatır, bitince yeniden açar.</summary>
    public const string InstallerArguments = "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS /RELAUNCH=1";

    readonly HttpClient http;
    public bool VersionVerified { get; private set; }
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
    public async Task<string> CheckAsync(CancellationToken cancellationToken = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, ReleaseUpdate.LatestUrl);
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var response = await http.SendAsync(request, timeout.Token);
            if (!response.IsSuccessStatusCode) return Unverified("Güncelleme sunucusu yanıt vermedi. Biraz sonra tekrar denetle.");
            var release = ReleaseUpdate.ReadPublished(await response.Content.ReadAsStringAsync(timeout.Token), AssetPrefix, AssetSuffix);
            if (release is null) return Unverified("Sürüm bilgisi doğrulanamadı. Biraz sonra tekrar denetle.");
            if (!ReleaseUpdate.IsNewer(release.Version, CurrentVersion))
            {
                Available = null;
                VersionVerified = true;
                return $"Gözcü güncel ({CurrentVersion}).";
            }
            if (release.Package is not { Sha256: not null } package)
                return Unverified($"Gözcü {release.Version} için doğrulanabilir Windows paketi henüz hazır değil.");
            Available = package;
            VersionVerified = true;
            return $"Yeni sürüm var: {package.Version}";
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception e)
        {
            Log.Write("güncelleme denetimi: " + e.GetType().Name);
            return Unverified("Güncelleme sunucusuna ulaşılamadı. İnternet bağlantısını denetle.");
        }
        finally { if (!cancellationToken.IsCancellationRequested) Changed?.Invoke(); }
    }

    string Unverified(string message)
    {
        Available = null;
        VersionVerified = false;
        return message;
    }

    /// <summary>Paketi indirir ve SHA-256'yı doğrular. Tutmazsa dosyayı siler ve hata fırlatır.</summary>
    public async Task<string> DownloadAsync(ReleaseUpdate update, string folder)
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, update.AssetName);
        // Arka planda önceden inen paket, özeti hâlâ tutuyorsa yeniden indirilmez.
        if (update.Sha256 is { } known && File.Exists(path) && await HashAsync(path) == known) return path;
        using (var response = await http.GetAsync(update.DownloadUrl, HttpCompletionOption.ResponseHeadersRead))
        {
            response.EnsureSuccessStatusCode();
            await using var file = File.Create(path);
            await response.Content.CopyToAsync(file);
        }
        if (update.Sha256 is { } expected)
        {
            if (await HashAsync(path) != expected)
            {
                File.Delete(path);
                throw new InvalidDataException("İndirilen dosya bozuk (SHA-256 tutmadı); kurulmadı.");
            }
        }
        return path;
    }

    static async Task<string> HashAsync(string path)
    {
        await using var stream = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream)).ToLowerInvariant();
    }

    static string Folder => Path.Combine(Path.GetTempPath(), "Gozcu-Guncelleme");

    /// <summary>Yeni sürümün paketini kullanıcıyı bekletmeden indirir. true: kuruluma hazır.</summary>
    public async Task<bool> PrepareAsync()
    {
        if (Available is not { } update || Busy) return false;
        try { await DownloadAsync(update, Folder); return true; }
        catch (Exception e) { Log.Write("güncelleme indirilemedi: " + e.GetType().Name); return false; }
    }

    /// <summary>
    /// Kurulum komutu. Kurulum başarısız olursa (dosya kilitli, disk dolu) Gözcü kapalı kalmasın: eldeki sürüm yeniden açılır.
    /// Başarılı kurulum Gözcü'yü kendisi açar (/RELAUNCH=1).
    /// </summary>
    public static ProcessStartInfo InstallCommand(string installer, string app) =>
        new(Path.Combine(Environment.SystemDirectory, "cmd.exe"),
            $"/d /s /c \"\"{installer}\" {InstallerArguments} || start \"\" \"{app}\" --tray\"")
        { UseShellExecute = false, CreateNoWindow = true };

    /// <summary>İndir → doğrula → kurulumu başlat → Gözcü'yü kapat (kurulum bitince yeniden açar). Hata metni ya da null.</summary>
    public async Task<string?> InstallAsync(Action exit)
    {
        if (Available is not { } update || Busy) return null;
        Busy = true;
        Changed?.Invoke();
        try
        {
            var path = await DownloadAsync(update, Folder);
            using (Process.Start(InstallCommand(path, Environment.ProcessPath ?? "Gozcu.exe"))) { }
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
