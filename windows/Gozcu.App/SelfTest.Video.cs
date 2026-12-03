using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Gozcu.App;

/// <summary>
/// Video Kırpıcı öz sınaması (CI'da gerçek Windows'ta): ffmpeg GERÇEKTEN GitHub'dan indirilir ve SHA-256 ile doğrulanır,
/// lavfi ile deneme videoları üretilir (ilk 1 sn siyah, HDR/HLG 10-bit HEVC, döndürülmüş), sayfa kullanıcı gibi
/// sürülür (ekle → aç → otomatik atlama → kırp → böl → sırayla işle → durdur) ve çıktılar ffprobe ile denetlenir.
/// Bu sınamanın ağa çıktığı tek yer ffmpeg indirmesidir (GitHub); kullanıcı verisi gönderilmez.
/// </summary>
public static partial class SelfTest
{
    sealed class VideoRecorder<T> : IProgress<T>
    {
        public readonly List<T> Items = [];
        public void Report(T value) { lock (Items) Items.Add(value); }
    }

    /// <summary>Sahte FFmpeg sürüm sayfası: özet bilerek yanlış → paket kurulmamalı.</summary>
    sealed class FakeFfmpegRelease(byte[] package) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = request.RequestUri!.ToString();
            if (url == VideoTools.ReleaseApi)
            {
                var json = "{\"assets\":[{\"name\":\"ffmpeg-n9.1-latest-win64-gpl-shared-9.1.zip\",\"browser_download_url\":"
                    + "\"https://github.com/FFmpeg-Builds/FFmpeg-Builds/releases/download/latest/ffmpeg-n9.1-latest-win64-gpl-shared-9.1.zip\","
                    + "\"digest\":\"sha256:" + new string('0', 64) + "\"}]}";
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(package) });
        }
    }

    static async Task VideoTest(Report r, string dir)
    {
        // İndirme + kodlama için bekçiye ek süre; sonra kalan sınamalara yeniden tam süre verilir.
        watchdog?.Change(TimeSpan.FromSeconds(420), Timeout.InfiniteTimeSpan);
        // ffmpeg (~190 MB açılmış) kanıt klasörüne değil geçici klasöre kurulur ve sonda silinir: kanıt artefaktı şişmesin.
        var tools = Path.Combine(Path.GetTempPath(), "Gozcu-sinama-" + Environment.ProcessId);
        try { await VideoTestCore(r, dir, tools); }
        catch (Exception e) { r.Check(false, "Video Kırpıcı sınaması beklenmedik biçimde durdu", e.ToString()); }
        finally
        {
            VideoProcess.KillAll();
            try { if (Directory.Exists(tools)) Directory.Delete(tools, true); }
            catch (Exception e) { r.Note("geçici ffmpeg klasörü silinemedi: " + e.Message); }
            watchdog?.Change(TimeSpan.FromSeconds(240), Timeout.InfiniteTimeSpan);
        }
    }

    static async Task VideoTestCore(Report r, string dir, string tools)
    {
        // 1) Kurallar (Mac ile aynı değerler)
        r.Check(VideoRules.AutoTrimStart(10, 1.0) == 2.0 && Math.Abs(VideoRules.AutoTrimStart(4.5, 1.0) - 1.1) < 1e-9
                && VideoRules.AutoTrimStart(4, null) == 0 && Math.Abs(VideoRules.AutoTrimStart(30, 12) - 12.1) < 1e-9 && VideoRules.AutoTrimStart(6, 5.5) == 2.0,
            "video kuralları: >5 sn’de 2 sn atlama, düz giriş daha uzunsa oraya kadar (sona 1 sn kala tavan)");
        var splits = VideoRules.EqualSplits(0, 720, 300);
        r.Check(splits.Count == 3 && splits.All(s => Math.Abs(s.End - s.Start - 240) < 1e-9) && VideoRules.EqualSplits(2, 10, 3).Count == 3,
            "video kuralları: eşit bölme (12 dk, en çok 5 dk → 3 × 4 dk)");
        r.Check(VideoRules.BitrateKbps(640, 360) == 2000 && VideoRules.BitrateKbps(1280, 720) == 5000 && VideoRules.BitrateKbps(1920, 1080) == 10000
                && VideoRules.BitrateKbps(1080, 1920) == 10000 && VideoRules.BitrateKbps(2560, 1440) == 16000 && VideoRules.BitrateKbps(3840, 2160) == 35000,
            "video kuralları: bit hızı tablosu Mac ile aynı (2 · 5 · 10 · 16 · 35 Mbps)");
        static string AssetJson(string name, char hex, string host = "https://github.com/x/y/releases/download/latest/") =>
            "{\"name\":\"" + name + "\",\"browser_download_url\":\"" + host + name + "\",\"digest\":\"sha256:" + new string(hex, 64) + "\"}";
        var sample = "{\"assets\":[" + string.Join(",",
            AssetJson("ffmpeg-master-latest-win64-gpl-shared.zip", 'a'),
            AssetJson("ffmpeg-n8.1-latest-win64-gpl-shared-8.1.zip", 'b'),
            AssetJson("ffmpeg-n9.1-latest-win64-gpl-shared-9.1.zip", 'c'),
            AssetJson("ffmpeg-n9.1-latest-win64-gpl-9.1.zip", 'd'),
            AssetJson("ffmpeg-n10.0-latest-win64-gpl-shared-10.0.zip", 'f', "https://example.com/")) + "]}";
        var chosen = VideoTools.ChooseAsset(sample);
        r.Check(chosen is { Name: "ffmpeg-n9.1-latest-win64-gpl-shared-9.1.zip" } && chosen.Sha256 == new string('c', 64)
                && VideoTools.ParseChecksum(new string('e', 64) + "  ffmpeg-master-latest-win64-gpl-shared.zip\n", VideoTools.FallbackAsset) == new string('e', 64),
            "ffmpeg paketi seçimi: en yeni kararlı win64 GPL (shared), yalnız github.com adresi, GitHub SHA-256 özeti", chosen?.Name ?? "seçilmedi");

        // 2) SHA-256 tutmayan paket kurulmaz (sahte sunucu; ağa çıkılmaz)
        VideoTools.FolderOverride = Path.Combine(tools, "bozuk", "ffmpeg");
        var rejected = false;
        try { await VideoTools.InstallAsync(null, CancellationToken.None, new FakeFfmpegRelease(Encoding.UTF8.GetBytes("bozuk paket"))); }
        catch (InvalidDataException) { rejected = true; }
        var leftovers = Directory.Exists(Path.Combine(tools, "bozuk")) ? Directory.GetFileSystemEntries(Path.Combine(tools, "bozuk")).Length : 0;
        r.Check(rejected && !VideoTools.IsInstalled && leftovers == 0, "ffmpeg: SHA-256 tutmayan paket silindi, kurulmadı", $"artık dosya {leftovers}");

        // 3) Gerçek indirme (GitHub) + doğrulama + açma
        VideoTools.FolderOverride = Path.Combine(tools, "araclar", "ffmpeg");
        var progress = new VideoRecorder<(string Text, double Fraction)>();
        var clock = Stopwatch.StartNew();
        VideoTools.Installed installed;
        try { installed = await VideoTools.InstallAsync(progress, CancellationToken.None); }
        catch (Exception e)
        {
            r.Check(false, "ffmpeg GitHub’dan indirilemedi", e.GetType().Name + ": " + e.Message);
            return;
        }
        var version = await VideoProcess.RunAsync(VideoTools.Ffmpeg, ["-hide_banner", "-version"], CancellationToken.None);
        var firstLine = version.Text.Split('\n').FirstOrDefault()?.Trim() ?? "";
        List<(string Text, double Fraction)> steps;
        lock (progress.Items) steps = [.. progress.Items];
        r.Check(VideoTools.IsInstalled && installed.Sha256.Length == 64 && installed.AssetName.Contains("win64-gpl-shared") && version.ExitCode == 0
                && firstLine.StartsWith("ffmpeg version", StringComparison.Ordinal) && steps.Count >= 3 && steps[^1].Fraction == 1,
            "ffmpeg GitHub’dan indirildi, SHA-256 doğrulandı, açıldı ve çalışıyor",
            $"{installed.AssetName} · {installed.Bytes >> 20} MB · {clock.Elapsed.TotalSeconds:0.0} sn · {steps.Count} ilerleme adımı · {firstLine}");
        r.Check(!File.Exists(Path.Combine(VideoTools.Folder, "ffplay.exe")) && Directory.GetFiles(VideoTools.Folder, "*.dll").Length > 0
                && !File.Exists(Path.Combine(Path.GetDirectoryName(VideoTools.Folder)!, "ffmpeg-indiriliyor.zip")),
            "ffmpeg: yalnız ffmpeg/ffprobe + DLL’ler açıldı, indirilen zip silindi");

        // 4) Deneme videoları
        var videos = Path.Combine(dir, "video");
        Directory.CreateDirectory(videos);
        var mainVideo = Path.Combine(videos, "Deneme siyah giriş.mp4");
        var shortVideo = Path.Combine(videos, "Kısa giriş.mp4");
        var hdrVideo = Path.Combine(videos, "HDR deneme.mov");
        var rotated = Path.Combine(videos, "Dikey.mp4");
        var made = new List<(string Name, VideoProcess.Result Result)>
        {
            ("1 sn siyah + 9 sn içerik 1280×720 sesli", await VideoProcess.RunAsync(VideoTools.Ffmpeg, ["-hide_banner", "-loglevel", "error", "-y",
                "-f", "lavfi", "-i", "color=c=black:s=1280x720:r=30:d=1", "-f", "lavfi", "-i", "testsrc2=s=1280x720:r=30:d=9",
                "-f", "lavfi", "-i", "sine=frequency=440:sample_rate=48000:duration=10",
                "-filter_complex", "[0:v][1:v]concat=n=2:v=1:a=0[v]", "-map", "[v]", "-map", "2:a",
                "-c:v", "libx264", "-preset", "veryfast", "-pix_fmt", "yuv420p", "-c:a", "aac", "-shortest", mainVideo], CancellationToken.None)),
            ("1 sn siyah + 3,5 sn içerik 640×360 sessiz", await VideoProcess.RunAsync(VideoTools.Ffmpeg, ["-hide_banner", "-loglevel", "error", "-y",
                "-f", "lavfi", "-i", "color=c=black:s=640x360:r=30:d=1", "-f", "lavfi", "-i", "testsrc2=s=640x360:r=30:d=3.5",
                "-filter_complex", "[0:v][1:v]concat=n=2:v=1:a=0[v]", "-map", "[v]",
                "-c:v", "libx264", "-preset", "veryfast", "-pix_fmt", "yuv420p", shortVideo], CancellationToken.None)),
            ("HDR (HLG, BT.2020, 10-bit HEVC) 2,5 sn", await VideoProcess.RunAsync(VideoTools.Ffmpeg, ["-hide_banner", "-loglevel", "error", "-y",
                "-f", "lavfi", "-i", "testsrc2=s=640x360:r=30:d=2.5",
                "-vf", "format=yuv420p10le,setparams=color_primaries=bt2020:color_trc=arib-std-b67:colorspace=bt2020nc:range=tv",
                "-c:v", "libx265", "-preset", "ultrafast", "-x265-params", "log-level=error", "-tag:v", "hvc1", hdrVideo], CancellationToken.None)),
        };
        made.Add(("dikey (90° döndürme bilgisi)", await VideoProcess.RunAsync(VideoTools.Ffmpeg, ["-hide_banner", "-loglevel", "error", "-y",
            "-display_rotation", "90", "-i", mainVideo, "-t", "2", "-c", "copy", rotated], CancellationToken.None)));
        var failedMake = made.Where(m => m.Result.ExitCode != 0).ToList();
        r.Check(failedMake.Count == 0, "deneme videoları lavfi ile üretildi", string.Join(" | ", failedMake.Select(m => m.Name + ": " + m.Result.Error.Trim())));
        if (failedMake.Count > 0) return;

        // 5) ffprobe: boyut, süre, HDR, döndürme; video olmayan dosya reddedilir
        var mainInfo = await VideoAnalysis.ProbeAsync(mainVideo, CancellationToken.None);
        var hdrInfo = await VideoAnalysis.ProbeAsync(hdrVideo, CancellationToken.None);
        var rotatedInfo = await VideoAnalysis.ProbeAsync(rotated, CancellationToken.None);
        r.Check(mainInfo is { Width: 1280, Height: 720, IsHdr: false } && Math.Abs(mainInfo.Duration - 10) < 0.1
                && hdrInfo is { IsHdr: true, NeedsToneMap: true, Codec: "hevc" } && rotatedInfo is { Width: 720, Height: 1280 },
            "video bilgisi: boyut/süre, HDR (HLG) tanındı, dikey video döndürülmüş boyutla okundu",
            $"{mainInfo.Width}×{mainInfo.Height} {mainInfo.Duration:0.00} sn · HDR {hdrInfo.Transfer}/{hdrInfo.Primaries} {hdrInfo.Codec} · dikey {rotatedInfo.Width}×{rotatedInfo.Height}");
        var fake = Path.Combine(videos, "sahte.mp4");
        File.WriteAllText(fake, "bu bir video değil");
        string? fakeError = null;
        try { await VideoAnalysis.ProbeAsync(fake, CancellationToken.None); }
        catch (VideoException e) { fakeError = e.Message; }
        r.Check(fakeError is not null, "video olmayan dosya anlaşılır hatayla reddedildi", fakeError ?? "kabul edildi");

        // 6) Düz/siyah giriş algılama
        var flatMain = await VideoAnalysis.DetectLeadingFlatAsync(mainVideo, mainInfo.Duration, CancellationToken.None);
        var flatHdr = await VideoAnalysis.DetectLeadingFlatAsync(hdrVideo, hdrInfo.Duration, CancellationToken.None);
        r.Check(flatMain is { } fm && Math.Abs(fm - 1.0) < 0.1 && flatHdr is null, "siyah giriş algılandı (1,0 sn); içerikle başlayan videoda yok",
            $"siyah bitişi {flatMain?.ToString("0.000") ?? "yok"} · HDR {flatHdr?.ToString("0.000") ?? "yok"}");

        // 7) Ana pencerede sayfa: kullanıcı gibi sür
        var replies = new RepliesStore(Path.Combine(dir, "veri", "yanitlar-video.json"), persists: false);
        var settingsExisted = File.Exists(VideoSettings.FilePath);
        var main = new MainWindow(PreviewService(false), replies, new PreviewHost()) { Left = 20, Top = 20 };
        main.Show();
        await Task.Delay(300);
        var nav = VideoFindLogical<Button>(main, b => b.Content is Panel p && p.Children.OfType<TextBlock>().Any(t => t.Text == "Video Kırpıcı"));
        nav?.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        await Task.Delay(300);
        var page = VideoFindLogical<VideoPage>(main, _ => true);
        r.Check(nav is not null && page is not null, "ana pencerede solda “Video Kırpıcı” aracı açıldı");
        if (page is null) { main.Hide(); return; }
        r.Check(!settingsExisted && !File.Exists(VideoSettings.FilePath), "sayfa açılınca ayar dosyası yazılmadı (yalnız kullanıcı değiştirince)");
        page.OpenFolderWhenDone = false;
        var outDir = Path.Combine(dir, "video-cikti");
        page.SetOutputDirectory(outDir);
        var savedSettings = File.Exists(VideoSettings.FilePath) ? File.ReadAllText(VideoSettings.FilePath) : "";
        r.Check(VideoSettings.Load().OutputDirectory == outDir && !savedSettings.Contains("Level"), "çıktı klasörü seçilince kalıcı oldu (video-kirpici.json, yalnız gerçek ayarlar)");
        var notes = Path.Combine(videos, "notlar.txt");
        File.WriteAllText(notes, "video değil");
        var added = page.AddFiles([mainVideo, shortVideo, hdrVideo, notes]);
        var again = page.AddFiles([mainVideo]);
        r.Check(added == 3 && again == 0 && page.Batch.Items.Count == 3 && page.Selected == page.Batch.Items[0],
            "sıraya 3 video eklendi (tekrar ve video olmayan elendi), ilki açıldı", $"eklenen {added}, tekrar {again}");

        bool EditorReady(double start) => !page.Analyzing && page.Info is not null && page.FramesShown > 0 && Math.Abs(page.TrimStart - start) < 0.15;
        var ready = await VideoWaitUntil(() => EditorReady(2.0), 40);
        r.Check(ready && page.Info is { Width: 1280, Height: 720 } && page.AutoNote?.Contains("otomatik atlandı") == true,
            "açılan videoda baştan 2 sn otomatik atlandı (not gösterildi), önizleme karesi ffmpeg ile çizildi",
            $"başlangıç {page.TrimStart:0.00} · kare {page.FramesShown} · not: {page.AutoNote ?? "yok"}");
        // Kullanıcı: kırpma kutusunu açıp alttan %25 keser, "eşit parçalara böl"ü seçer (deneme için en çok 3 sn).
        page.SetCrop(true, 0, 0, 1, 0.75);
        page.SetSplit(true, 0.05);
        var frames = page.FramesShown;
        page.Select(page.Batch.Items[1]);
        var first = page.Batch.Items[0];
        r.Check(first.Settings is { CropEnabled: true, CropH: 0.75 } s1 && Math.Abs(s1.TrimStart - 2.0) < 0.15,
            "elle değiştirilen video başka videoya geçince ayarlarıyla kaydedildi", first.Settings?.ToString() ?? "kaydedilmedi");
        ready = await VideoWaitUntil(() => EditorReady(1.1) && page.FramesShown > frames, 40);
        r.Check(ready, "kısa videoda (≤5 sn) yalnız siyah giriş atlandı (1,1 sn)", $"başlangıç {page.TrimStart:0.00}");
        frames = page.FramesShown;
        page.Select(page.Batch.Items[2]);
        ready = await VideoWaitUntil(() => EditorReady(0) && page.FramesShown > frames, 40);
        r.Check(ready && page.Batch.Items[1].Settings is null, "videoya yalnız bakmak ayar kaydetmedi (otomatik kurallar korunur); HDR önizleme karesi çizildi",
            $"kısa video ayarı: {page.Batch.Items[1].Settings?.ToString() ?? "yok (otomatik)"} · kare {page.FramesShown}");

        var hardware = await VideoAnalysis.DetectHardwareEncoderAsync(CancellationToken.None);
        r.Note("donanım kodlayıcı: " + (hardware ?? "bu makinede yok (libx264 kullanılır)"));

        // 8) Sırayla işle
        var order = new List<string>();
        var maxBusy = 0;
        void Track()
        {
            var processing = page.Batch.Items.Where(i => i.Status == VideoStatus.Processing).ToList();
            maxBusy = Math.Max(maxBusy, processing.Count);
            foreach (var p in processing) if (!order.Contains(p.Name)) order.Add(p.Name);
        }
        Action track = Track;
        page.Batch.Changed += track;
        clock.Restart();
        await page.ProcessAsync();
        page.Batch.Changed -= track;
        var items = page.Batch.Items;
        r.Check(items.All(i => i.Status == VideoStatus.Done) && maxBusy == 1 && order.SequenceEqual(items.Select(i => i.Name)),
            "kuyruk SIRAYLA işlendi (aynı anda tek ffmpeg), üçü de bitti",
            $"{clock.Elapsed.TotalSeconds:0.0} sn · sıra: {string.Join(" → ", order)} · " + string.Join(" | ", items.Select(i => $"{i.Name}: {i.Status} {i.Error}")));

        // Video 1: 2 sn atlandı, alttan %25 kırpıldı (1280×540), 8 sn → 3 eşit parça, 5 Mbps, +faststart
        var parts = items[0].Outputs;
        var facts = new List<VideoOutputFacts>();
        foreach (var part in parts) facts.Add(await ProbeVideoOutput(part));
        r.Check(parts.Count == 3 && parts.Select(p => Path.GetFileName(p)).SequenceEqual(new[] { 1, 2, 3 }.Select(n => $"Deneme siyah giriş_kirpildi_part{n}.mp4")),
            "kırp + böl: 3 parça, adlar video_kirpildi_partN.mp4", string.Join(", ", parts.Select(p => Path.GetFileName(p))));
        r.Check(facts.Count == 3 && facts.All(f => f is { Codec: "h264", Width: 1280, Height: 540, PixelFormat: "yuv420p" } && Math.Abs(f.Duration - 8.0 / 3) < 0.15)
                && Math.Abs(facts.Sum(f => f.Duration) - 8.0) < 0.3,
            "çıktı: H.264 yuv420p 1280×540, parçalar eşit (≈2,67 sn), toplam 8 sn (baştan 2 sn atlandı)",
            string.Join(" | ", facts.Select(f => f.ToString())));
        r.Check(facts.Count == 3 && facts.All(f => f.VideoKbps >= 5000 * 0.6 && f.VideoKbps <= 5000 * 1.5) && facts.All(f => f.HasAudio),
            "kalite: sabit yüksek bit hızı (1280×540 → 5 Mbps hedef), ses AAC", string.Join(", ", facts.Select(f => $"{f.VideoKbps} kbps")));
        r.Check(parts.Count == 3 && parts.All(VideoMoovFirst), "+faststart: moov kutusu mdat’tan önce (WhatsApp’ta hemen oynar)");
        var flatOut = parts.Count > 0 ? await VideoAnalysis.DetectLeadingFlatAsync(parts[0], facts[0].Duration, CancellationToken.None) : -1;
        r.Check(parts.Count > 0 && flatOut is null, "çıktının ilk karesi siyah değil (WhatsApp kapağı düzgün)");

        // Video 2 (hiç elle dokunulmadı): otomatik kurallar — 1,1 sn atlandı, kırpılmadı, 3,4 sn → 2 eşit parça
        var shortFacts = new List<VideoOutputFacts>();
        foreach (var part in items[1].Outputs) shortFacts.Add(await ProbeVideoOutput(part));
        r.Check(shortFacts.Count == 2 && shortFacts.All(f => f is { Codec: "h264", Width: 640, Height: 360, HasAudio: false } && Math.Abs(f.Duration - 1.7) < 0.15)
                && shortFacts.All(f => f.VideoKbps >= 2000 * 0.6),
            "otomatik öğe: siyah giriş atlandı (3,4 sn kaldı), kırpılmadı, 2 eşit parça, sessiz video sorunsuz, Türkçe dosya adı",
            string.Join(" | ", shortFacts.Select(f => f.ToString())));

        // Video 3: HDR → BT.709 ton eşleme (WhatsApp'ta soluk görünmesin)
        var hdrFacts = items[2].Outputs.Count == 1 ? await ProbeVideoOutput(items[2].Outputs[0]) : null;
        r.Check(hdrFacts is { Codec: "h264", PixelFormat: "yuv420p", Transfer: "bt709", Primaries: "bt709" } && Math.Abs(hdrFacts.Duration - 2.5) < 0.15 && items[2].Warning is null,
            "HDR (HLG) girdi BT.709’a ton eşlendi (yedek yol gerekmedi)", hdrFacts?.ToString() + " · uyarı: " + (items[2].Warning ?? "yok"));

        // 9) Ekran görüntüsü: işlenmiş sıra + elle ayarlı video (kırpma kutusu) açık
        frames = page.FramesShown;
        page.Select(items[0]);
        await VideoWaitUntil(() => !page.Analyzing && page.FramesShown > frames, 30);
        await Task.Delay(300);
        main.UpdateLayout();
        if (main.Content is FrameworkElement content) SavePng(content, Path.Combine(dir, "ana-video.png"));
        SavePng(page, Path.Combine(dir, "video-sayfa.png"));
        r.Check(File.Exists(Path.Combine(dir, "ana-video.png")) && File.Exists(Path.Combine(dir, "video-sayfa.png")),
            "Video Kırpıcı ekran görüntüleri yazıldı (ana-video.png, video-sayfa.png)");

        // 10) Durdur: hepsi bitmişken yeniden işle → kısa süre sonra durdur. Yarım dosya kalmamalı, öğe sıraya dönmeli.
        var before = new HashSet<string>(Directory.GetFiles(outDir), StringComparer.OrdinalIgnoreCase);
        var run = page.ProcessAsync();
        await Task.Delay(700);
        var wasBusy = page.Batch.Busy;
        page.Batch.Cancel();
        await run;
        var created = Directory.GetFiles(outDir).Where(f => !before.Contains(f)).ToList();
        var orphan = created.Where(f => !items.Any(i => i.Status == VideoStatus.Done && i.Outputs.Contains(f, StringComparer.OrdinalIgnoreCase))).ToList();
        r.Check(wasBusy && page.Batch.LastRunCancelled && page.Batch.LastError == "İşlem durduruldu." && orphan.Count == 0
                && items.Any(i => i.Status == VideoStatus.Waiting) && !items.Any(i => i.Status == VideoStatus.Processing),
            "Durdur: ffmpeg durdu, yarım dosya kalmadı, yarıda kalan video sıraya döndü",
            $"yeni dosya {created.Count}, sahipsiz {orphan.Count} · " + string.Join(", ", items.Select(i => i.Status)));
        main.Hide();
    }

    sealed record VideoOutputFacts(string Codec, int Width, int Height, string PixelFormat, double Duration, long VideoKbps, string Transfer, string Primaries, bool HasAudio)
    {
        public override string ToString() => $"{Codec} {Width}×{Height} {PixelFormat} {Duration:0.00} sn {VideoKbps} kbps {Transfer}/{Primaries}{(HasAudio ? " +ses" : "")}";
    }

    static async Task<VideoOutputFacts> ProbeVideoOutput(string path)
    {
        var result = await VideoProcess.RunAsync(VideoTools.Ffprobe, ["-v", "error",
            "-show_entries", "stream=codec_type,codec_name,width,height,pix_fmt,bit_rate,color_transfer,color_primaries",
            "-show_entries", "format=duration", "-of", "json", path], CancellationToken.None);
        using var doc = JsonDocument.Parse(result.Text);
        var root = doc.RootElement;
        static string Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
        var streams = root.GetProperty("streams").EnumerateArray().ToList();
        var video = streams.First(s => Str(s, "codec_type") == "video");
        var audio = streams.Any(s => Str(s, "codec_type") == "audio");
        double.TryParse(Str(root.GetProperty("format"), "duration"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var duration);
        long.TryParse(Str(video, "bit_rate"), out var bitrate);
        return new VideoOutputFacts(Str(video, "codec_name"), video.TryGetProperty("width", out var w) ? w.GetInt32() : 0,
            video.TryGetProperty("height", out var h) ? h.GetInt32() : 0, Str(video, "pix_fmt"), duration, bitrate / 1000,
            Str(video, "color_transfer"), Str(video, "color_primaries"), audio);
    }

    /// <summary>MP4 üst düzey kutuları: moov, mdat'tan önce mi (+faststart)?</summary>
    static bool VideoMoovFirst(string path)
    {
        using var file = File.OpenRead(path);
        var header = new byte[8];
        long position = 0;
        int index = 0, moov = -1, mdat = -1;
        while (position + 8 <= file.Length && index < 64)
        {
            file.Position = position;
            file.ReadExactly(header);
            long size = BinaryPrimitives.ReadUInt32BigEndian(header);
            var type = Encoding.ASCII.GetString(header, 4, 4);
            if (size == 1)
            {
                var large = new byte[8];
                file.ReadExactly(large);
                size = (long)BinaryPrimitives.ReadUInt64BigEndian(large);
            }
            if (type == "moov" && moov < 0) moov = index;
            if (type == "mdat" && mdat < 0) mdat = index;
            if (size < 8) break;
            position += size;
            index++;
        }
        return moov >= 0 && mdat >= 0 && moov < mdat;
    }

    static async Task<bool> VideoWaitUntil(Func<bool> condition, int seconds)
    {
        for (var i = 0; i < seconds * 10; i++)
        {
            if (condition()) return true;
            await Task.Delay(100);
        }
        return condition();
    }

    static T? VideoFindLogical<T>(DependencyObject root, Func<T, bool> match) where T : DependencyObject
    {
        if (root is T t && match(t)) return t;
        foreach (var child in LogicalTreeHelper.GetChildren(root))
            if (child is DependencyObject d && VideoFindLogical(d, match) is { } found) return found;
        return null;
    }
}
