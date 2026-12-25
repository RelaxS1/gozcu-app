using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Gozcu.App;

/// <summary>
/// Video Kırpıcı'nın Windows motoru: Mac'teki VideoKirpiciKit'in (FFmpegRunner, AutoEditRules, VideoModel kuyruğu)
/// karşılığı. Sahibin kilitli kararları burada: kalite sorulmaz (çözünürlüğe göre sabit yüksek bit hızı), &gt;5 sn
/// videolarda baştan 2 sn + düz/siyah giriş atlama, HDR girdide BT.709'a ton eşleme, kuyruk SIRAYLA (aynı anda tek
/// ffmpeg), +faststart, eşit parçalara bölme. Kullanıcı verisi (dosya adı, yol) hiçbir dış isteğe konmaz.
/// </summary>
public sealed class VideoException(string message) : Exception(message);

/// <summary>
/// ffmpeg/ffprobe: kurulum paketine konmaz, ilk kullanımda GitHub'dan (FFmpeg-Builds, eski adı BtbN/FFmpeg-Builds)
/// indirilir, GitHub'ın verdiği SHA-256 özetiyle doğrulanır ve %LOCALAPPDATA%\Gozcu\Araclar\ffmpeg altına açılır.
/// İsteklerde yalnız sürüm sorgusu ve paket adresi vardır.
/// </summary>
public static class VideoTools
{
    const string Repo = "https://github.com/FFmpeg-Builds/FFmpeg-Builds/releases/download/latest/";
    public const string ReleaseApi = "https://api.github.com/repos/FFmpeg-Builds/FFmpeg-Builds/releases/latest";
    public const string ChecksumsUrl = Repo + "checksums.sha256";
    /// <summary>Sürüm sorgusu yapılamazsa (GitHub sınırı) sabit adlı paket + aynı sürümün sağlama dosyası.</summary>
    public const string FallbackAsset = "ffmpeg-master-latest-win64-gpl-shared.zip";

    /// <summary>Sınama gerçek kullanıcı klasörüne dokunmasın diye değiştirilebilir.</summary>
    public static string? FolderOverride { get; set; }
    public static string Folder => FolderOverride
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Gozcu", "Araclar", "ffmpeg");
    public static string Ffmpeg => Path.Combine(Folder, "ffmpeg.exe");
    public static string Ffprobe => Path.Combine(Folder, "ffprobe.exe");
    public static bool IsInstalled => File.Exists(Ffmpeg) && File.Exists(Ffprobe);
    static readonly SemaphoreSlim Gate = new(1, 1);

    public sealed record Asset(string Name, string Url, string? Sha256);
    public sealed record Installed(string AssetName, string Sha256, long Bytes);

    /// <summary>Kurulu paketin adı (surum.txt), yoksa boş.</summary>
    public static string InstalledName
    {
        get
        {
            try { return File.ReadLines(Path.Combine(Folder, "surum.txt")).FirstOrDefault() ?? ""; }
            catch { return ""; }
        }
    }

