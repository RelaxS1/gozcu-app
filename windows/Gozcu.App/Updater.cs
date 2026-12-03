using System.Diagnostics;
using System.Net.Http;
using System.Security.Cryptography;
using Gozcu.Core;

namespace Gozcu.App;

/// <summary>
/// Açılış ve kullanım sırasında son kararlı sürümü denetler. Kurulum kullanıcı seçince başlar.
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