    /// <summary>
    /// Sürüm yanıtından en yeni kararlı "ffmpeg-nX.Y-latest-win64-gpl-shared-X.Y.zip" paketini seçer (yoksa master).
    /// "shared" paket aynı GPL derlemedir; ffmpeg.exe + DLL'ler, statik pakete göre yarı boyut (~90 MB).
    /// </summary>
    public static Asset? ChooseAsset(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) return null;
        Asset? best = null, master = null;
        Version? bestVersion = null;
        foreach (var a in assets.EnumerateArray())
        {
            var name = a.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() ?? "" : "";
            var url = a.TryGetProperty("browser_download_url", out var u) && u.ValueKind == JsonValueKind.String ? u.GetString() ?? "" : "";
            if (!url.StartsWith("https://github.com/", StringComparison.Ordinal)) continue;
            string? sha = null;
            if (a.TryGetProperty("digest", out var d) && d.ValueKind == JsonValueKind.String && d.GetString() is { } digest
                && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) && digest.Length == 7 + 64)
                sha = digest[7..].ToLowerInvariant();
            var m = Regex.Match(name, @"^ffmpeg-n(\d+)\.(\d+)-latest-win64-gpl-shared-\d+(?:\.\d+)*\.zip$");
            if (m.Success)
            {
                var version = new Version(int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture));
                if (bestVersion is null || version > bestVersion) { bestVersion = version; best = new Asset(name, url, sha); }
            }
            else if (name == FallbackAsset) master = new Asset(name, url, sha);
        }
        return best ?? master;
    }

    /// <summary>"özet  dosya" satırlarından istenen dosyanın SHA-256'sı.</summary>
    public static string? ParseChecksum(string text, string fileName)
    {
        foreach (var line in text.Split('\n'))
        {
            var parts = line.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2 && parts[^1].TrimStart('*') == fileName && parts[0].Length == 64) return parts[0].ToLowerInvariant();
        }
        return null;
    }

    static async Task<Asset> FindAssetAsync(HttpClient http, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, ReleaseApi);
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var response = await http.SendAsync(request, ct).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
            {
                var asset = ChooseAsset(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
                if (asset is { Sha256: not null }) return asset;
                if (asset is not null) Log.Write("ffmpeg: sürüm yanıtında SHA-256 özeti yok; sağlama dosyasına geçiliyor");
            }
            else Log.Write($"ffmpeg: sürüm sorgusu {(int)response.StatusCode}; sağlama dosyasına geçiliyor");
        }
        catch (Exception e) when (!ct.IsCancellationRequested) { Log.Write("ffmpeg: sürüm sorgusu: " + e.GetType().Name); }
        var sums = await http.GetStringAsync(ChecksumsUrl, ct).ConfigureAwait(false);
        var sha = ParseChecksum(sums, FallbackAsset) ?? throw new VideoException("ffmpeg için doğrulama bilgisi (SHA-256) bulunamadı; indirilmedi.");
        return new Asset(FallbackAsset, Repo + FallbackAsset, sha);
    }

    /// <summary>
    /// İndir → SHA-256 doğrula → bin\ içindeki ffmpeg/ffprobe ve DLL'leri aç → klasörü bir hamlede yerine koy.
    /// Tutmayan paket silinir, hiçbir şey kurulmaz. Aynı anda tek kurulum.
    /// </summary>
    public static async Task<Installed> InstallAsync(IProgress<(string Text, double Fraction)>? progress, CancellationToken ct, HttpMessageHandler? handler = null)
    {
        await Gate.WaitAsync(ct).ConfigureAwait(false);
        var parent = Path.GetDirectoryName(Folder)!;
        var zip = Path.Combine(parent, "ffmpeg-indiriliyor.zip");
        var staging = Folder + ".yeni";
        try
        {
            if (IsInstalled) return new Installed(InstalledName, "", 0);
            using var http = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
            http.Timeout = TimeSpan.FromMinutes(20);
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Gozcu-Video");
            progress?.Report(("ffmpeg sürümü soruluyor…", 0));
            var asset = await FindAssetAsync(http, ct).ConfigureAwait(false);
            Directory.CreateDirectory(parent);
            long total = 0;
            using (var response = await http.GetAsync(asset.Url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
            {
                if (!response.IsSuccessStatusCode) throw new VideoException($"ffmpeg indirilemedi (GitHub yanıtı {(int)response.StatusCode}).");
                var length = response.Content.Headers.ContentLength ?? 0;
                await using var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                await using var file = File.Create(zip);
                var buffer = new byte[1 << 16];
                long reported = 0;
                int read;
                while ((read = await source.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                {
                    await file.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                    total += read;
                    if (total - reported >= 1 << 20)
                    {
                        reported = total;
                        var text = length > 0 ? $"ffmpeg indiriliyor… {total >> 20} / {length >> 20} MB" : $"ffmpeg indiriliyor… {total >> 20} MB";
                        progress?.Report((text, length > 0 ? 0.9 * total / length : 0.45));
                    }
                }
            }
            progress?.Report(("Doğrulanıyor (SHA-256)…", 0.9));
            string actual;
            await using (var stream = File.OpenRead(zip))
                actual = Convert.ToHexString(await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false)).ToLowerInvariant();
            if (asset.Sha256 is null || actual != asset.Sha256)
                throw new InvalidDataException("İndirilen ffmpeg doğrulanamadı (SHA-256 tutmadı); kurulmadı.");
            progress?.Report(("Açılıyor…", 0.94));
            await Task.Run(() => Extract(zip, staging), ct).ConfigureAwait(false);
            File.WriteAllText(Path.Combine(staging, "surum.txt"), $"{asset.Name}\n{actual}\n{total}\n");
            if (Directory.Exists(Folder)) Directory.Delete(Folder, true);
            Directory.Move(staging, Folder);
            Log.Write($"ffmpeg kuruldu: {asset.Name} ({total >> 20} MB, SHA-256 doğrulandı)");
            progress?.Report(("ffmpeg hazır.", 1));
            return new Installed(asset.Name, actual, total);
        }
        finally
        {
            try { File.Delete(zip); } catch { }
            try { if (Directory.Exists(staging)) Directory.Delete(staging, true); } catch { }
            Gate.Release();
        }
    }

    static void Extract(string zip, string staging)
    {
        if (Directory.Exists(staging)) Directory.Delete(staging, true);
        Directory.CreateDirectory(staging);
        using (var archive = ZipFile.OpenRead(zip))
        {
            foreach (var entry in archive.Entries)
            {
                // Yalnız bin\ içindeki ffmpeg, ffprobe ve DLL'ler (ffplay, belgeler, başlıklar gerekmez).
                var parts = entry.FullName.Replace('\\', '/').Split('/');
                if (parts.Length < 2 || !parts[^2].Equals("bin", StringComparison.OrdinalIgnoreCase)) continue;
                var name = parts[^1];
                var lower = name.ToLowerInvariant();
                if (!(lower is "ffmpeg.exe" or "ffprobe.exe" || lower.EndsWith(".dll", StringComparison.Ordinal))) continue;
                if (name.Length == 0 || Path.GetFileName(name) != name) continue;
                entry.ExtractToFile(Path.Combine(staging, name), overwrite: true);
            }
        }
        if (!File.Exists(Path.Combine(staging, "ffmpeg.exe")) || !File.Exists(Path.Combine(staging, "ffprobe.exe")))
            throw new InvalidDataException("İndirilen pakette ffmpeg.exe / ffprobe.exe yok; kurulmadı.");
    }
}

/// <summary>ffmpeg/ffprobe süreçleri: pencere açmaz; çıktı ve hata boruları sürekli boşaltılır (dolup kilitlenmesin).</summary>
public static class VideoProcess
{
    static readonly object Gate = new();
    static readonly HashSet<Process> Running = [];

    public static bool AnyRunning { get { lock (Gate) return Running.Count > 0; } }

    public sealed record Result(int ExitCode, byte[] Output, string Error)
    {
        public string Text => Encoding.UTF8.GetString(Output);
    }

    /// <summary>
    /// Süreci çalıştırır. <paramref name="onLine"/> verilirse çıktı satır satır (canlı) iletilir. İptalde süreç ağacıyla
    /// öldürülür ve <see cref="OperationCanceledException"/> fırlatılır (çıkış koduna bakılmaz).
    /// </summary>
    public static async Task<Result> RunAsync(string exe, IReadOnlyList<string> args, CancellationToken ct,
        Action<string>? onLine = null, ProcessPriorityClass? priority = null)
    {
        var info = new ProcessStartInfo(exe)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in args) info.ArgumentList.Add(a);
        using var process = new Process { StartInfo = info };
        lock (Gate)
        {
            ct.ThrowIfCancellationRequested();
            process.Start();
            // Gözcü çökerse ya da Görev Yöneticisi'nden kapatılırsa ProcessExit çalışmaz; iş nesnesi ffmpeg'i yine de kapatır.
            ChildProcessJob.Attach(process);
            Running.Add(process);
        }
        try
        {
            if (priority is { } p)
            {
                try { process.PriorityClass = p; } catch { }
            }
            using var registration = ct.Register(() => Kill(process));
            var errorTask = process.StandardError.ReadToEndAsync();
            byte[] output;
            if (onLine is null)
            {
                using var buffer = new MemoryStream();
                await process.StandardOutput.BaseStream.CopyToAsync(buffer).ConfigureAwait(false);
                output = buffer.ToArray();
            }
            else
            {
                string? line;
                while ((line = await process.StandardOutput.ReadLineAsync().ConfigureAwait(false)) is not null) onLine(line);
                output = [];
            }
            var error = await errorTask.ConfigureAwait(false);
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            return new Result(process.ExitCode, output, error);
        }
        finally
        {
            lock (Gate) Running.Remove(process);
        }
    }

    static void Kill(Process process)
    {
        try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch { }
    }

    /// <summary>Gözcü kapanırken: çalışan ffmpeg kalmasın.</summary>
    public static void KillAll()
    {
        List<Process> all;
        lock (Gate) all = [.. Running];
        foreach (var p in all) Kill(p);
        foreach (var p in all)
        {
            try { p.WaitForExit(3000); } catch { }
        }
    }
}

/// <summary>Gösterim (döndürülmüş) uzayında boyutlar: iPhone dikey videosu 1920x1080 + 90° → 1080x1920.</summary>
public sealed record VideoInfo(int Width, int Height, double Duration, bool IsHdr, string Transfer, string Primaries, string Matrix, string Range, string Codec)
{
    /// <summary>HLG / PQ: gerçek ton eşleme gerekir.</summary>
    public bool NeedsToneMap => Transfer is "arib-std-b67" or "smpte2084";
}

public readonly record struct VideoCrop(int X, int Y, int Width, int Height)
{
    public string Filter => $"crop={Width}:{Height}:{X}:{Y}";
}

public enum VideoResourceLevel { Low, Medium, High }

public sealed record VideoItemSettings(double TrimStart, double TrimEnd, bool CropEnabled, double CropX, double CropY, double CropW, double CropH);

/// <summary>Mac'teki AutoEditRules + FFmpegRunner yardımcılarının aynısı (değerler birebir).</summary>
public static class VideoRules
{
    /// <summary>Her &gt;5 sn videoda baştan otomatik atlanan sabit süre (WhatsApp kapak kuralı).</summary>
    public const double FixedIntroSkipSeconds = 2.0;
    public static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
        { ".mp4", ".mov", ".m4v", ".avi", ".mkv", ".webm", ".ts", ".mts", ".3gp" };
    public static readonly string[] AllowedFormats = ["mov,mp4,m4a,3gp,3g2,mj2", "matroska,webm", "avi", "mpegts"];

    public static string F(double value) => value.ToString("0.######", CultureInfo.InvariantCulture);

    /// <summary>&gt;5 sn videoda 2 sn atla; düz (tek renk) giriş daha uzunsa algılamanın bulduğu yere kadar (sona 1 sn kala tavanlı).</summary>
    public static double AutoTrimStart(double duration, double? flatEnd)
    {
        var start = duration > 5 ? FixedIntroSkipSeconds : 0;
        if (flatEnd is { } end && end < duration - 1) start = Math.Max(start, Math.Min(end + 0.1, duration - 1));
        return start;
    }

    /// <summary>Kırpılmış süreyi eşit parçalara böler (12 dk, en çok 5 dk → 3 × 4 dk).</summary>
    public static List<(double Start, double End)> EqualSplits(double start, double end, double maxPartSeconds)
    {
        var duration = end - start;
        if (duration <= 0 || maxPartSeconds <= 0) return [(start, end)];
        var count = Math.Max(1, (int)Math.Ceiling(duration / maxPartSeconds - 1e-9));
        var part = duration / count;
        var ranges = new List<(double Start, double End)>();
        for (var i = 0; i < count; i++)
        {
            var s = start + i * part;
            ranges.Add((s, i == count - 1 ? end : s + part));
        }
        return ranges;
    }

    /// <summary>Çıkış çözünürlüğüne göre sabit yüksek bit hızı (kbps) — Mac FFmpegRunner.bitrate ile aynı tablo.</summary>
    public static int BitrateKbps(int width, int height)
    {
        long pixels = (long)width * height;
        double mbps = pixels < 640 * 480 ? 2
            : pixels < 1280 * 720 + 1 ? 5
            : pixels < 1920 * 1080 + 1 ? 10
            : pixels < 2560 * 1440 + 1 ? 16
            : 35;
        return Math.Max((int)(mbps * 1000), 1000);
    }

    /// <summary>Normalize kırpma (0…1) → piksel; kodlayıcı çift sayı ister.</summary>
    public static VideoCrop? PixelCrop(double x, double y, double w, double h, int width, int height)
    {
        var px = Math.Clamp((int)Math.Round(x * width), 0, Math.Max(0, width - 2));
        var py = Math.Clamp((int)Math.Round(y * height), 0, Math.Max(0, height - 2));
        var pw = Math.Min((int)Math.Round(w * width), width - px);
        var ph = Math.Min((int)Math.Round(h * height), height - py);
        pw -= pw % 2;
        ph -= ph % 2;
        return pw > 0 && ph > 0 ? new VideoCrop(px, py, pw, ph) : null;
    }

    /// <summary>Çıktı klasöründe çakışmayan taban ad: IMG_0001_kirpildi varsa IMG_0001_kirpildi_2 (tüm _partN'lere bakılır).</summary>
    public static string UniqueBaseName(string baseName, string directory)
    {
        var existing = new HashSet<string>();
        if (Directory.Exists(directory))
            foreach (var f in Directory.EnumerateFiles(directory)) existing.Add(Path.GetFileName(f).ToLowerInvariant());
        bool Taken(string b)
        {
            var lower = b.ToLowerInvariant();
            if (existing.Contains(lower + ".mp4")) return true;
            var prefix = lower + "_part";
            return existing.Any(name => name.StartsWith(prefix, StringComparison.Ordinal) && name.EndsWith(".mp4", StringComparison.Ordinal)
                && name.Length > prefix.Length + 4 && name[prefix.Length..^4].All(char.IsAsciiDigit));
        }
        var candidate = baseName;
        for (var n = 2; Taken(candidate); n++) candidate = $"{baseName}_{n}";
        return candidate;
    }

    public static int Threads(VideoResourceLevel level) => level switch
    {
        VideoResourceLevel.Low => 2,
        VideoResourceLevel.Medium => Math.Max(2, Environment.ProcessorCount / 2),
        _ => 0,
    };

    public static ProcessPriorityClass Priority(VideoResourceLevel level) => level switch
    {
        VideoResourceLevel.Low => ProcessPriorityClass.Idle,
        VideoResourceLevel.Medium => ProcessPriorityClass.BelowNormal,
        _ => ProcessPriorityClass.Normal,
    };

    /// <summary>Ham ffmpeg hatasını tek anlaşılır cümleye indirger.</summary>
    public static string Friendly(string stderr)
    {
        var lower = stderr.ToLowerInvariant();
        if (lower.Contains("no space left")) return "Diskte yer kalmadı.";
        if (lower.Contains("permission denied") || lower.Contains("read-only"))
            return "Bu klasöre yazma izni yok. Çıktı klasörünü Masaüstü gibi bir yere alıp tekrar dene.";
        if (lower.Contains("invalid too big or non positive size")) return "Kırpma alanı video sınırlarının dışında kaldı. Kırpma kutusunu küçültüp tekrar dene.";
        var last = stderr.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0);
        return last ?? "Bilinmeyen bir hata oluştu.";
    }

    public static string Time(double seconds)
    {
        var total = (int)Math.Round(Math.Max(0, seconds));
        return total >= 3600 ? $"{total / 3600}:{total % 3600 / 60:00}:{total % 60:00}" : $"{total / 60:00}:{total % 60:00}";
    }
}

/// <summary>ffprobe ile video bilgisi, düz giriş algılama, önizleme karesi.</summary>
public static class VideoAnalysis
{
    static readonly string[] Hardening = ["-protocol_whitelist", "file"];

    public static async Task<VideoInfo> ProbeAsync(string path, CancellationToken ct)
    {
        if (!VideoTools.IsInstalled) throw new VideoException("ffmpeg henüz kurulu değil.");
        var result = await VideoProcess.RunAsync(VideoTools.Ffprobe, ["-v", "error", .. Hardening, "-select_streams", "v:0",
            "-show_entries", "stream=codec_name,width,height,pix_fmt,color_transfer,color_primaries,color_space,color_range",
            "-show_entries", "stream_side_data=rotation",
            "-show_entries", "format=duration,format_name", "-of", "json", path], ct).ConfigureAwait(false);
        if (result.ExitCode != 0) throw new VideoException("Video bilgisi okunamadı: " + VideoRules.Friendly(result.Error));
        return Parse(result.Text);
    }

    public static VideoInfo Parse(string json)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json); }
        catch (JsonException) { throw new VideoException("Video bilgisi okunamadı (ffprobe çıktısı ayrıştırılamadı)."); }
        using (doc)
        {
            var root = doc.RootElement;
            if (!root.TryGetProperty("streams", out var streams) || streams.ValueKind != JsonValueKind.Array || streams.GetArrayLength() == 0)
                throw new VideoException("Dosyada görüntü yok; video değil.");
            var s = streams[0];
            static string Str(JsonElement e, string name) =>
                e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
            static int Int(JsonElement e, string name) =>
                e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? i : 0;
            var format = root.TryGetProperty("format", out var f) ? f : default;
            var codedWidth = Int(s, "width");
            var codedHeight = Int(s, "height");
            if (!double.TryParse(Str(format, "duration"), NumberStyles.Float, CultureInfo.InvariantCulture, out var duration) || codedWidth <= 0 || codedHeight <= 0)
                throw new VideoException("Video bilgisi okunamadı (genişlik/yükseklik/süre yok).");
            if (!VideoRules.AllowedFormats.Contains(Str(format, "format_name")))
                throw new VideoException("Dosya gerçek bir video değil (desteklenmeyen biçim).");
            if (duration <= 0) throw new VideoException("Video süresi sıfır görünüyor (dosya bozuk olabilir).");
            double rotation = 0;
            if (s.TryGetProperty("side_data_list", out var side) && side.ValueKind == JsonValueKind.Array)
                foreach (var item in side.EnumerateArray())
                    if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty("rotation", out var r) && r.ValueKind == JsonValueKind.Number) { rotation = r.GetDouble(); break; }
            var quarter = (int)Math.Round(Math.Abs(rotation)) / 90 % 2 == 1;
            var transfer = Str(s, "color_transfer");
            var primaries = Str(s, "color_primaries");
            var pixFmt = Str(s, "pix_fmt");
            var hdr = transfer is "arib-std-b67" or "smpte2084" || primaries == "bt2020"
                || pixFmt.Contains("10le") || pixFmt.Contains("10be") || pixFmt.StartsWith("p010", StringComparison.Ordinal);
            return new VideoInfo(quarter ? codedHeight : codedWidth, quarter ? codedWidth : codedHeight, duration, hdr,
                transfer, primaries, Str(s, "color_space"), Str(s, "color_range"), Str(s, "codec_name"));
        }
    }

    /// <summary>
    /// HDR → SDR/BT.709 süzgeci (Mac'te VideoToolbox scale_vt; Windows'ta zimg/zscale + tonemap). HLG/PQ değilse yalnız
    /// BT.2020 renk uzayı dönüştürülür; 10-bit BT.709 için süzgeç gerekmez (yuv420p'ye çevirmek yeter).
    /// </summary>
    public static string? ColorFilter(VideoInfo info)
    {
        var pin = info.Primaries is "" or "unknown" or "unspecified" ? "bt2020" : info.Primaries;
        var min = info.Matrix is "" or "unknown" or "unspecified" ? "bt2020nc" : info.Matrix;
        var rin = info.Range == "pc" ? "full" : "limited";
        if (info.NeedsToneMap)
            return $"zscale=tin={info.Transfer}:pin={pin}:min={min}:rin={rin}:t=linear:npl=100,format=gbrpf32le,zscale=p=bt709,"
                 + "tonemap=tonemap=hable:desat=0,zscale=t=bt709:m=bt709:r=limited,format=yuv420p";
        if (info.IsHdr && info.Primaries == "bt2020")
        {
            var tin = info.Transfer is "" or "unknown" or "unspecified" ? "bt2020-10" : info.Transfer;
            return $"zscale=tin={tin}:pin={pin}:min={min}:rin={rin}:t=bt709:p=bt709:m=bt709:r=limited,format=yuv420p";
        }
        return null;
    }

    public enum FlatKind { Failed, Content, AllFlat }

    /// <summary>
    /// Videonun BAŞINDAKİ düz renk (siyah, beyaz, tek renk) girişin bittiği saniye; ilk kare düz değilse null.
    /// Mac'teki gibi önce 0,5 sn'lik ucuz bakış; pencerenin tamamı düzse pencere büyür (10 → 20 → 40 … video sonu).
    /// </summary>
    public static async Task<double?> DetectLeadingFlatAsync(string path, double duration, CancellationToken ct)
    {
        const double scanSeconds = 10;
        var cap = Math.Max(duration, 0.5);
        var window = 0.5;
        while (true)
        {
            var (kind, time) = await ScanLeadingFlatAsync(path, window, ct).ConfigureAwait(false);
            switch (kind)
            {
                case FlatKind.Failed: return null;
                case FlatKind.Content: return time;
                default:
                    if (window >= cap) return time;
                    window = window < scanSeconds ? Math.Min(scanSeconds, cap) : Math.Min(window * 2, cap);
                    break;
            }
        }
    }

    static async Task<(FlatKind Kind, double? Time)> ScanLeadingFlatAsync(string path, double seconds, CancellationToken ct)
    {
        // scale=320: ölçüm maliyeti ~4 kat düşer, eşikler bozulmaz; format=yuv420p: 10-bit girdide eşikler 8-bit ölçeğinde.
        var result = await VideoProcess.RunAsync(VideoTools.Ffmpeg, ["-hide_banner", "-loglevel", "error", .. Hardening, "-i", path,
            "-t", VideoRules.F(seconds), "-vf", "scale=320:-2,format=yuv420p,signalstats,metadata=mode=print:file=-",
            "-an", "-f", "null", "-"], ct).ConfigureAwait(false);
        if (result.ExitCode != 0) return (FlatKind.Failed, null);
        return ParseFlat(result.Text);
    }

    /// <summary>signalstats satırlarından ilk düz OLMAYAN kareyi bulur (Mac'teki eşikler: parlaklık 28, renk 20).</summary>
    public static (FlatKind Kind, double? Time) ParseFlat(string text)
    {
        const double lumaSpreadMax = 28, chromaSpreadMax = 20;
        double frameTime = 0;
        var stats = new Dictionary<string, double>();
        double? lastFlat = null;
        var sawFrame = false;
        bool FrameIsFlat() =>
            stats.TryGetValue("YMIN", out var yMin) && stats.TryGetValue("YMAX", out var yMax)
            && stats.TryGetValue("UMIN", out var uMin) && stats.TryGetValue("UMAX", out var uMax)
            && stats.TryGetValue("VMIN", out var vMin) && stats.TryGetValue("VMAX", out var vMax)
            && yMax - yMin <= lumaSpreadMax && uMax - uMin <= chromaSpreadMax && vMax - vMin <= chromaSpreadMax;
        bool FinishFrame()
        {
            if (!sawFrame) return true;
            if (FrameIsFlat()) { lastFlat = frameTime; return true; }
            return false;
        }
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.StartsWith("frame:", StringComparison.Ordinal))
            {
                if (!FinishFrame()) return (FlatKind.Content, lastFlat is not null ? frameTime : null);
                sawFrame = true;
                stats.Clear();
                foreach (var token in line.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                    if (token.StartsWith("pts_time:", StringComparison.Ordinal)
                        && double.TryParse(token["pts_time:".Length..], NumberStyles.Float, CultureInfo.InvariantCulture, out var t))
                        frameTime = t;
            }
            else
            {
                var eq = line.IndexOf('=');
                if (eq <= 0) continue;
                var key = line[..eq];
                var dot = key.LastIndexOf('.');
                if (dot >= 0 && double.TryParse(line[(eq + 1)..], NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
                    stats[key[(dot + 1)..]] = value;
            }
        }
        if (!FinishFrame()) return (FlatKind.Content, lastFlat is not null ? frameTime : null);
        if (!sawFrame) return (FlatKind.Failed, null);
        return (FlatKind.AllFlat, lastFlat);
    }

    /// <summary>
    /// Önizleme karesi (BMP baytları): ffmpeg ile çıkarılır — iPhone HEVC/HDR videolarında Windows oynatıcısına
    /// (HEVC eklentisi gerekir) güvenilmez. HDR ise kare de ton eşlenir; olmazsa düz yoldan denenir.
    /// </summary>
    public static async Task<byte[]> GrabFrameAsync(string path, double seconds, VideoInfo info, int maxSide, CancellationToken ct)
    {
        var at = Math.Max(0, Math.Min(seconds, info.Duration - 0.05));
        var scale = info.Width >= info.Height ? $"scale={maxSide}:-2" : $"scale=-2:{maxSide}";
        var color = ColorFilter(info);
        var attempts = new List<(double Time, string? Filter)>();
        if (color is not null) attempts.Add((at, color));
        attempts.Add((at, null));
        if (at > 0) attempts.Add((Math.Max(0, at - 1), null));
        foreach (var (time, filter) in attempts)
        {
            var chain = filter is null ? scale + ",format=bgr24" : filter + "," + scale + ",format=bgr24";
            var result = await VideoProcess.RunAsync(VideoTools.Ffmpeg, ["-hide_banner", "-loglevel", "error", .. Hardening,
                "-ss", VideoRules.F(time), "-i", path, "-frames:v", "1", "-an", "-vf", chain, "-f", "image2pipe", "-c:v", "bmp", "-"], ct).ConfigureAwait(false);
            if (result.ExitCode == 0 && result.Output.Length > 54) return result.Output;
        }
        return [];
    }

    static string? hardware;
    static bool hardwareChecked;

    /// <summary>Kullanılabilir donanım H.264 kodlayıcısı (NVIDIA, Intel, AMD sırasıyla küçük bir deneme kodlamasıyla), yoksa null.</summary>
    public static async Task<string?> DetectHardwareEncoderAsync(CancellationToken ct)
    {
        if (hardwareChecked) return hardware;
        foreach (var encoder in new[] { "h264_nvenc", "h264_qsv", "h264_amf" })
        {
            var result = await VideoProcess.RunAsync(VideoTools.Ffmpeg, ["-hide_banner", "-loglevel", "error", "-f", "lavfi",
                "-i", "color=c=black:s=320x240:r=30:d=0.2", "-pix_fmt", "yuv420p", "-c:v", encoder, "-f", "null", "-"], ct).ConfigureAwait(false);
            if (result.ExitCode == 0) { hardware = encoder; break; }
        }
        hardwareChecked = true;
        return hardware;
    }
}

public sealed record VideoJob(string Input, string OutputDirectory, double Start, double End, VideoCrop? Crop, double? MaxPartSeconds,
    VideoInfo Info, VideoResourceLevel Resource, string? Encoder);

public sealed record VideoExportResult(List<string> Outputs, bool HdrFallback, bool HardwareFallback);

/// <summary>Kırp + kısalt + (gerekirse) eşit parçalara böl → her parça ayrı MP4 (H.264 + AAC, +faststart).</summary>
public static class VideoExport
{
    static readonly object Gate = new();
    /// <summary>Bitmemiş öğenin dosyaları: Gözcü yarıda kapanırsa eksik set "bitmiş çıktı" gibi diskte kalmasın.</summary>
    static readonly HashSet<string> Incomplete = new(StringComparer.OrdinalIgnoreCase);

    static VideoExport()
    {
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            VideoProcess.KillAll();
            List<string> leftovers;
            lock (Gate) leftovers = [.. Incomplete];
            foreach (var path in leftovers) TryDelete(path);
        };
    }

    static void TryDelete(string path)
    {
        try { File.Delete(path); } catch { }
    }

    public static async Task<VideoExportResult> ExportAsync(VideoJob job, Action<int, int, double>? progress, CancellationToken ct)
    {
        if (job.End - job.Start <= 0) throw new VideoException("Geçersiz zaman aralığı: başlangıç bitişten önce olmalı.");
        var ranges = job.MaxPartSeconds is { } max && job.End - job.Start > max
            ? VideoRules.EqualSplits(job.Start, job.End, max)
            : new List<(double Start, double End)> { (job.Start, job.End) };
        Directory.CreateDirectory(job.OutputDirectory);
        var baseName = VideoRules.UniqueBaseName(Path.GetFileNameWithoutExtension(job.Input) + "_kirpildi", job.OutputDirectory);
        var outputs = new List<string>();
        bool hdrFallback = false, hardwareFallback = false;
        try
        {
            for (var i = 0; i < ranges.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var part = i + 1;
                progress?.Invoke(part, ranges.Count, 0);
                var output = Path.Combine(job.OutputDirectory, baseName + (ranges.Count > 1 ? $"_part{part}" : "") + ".mp4");
                // Ad seçimiyle yazım arasında başka biri bu adı almış olabilir: -y ezmesin.
                if (File.Exists(output)) throw new VideoException($"Çıktı dosyası zaten var, üzerine yazılmadı: {Path.GetFileName(output)}");
                lock (Gate) Incomplete.Add(output);
                outputs.Add(output);
                var (hdr, hw) = await ExportPartAsync(job, ranges[i], output, f => progress?.Invoke(part, ranges.Count, f), ct).ConfigureAwait(false);
                hdrFallback |= hdr;
                hardwareFallback |= hw;
            }
        }
        catch
        {
            // Öğe bitmedi: bu koşuda biten parçalar da silinir (eksik set kalmasın).
            foreach (var o in outputs) TryDelete(o);
            throw;
        }
        finally
        {
            lock (Gate) foreach (var o in outputs) Incomplete.Remove(o);
        }
        return new VideoExportResult(outputs, hdrFallback, hardwareFallback);
    }

    /// <summary>
    /// Sırayla: (renk dönüşümü + seçilen kodlayıcı) → (renk + libx264) → (dönüşümsüz + libx264). Yedek yol kullanıldıysa
    /// arayüz uyarır. İptal hiçbir yedeği tetiklemez.
    /// </summary>
    static async Task<(bool HdrFallback, bool HardwareFallback)> ExportPartAsync(VideoJob job, (double Start, double End) range, string output,
        Action<double> progress, CancellationToken ct)
    {
        var color = VideoAnalysis.ColorFilter(job.Info);
        var encoder = job.Encoder ?? "libx264";
        var attempts = new List<(string? Color, string Encoder)> { (color, encoder) };
        if (encoder != "libx264") attempts.Add((color, "libx264"));
        if (color is not null) attempts.Add((null, "libx264"));
        VideoException? last = null;
        foreach (var (c, e) in attempts)
        {
            try
            {
                await RunAsync(job, range, output, c, e, progress, ct).ConfigureAwait(false);
                return (color is not null && c is null, e != encoder);
            }
            catch (VideoException error)
            {
                last = error;
                Log.Write($"video dışa aktarma ({e}{(c is null ? "" : ", renk dönüşümü")}): {error.Message}");
            }
        }
        throw last!;
    }

    public static List<string> Arguments(VideoJob job, (double Start, double End) range, string output, string? color, string encoder)
    {
        var threads = VideoRules.Threads(job.Resource);
        var args = new List<string> { "-y", "-nostats", "-loglevel", "error", "-progress", "pipe:1" };
        // Girdi tarafı -threads çözmeyi sınırlar (asıl CPU/bellek tüketicisi).
        if (threads > 0) args.AddRange(["-threads", threads.ToString(CultureInfo.InvariantCulture)]);
        args.AddRange(["-protocol_whitelist", "file", "-ss", VideoRules.F(range.Start), "-i", job.Input, "-t", VideoRules.F(range.End - range.Start)]);
        args.AddRange(["-map", "0:v:0", "-map", "0:a:0?"]);
        var filters = new List<string>();
        if (job.Crop is { } crop) filters.Add(crop.Filter);
        if (color is not null) filters.Add(color);
        if (filters.Count > 0) args.AddRange(["-vf", string.Join(",", filters)]);
        var width = job.Crop?.Width ?? job.Info.Width;
        var height = job.Crop?.Height ?? job.Info.Height;
        // Kalite sabit (sahip): çözünürlüğe göre yüksek bit hızı; kalite seçici yok.
        args.AddRange(["-pix_fmt", "yuv420p", "-c:v", encoder, "-b:v", $"{VideoRules.BitrateKbps(width, height)}k"]);
        if (encoder == "libx264") args.AddRange(["-preset", "medium", "-profile:v", "high"]);
        if (color is not null) args.AddRange(["-color_primaries", "bt709", "-color_trc", "bt709", "-colorspace", "bt709"]);
        args.AddRange(["-c:a", "aac", "-b:a", "128k", "-movflags", "+faststart", "-avoid_negative_ts", "make_zero"]);
        if (threads > 0) args.AddRange(["-threads", threads.ToString(CultureInfo.InvariantCulture)]);
        args.Add(output);
        return args;
    }

    static async Task RunAsync(VideoJob job, (double Start, double End) range, string output, string? color, string encoder,
        Action<double> progress, CancellationToken ct)
    {
        var duration = range.End - range.Start;
        void OnLine(string line)
        {
            if (!line.StartsWith("out_time_us=", StringComparison.Ordinal)) return;
            if (long.TryParse(line["out_time_us=".Length..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var us) && duration > 0)
                progress(Math.Clamp(us / 1e6 / duration, 0, 1));
        }
        VideoProcess.Result result;
        try
        {
            result = await VideoProcess.RunAsync(VideoTools.Ffmpeg, Arguments(job, range, output, color, encoder), ct, OnLine,
                VideoRules.Priority(job.Resource)).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            TryDelete(output);
            throw;
        }
        if (result.ExitCode != 0 || !File.Exists(output) || new FileInfo(output).Length < 1024)
        {
            TryDelete(output);
            throw new VideoException("Dışa aktarma başarısız: " + VideoRules.Friendly(result.Error));
        }
        progress(1);
    }
}

public enum VideoStatus { Waiting, Processing, Done, Failed }

public sealed class VideoItem(string source)
{
    public string Source { get; } = source;
    public string Name => System.IO.Path.GetFileName(Source);
    public VideoStatus Status { get; set; }
    /// <summary>null = kullanıcı bu videoda elle bir şey değiştirmedi; işlemde otomatik kurallar uygulanır.</summary>
    public VideoItemSettings? Settings { get; set; }
    public List<string> Outputs { get; set; } = [];
    public string? Warning { get; set; }
    public string? Error { get; set; }
}

public sealed record VideoBatchOptions(string OutputDirectory, double? MaxPartSeconds, VideoResourceLevel Resource, string? Encoder);

/// <summary>
/// Kuyruk: TÜM videolar SIRAYLA işlenir (aynı anda tek ffmpeg). Elle düzenlenmiş videoda kullanıcının ayarları;
/// hiç dokunulmamışta otomatik kurallar (2 sn + düz giriş atlama). Arayüz iş parçacığından çağrılır.
/// </summary>
public sealed class VideoBatch
{
    public List<VideoItem> Items { get; } = [];
    public bool Busy { get; private set; }
    public string Progress { get; private set; } = "";
    public double Fraction { get; private set; }
    public string? LastError { get; set; }
    public string? LastOutputDirectory { get; private set; }
    public bool LastRunCancelled { get; private set; }
    public event Action? Changed;
    /// <summary>Öğe işlenmeden hemen önce (arayüz düzenleyicideki son hâli kaydeder).</summary>
    public Action<VideoItem>? BeforeItem { get; set; }
    CancellationTokenSource? cancel;

    public int DoneCount => Items.Count(i => i.Status == VideoStatus.Done);
    public int FailedCount => Items.Count(i => i.Status == VideoStatus.Failed);

    public async Task RunAsync(VideoBatchOptions options)
    {
        if (Busy || Items.Count == 0) return;
        Busy = true;
        LastError = null;
        LastOutputDirectory = null;
        LastRunCancelled = false;
        var cts = cancel = new CancellationTokenSource();
        var ct = cts.Token;
        // Hepsi bitmişken yeniden basıldıysa niyet "yeniden işle"dir.
        var all = Items.All(i => i.Status == VideoStatus.Done);
        foreach (var i in Items) if (all || i.Status != VideoStatus.Done) i.Status = VideoStatus.Waiting;
        Changed?.Invoke();
        string? lastDirectory = null;
        try
        {
            while (!ct.IsCancellationRequested && Items.FirstOrDefault(i => i.Status == VideoStatus.Waiting) is { } next)
            {
                var item = next;
                BeforeItem?.Invoke(item);
                item.Status = VideoStatus.Processing;
                item.Error = null;
                item.Warning = null;
                var label = $"{Items.IndexOf(item) + 1}/{Items.Count}: {item.Name}";
                Report(label, 0);
                var reporter = new Progress<(int Part, int Total, double Fraction)>(p =>
                {
                    if (!Busy || item.Status != VideoStatus.Processing) return;
                    Report(p.Total > 1 ? $"{label} — parça {p.Part}/{p.Total}" : label, (p.Part - 1 + p.Fraction) / p.Total);
                });
                IProgress<(int Part, int Total, double Fraction)> sink = reporter;
                try
                {
                    var info = await VideoAnalysis.ProbeAsync(item.Source, ct);
                    double start, end;
                    VideoCrop? crop = null;
                    if (item.Settings is { } s)
                    {
                        start = Math.Min(Math.Max(0, s.TrimStart), info.Duration);
                        end = Math.Min(Math.Max(s.TrimStart + 0.1, s.TrimEnd), info.Duration);
                        if (s.CropEnabled) crop = VideoRules.PixelCrop(s.CropX, s.CropY, s.CropW, s.CropH, info.Width, info.Height);
                    }
                    else
                    {
                        var flat = await VideoAnalysis.DetectLeadingFlatAsync(item.Source, info.Duration, ct);
                        start = VideoRules.AutoTrimStart(info.Duration, flat);
                        end = info.Duration;
                    }
                    ct.ThrowIfCancellationRequested();
                    var directory = string.IsNullOrWhiteSpace(options.OutputDirectory) ? Path.GetDirectoryName(item.Source)! : options.OutputDirectory;
                    lastDirectory = directory;
                    var result = await VideoExport.ExportAsync(
                        new VideoJob(item.Source, directory, start, end, crop, options.MaxPartSeconds, info, options.Resource, options.Encoder),
                        (part, total, fraction) => sink.Report((part, total, fraction)), ct);
                    item.Status = VideoStatus.Done;
                    item.Outputs = result.Outputs;
                    item.Warning = result.HdrFallback
                        ? "HDR renk dönüşümü yedek yolla yapıldı; bazı uygulamalarda renkler soluk görünebilir."
                        : result.HardwareFallback ? "Donanım kodlayıcı çalışmadı; libx264 ile kodlandı (kalite aynı)." : null;
                }
                catch (OperationCanceledException)
                {
                    item.Status = VideoStatus.Waiting;
                    LastError = "İşlem durduruldu.";
                }
                catch (Exception e)
                {
                    item.Status = VideoStatus.Failed;
                    item.Error = e is VideoException or InvalidDataException ? e.Message : "Beklenmeyen hata: " + e.Message;
                    Log.Write("video: " + e.GetType().Name + " " + e.Message);
                }
                Changed?.Invoke();
            }
        }
        finally
        {
            foreach (var i in Items) if (i.Status == VideoStatus.Processing) i.Status = VideoStatus.Waiting;
            LastRunCancelled = ct.IsCancellationRequested;
            Busy = false;
            Progress = "";
            Fraction = 0;
            LastOutputDirectory = lastDirectory;
            cancel = null;
            cts.Dispose();
            Changed?.Invoke();
        }
    }

    /// <summary>Süren işi durdurur: ffmpeg öldürülür, yarım dosya silinir, öğe sıraya döner.</summary>
    public void Cancel()
    {
        if (!Busy || cancel is null) return;
        Progress = "Durduruluyor…";
        cancel.Cancel();
        Changed?.Invoke();
    }

    void Report(string text, double fraction)
    {
        Progress = text;
        Fraction = fraction;
        Changed?.Invoke();
    }
}

/// <summary>Video Kırpıcı ayarları (ayrı dosya: %APPDATA%\Gozcu\video-kirpici.json). Yalnız kullanıcı değiştirince yazılır.</summary>
public sealed class VideoSettings
{
    /// <summary>Boş = videonun bulunduğu klasör.</summary>
    public string OutputDirectory { get; set; } = "";
    public string Resource { get; set; } = "high";
    public bool UseHardware { get; set; }

    public static string FilePath => Path.Combine(AppPaths.Root, "video-kirpici.json");
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    [System.Text.Json.Serialization.JsonIgnore]
    public VideoResourceLevel Level => Resource switch { "low" => VideoResourceLevel.Low, "medium" => VideoResourceLevel.Medium, _ => VideoResourceLevel.High };

    public static VideoSettings Load()
    {
        try
        {
            if (File.Exists(FilePath)) return JsonSerializer.Deserialize<VideoSettings>(File.ReadAllText(FilePath), Json) ?? new VideoSettings();
        }
        catch (Exception e) { Log.Write("video ayarları okunamadı: " + e.GetType().Name); }
        return new VideoSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.Root);
            var temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(this, Json));
            File.Move(temp, FilePath, overwrite: true);
        }
        catch (Exception e) { Log.Write("video ayarları yazılamadı: " + e.GetType().Name); }
    }
}
