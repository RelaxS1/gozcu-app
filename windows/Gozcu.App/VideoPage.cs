using System.Diagnostics;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Shapes = System.Windows.Shapes;

namespace Gozcu.App;

/// <summary>
/// Video Kırpıcı (Mac'teki Video Kırpıcı'nın Windows karşılığı): WhatsApp'a gidecek videoları sıraya al, önizle,
/// başını/sonunu kısalt, kırp, eşit parçalara böl, sırayla dışa aktar. Önizleme kareleri ffmpeg ile çıkarılır
/// (iPhone HEVC/HDR videolarında Windows oynatıcısına güvenilmez). Kalite seçici yoktur (sahip kararı).
/// Alt yazı bandı otomatik algılama Mac'te Apple Vision ile yapılıyor; Windows'ta kutu elle ayarlanır
/// (Windows OCR'ı projenin hedef çerçevesini Windows SDK'lı sürüme çevirmeyi gerektirir).
/// </summary>
public sealed class VideoPage : StackPanel
{
    public VideoBatch Batch { get; } = new();
    readonly VideoSettings settings = VideoSettings.Load();
    /// <summary>Bitince çıktı klasörü bir kez açılır (sınama kapatır).</summary>
    public bool OpenFolderWhenDone { get; set; } = true;
    /// <summary>Mac'teki gibi bölme seçimi kalıcı değildir.</summary>
    public bool SplitEnabled { get; private set; }
    public double MaxPartMinutes { get; private set; } = 5;

    // ---- Düzenleyici durumu ----
    VideoItem? selected;
    VideoInfo? info;
    double trimStart, trimEnd, position;
    /// <summary>Kullanıcı bu videoda elle bir şey değiştirdi mi? Yalnız o zaman ayarlar öğeye yazılır.</summary>
    bool dirty;
    bool syncing;
    int generation;
    string? autoNote, editorError;
    CancellationTokenSource? analysisCts, frameCts;
    public VideoItem? Selected => selected;
    public VideoInfo? Info => info;
    public double TrimStart => trimStart;
    public double TrimEnd => trimEnd;
    public string? AutoNote => autoNote;
    public bool Analyzing { get; private set; }
    public int FramesShown { get; private set; }

    // ---- ffmpeg kurulumu ----
    bool installing;
    string installText = "";
    double installFraction;
    string? installError;
    Task<bool>? installTask;
    string? hardwareText;

    // ---- Denetimler ----
    readonly TextBlock toolStatus = Ui.Caption("", wrap: true);
    readonly Button installButton;
    readonly ProgressBar installBar = new() { Height = 6, Minimum = 0, Maximum = 1, Width = 320, HorizontalAlignment = HorizontalAlignment.Left };
    readonly TextBlock queueTitle = Ui.Text("", 15, FontWeights.SemiBold);
    readonly StackPanel queueList = new();
    readonly Button removeButton;
    readonly TextBlock infoText = Ui.Caption("");
    readonly CropPreview preview = new();
    readonly TextBlock previewText = Ui.Text("", 12.5, color: Brushes.White, wrap: true);
    readonly Slider positionSlider = NewSlider(), startSlider = NewSlider(), endSlider = NewSlider();
    readonly TextBlock positionLabel = Ui.Caption(""), startLabel = Ui.Text("", 13), endLabel = Ui.Text("", 13), rangeLabel = Ui.Caption("");
    readonly CheckBox cropCheck;
    readonly TextBlock cropText = Ui.Caption("", wrap: true);
    readonly TextBlock noteText = Ui.Text("", 12, color: Ui.Orange, wrap: true);
    readonly TextBlock editorErrorText = Ui.Text("", 12, color: Ui.Red, wrap: true);
    readonly CheckBox splitCheck;
    readonly ComboBox maxCombo;
    readonly TextBlock splitText = Ui.Caption("", wrap: true);
    readonly TextBlock outputText = Ui.Caption("");
    readonly Button outputReset;
    readonly TextBlock resourceHint = Ui.Caption("", wrap: true);
    readonly TextBlock hardwareLabel = Ui.Caption("", wrap: true);
    readonly Button processButton, cancelButton, showButton;
    readonly ProgressBar progressBar = new() { Height = 6, Minimum = 0, Maximum = 1 };
    readonly TextBlock progressText = Ui.Caption("");
    readonly TextBlock errorText = Ui.Text("", 12, color: Ui.Red, wrap: true);
    readonly TextBlock itemMessage = Ui.Text("", 12, wrap: true);
    readonly TextBlock doneText = Ui.Text("", 13, FontWeights.SemiBold);
    readonly Border editorSection, trimSection;

    public VideoPage()
    {
        AllowDrop = true;
        Background = Brushes.Transparent;
        DragOver += (_, e) =>
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        };
        Drop += (_, e) =>
        {
            if (e.Data.GetData(DataFormats.FileDrop) is string[] files) AddFiles(files);
            e.Handled = true;
        };
        Batch.Changed += Refresh;
        Batch.BeforeItem = item => { if (item == selected) SaveEditorSettings(); };

        // Başlık + ffmpeg durumu
        installButton = Ui.Button(Ui.IconLabel("", "ffmpeg’i indir"), () => _ = EnsureToolsAsync(), primary: true, small: true);
        installButton.HorizontalAlignment = HorizontalAlignment.Left;
        Children.Add(Section("Video Kırpıcı",
            "WhatsApp’a gönderilecek videoları kısalt, kırp, eşit parçalara böl. Görüntü kalitesi düşürülmez; sıradaki videolar tek tek işlenir.",
            toolStatus, installBar, installButton));

        // Sıra + sürükle-bırak alanı
        var dashed = new Shapes.Rectangle { Stroke = Ui.Tertiary, StrokeThickness = 1.4, StrokeDashArray = new DoubleCollection { 4, 3 }, RadiusX = 8, RadiusY = 8 };
        var dropGlyph = Ui.Glyph("", 22, Ui.Secondary);
        dropGlyph.HorizontalAlignment = HorizontalAlignment.Center;
        var dropText = Ui.Text("Videoları buraya sürükle (birden çok olabilir)", 13, color: Ui.Secondary);
        dropText.HorizontalAlignment = HorizontalAlignment.Center;
        var choose = Ui.Button(Ui.IconLabel("", "Dosya seç…"), ChooseFiles, small: true);
        choose.HorizontalAlignment = HorizontalAlignment.Center;
        var dropContent = Ui.Column(6, dropGlyph, dropText, choose);
        dropContent.Margin = new Thickness(12, 14, 12, 14);
        dropContent.VerticalAlignment = VerticalAlignment.Center;
        var drop = new Grid { MinHeight = 100, Background = Brushes.Transparent };
        drop.Children.Add(dashed);
        drop.Children.Add(dropContent);
        removeButton = Ui.Button("Kaldır", RemoveSelected, small: true, tip: "Seçili videoyu sıradan çıkar (dosyaya dokunulmaz)");
        var queueBox = Ui.Column(4, queueTitle, Ui.Caption("Bir videoya tıklayınca aşağıda açılır. Hiç açmadığın videolara otomatik kurallar uygulanır.", wrap: true));
        Children.Add(SectionWith(queueBox, drop, queueList, Ui.Row(8, Ui.Button("+ Ekle…", ChooseFiles, small: true), removeButton)));

        // Önizleme + kırpma
        preview.Edited += () => { dirty = true; UpdateLabels(); };
        var previewHost = new Grid { HorizontalAlignment = HorizontalAlignment.Center };
        previewHost.Children.Add(preview);
        previewText.HorizontalAlignment = HorizontalAlignment.Center;
        previewText.VerticalAlignment = VerticalAlignment.Center;
        previewText.TextAlignment = TextAlignment.Center;
        previewText.Margin = new Thickness(12);
        previewHost.Children.Add(previewText);
        var previewFrame = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(0x1C, 0x1C, 0x1E)), CornerRadius = new CornerRadius(8), Padding = new Thickness(8),
            Child = previewHost, MinHeight = 120,
        };
        positionSlider.ValueChanged += (_, e) =>
        {
            if (syncing || info is null) return;
            position = e.NewValue;
            UpdateLabels();
            RequestFrame(position);
        };
        var startHere = Ui.Button("Başlangıç buradan", () => SetTrimStart(Math.Min(position, trimEnd - 0.5)), small: true);
        var endHere = Ui.Button("Bitiş burada", () => SetTrimEnd(Math.Max(position, trimStart + 0.5)), small: true);
        cropCheck = Ui.Check("Görüntüyü kırp", false, v =>
        {
            if (syncing) return;
            preview.CropEnabled = v;
            dirty = true;
            UpdateLabels();
        });
        var cropReset = Ui.Button("Kırpmayı sıfırla", () => { preview.SetRect(0, 0, 1, 1); dirty = true; UpdateLabels(); }, small: true);
        editorSection = SectionWith(Ui.Column(2, Ui.Text("Önizleme", 15, FontWeights.SemiBold), infoText),
            previewFrame,
            Labeled(positionLabel, 110, positionSlider),
            Ui.Row(8, startHere, endHere, Ui.Caption("Kareyi bul, sonra düğmeye bas; süre kendiliğinden ayarlanır.")),
            Ui.Row(10, cropCheck, cropReset),
            cropText, noteText, editorErrorText);
        Children.Add(editorSection);

        // Süreyi kısalt
        startSlider.ValueChanged += (_, e) => { if (!syncing && info is not null) SetTrimStart(e.NewValue); };
        endSlider.ValueChanged += (_, e) => { if (!syncing && info is not null) SetTrimEnd(e.NewValue); };
        trimSection = Section("Süreyi kısalt", null, Labeled(startLabel, 130, startSlider), Labeled(endLabel, 130, endSlider), rangeLabel);
        Children.Add(trimSection);

        // Bölme (Mac'teki gibi kalıcı değil)
        splitCheck = Ui.Check("Otomatik eşit parçalara böl", false, v => { if (!syncing) { SplitEnabled = v; UpdateLabels(); } });
        maxCombo = Ui.Combo(Enumerable.Range(1, 60).Select(i => i.ToString(System.Globalization.CultureInfo.InvariantCulture)), "5",
            v => { if (!syncing && int.TryParse(v, out var m)) { MaxPartMinutes = m; UpdateLabels(); } }, 70);
        Children.Add(Section("Böl", "Uzun videoyu en çok N dakikalık EŞİT parçalara ayırır (ör. 12 dk, en çok 5 dk → 3 × 4 dk).",
            splitCheck, Ui.Row(8, Ui.Caption("En çok"), maxCombo, Ui.Caption("dakika")), splitText));

        // Çıktı
        var outputChoose = Ui.Button("Seç…", ChooseOutput, small: true);
        outputReset = Ui.Button("Sıfırla", () => SetOutputDirectory(""), small: true, tip: "Videonun bulunduğu klasöre kaydet");
        var resourceNames = new[] { "Düşük", "Orta", "Yüksek" };
        var resource = Ui.Combo(resourceNames, resourceNames[(int)settings.Level], v =>
        {
            settings.Resource = v switch { "Düşük" => "low", "Orta" => "medium", _ => "high" };
            settings.Save();
            UpdateLabels();
        }, 130);
        var hardware = Ui.Check("Donanım kodlayıcı kullan (NVIDIA / Intel / AMD varsa)", settings.UseHardware, async v =>
        {
            settings.UseHardware = v;
            settings.Save();
            await CheckHardwareAsync();
        });
        Children.Add(Section("Çıktı", null,
            Ui.Row(8, Ui.Caption("Klasör:"), outputText, outputChoose, outputReset),
            Ui.Row(8, Ui.Caption("Kaynak kullanımı:"), resource),
            resourceHint,
            hardware, hardwareLabel,
            Ui.Caption("Kalite sabit ve yüksek: çözünürlüğe göre bit hızı (720p 5 · 1080p 10 · 1440p 16 · 4K 35 Mbps), H.264 + AAC, hızlı başlatma (+faststart). " +
                       "HDR videolar BT.709’a çevrilir (WhatsApp’ta soluk görünmesin). Çıktı adı: video_kirpildi.mp4 (varsa _2, _part1…).", wrap: true)));

        // İşle
        processButton = Ui.Button("İşle ve kaydet", () => _ = ProcessAsync(), primary: true);
        cancelButton = Ui.Button(Ui.IconLabel("", "Durdur"), Batch.Cancel, tint: Ui.Red);
        showButton = Ui.Button(Ui.IconLabel("", "Klasörde göster"), () => OpenFolder(Batch.LastOutputDirectory, LastOutput()), small: true);
        Children.Add(Section("Dışa aktar", null,
            Ui.Row(10, processButton, cancelButton),
            progressBar, progressText, errorText, itemMessage,
            Ui.Row(10, doneText, showButton)));

        if (settings.UseHardware) _ = CheckHardwareAsync();
        Refresh();
    }

    static Slider NewSlider() => new() { Minimum = 0, Maximum = 1, SmallChange = 0.1, LargeChange = 1, VerticalAlignment = VerticalAlignment.Center };

    static DockPanel Labeled(FrameworkElement label, double width, UIElement content)
    {
        label.Width = width;
        label.VerticalAlignment = VerticalAlignment.Center;
        var row = new DockPanel();
        DockPanel.SetDock(label, Dock.Left);
        row.Children.Add(label);
        row.Children.Add(content);
        return row;
    }

    /// <summary>Ana penceredeki bölüm kutusunun aynısı.</summary>
    static Border Section(string title, string? subtitle, params UIElement[] children)
    {
        var head = Ui.Column(4, Ui.Text(title, 15, FontWeights.SemiBold));
        if (subtitle is not null) head.Children.Add(Ui.Caption(subtitle, wrap: true));
        return SectionWith(head, children);
    }

    static Border SectionWith(UIElement head, params UIElement[] children)
    {
        var column = Ui.Column(0, head);
        foreach (var child in children) Ui.Add(column, child, 10);
        var box = Ui.Box(column, Ui.Layer, 10, new Thickness(16, 12, 16, 14));
        box.Margin = new Thickness(0, 0, 0, 12);
        return box;
    }

    // ---------- ffmpeg ----------

    /// <summary>ffmpeg kurulu değilse indirir (ilk kullanım). Aynı anda tek indirme; hata olursa tekrar denenebilir.</summary>
    public Task<bool> EnsureToolsAsync()
    {
        if (VideoTools.IsInstalled) return Task.FromResult(true);
        if (installTask is null || installTask.IsCompleted) installTask = InstallToolsAsync();
        return installTask;
    }

    async Task<bool> InstallToolsAsync()
    {
        installing = true;
        installError = null;
        installText = "ffmpeg indiriliyor…";
        installFraction = 0;
        Refresh();
        var progress = new Progress<(string Text, double Fraction)>(p =>
        {
            installText = p.Text;
            installFraction = p.Fraction;
            RefreshInstall();
        });
        try
        {
            await VideoTools.InstallAsync(progress, CancellationToken.None);
            installing = false;
            if (selected is not null && info is null) LoadEditor(selected);
            if (settings.UseHardware) _ = CheckHardwareAsync();
            return true;
        }
        catch (Exception e)
        {
            installError = e switch
            {
                VideoException or InvalidDataException => e.Message,
                HttpRequestException => "ffmpeg indirilemedi: GitHub’a ulaşılamadı. İnternet bağlantını kontrol edip tekrar dene.",
                TaskCanceledException => "ffmpeg indirmesi çok uzun sürdü ve durduruldu. Tekrar dene.",
                _ => "ffmpeg kurulamadı: " + e.Message,
            };
            Log.Write("ffmpeg kurulumu: " + e.GetType().Name + " " + e.Message);
            return false;
        }
        finally
        {
            installing = false;
            Refresh();
        }
    }

    async Task CheckHardwareAsync()
    {
        if (!settings.UseHardware) { hardwareText = null; UpdateLabels(); return; }
        if (!VideoTools.IsInstalled) { hardwareText = "ffmpeg kurulunca bu bilgisayardaki kodlayıcı denenecek."; UpdateLabels(); return; }
        hardwareText = "Donanım kodlayıcı deneniyor…";
        UpdateLabels();
        try
        {
            var found = await VideoAnalysis.DetectHardwareEncoderAsync(CancellationToken.None);
            hardwareText = found is null
                ? "Bu bilgisayarda kullanılabilir donanım kodlayıcı bulunamadı; libx264 kullanılır (kalite aynı)."
                : $"Bulunan: {found} — aynı bit hızıyla, daha hızlı. Çalışmazsa kendiliğinden libx264’e geçilir.";
        }
        catch (Exception e) { hardwareText = "Donanım kodlayıcı denenemedi: " + e.Message; }
        UpdateLabels();
    }

    // ---------- Sıra ----------

    /// <summary>Videoları sıraya ekler (tekrarları ve video olmayanları eler; klasör bırakılırsa içindeki videolar).</summary>
    public int AddFiles(IEnumerable<string> paths)
    {
        var list = paths.ToList();
        var videos = list.SelectMany(p => Directory.Exists(p) ? Directory.EnumerateFiles(p) : new[] { p })
            .Where(p => File.Exists(p) && VideoRules.Extensions.Contains(Path.GetExtension(p))).ToList();
        if (videos.Count == 0)
        {
            Batch.LastError = list.Count > 0 ? "Eklenen dosyalar video değil." : null;
            Refresh();
            return 0;
        }
        var added = 0;
        foreach (var path in videos)
        {
            var full = Path.GetFullPath(path);
            if (Batch.Items.Any(i => string.Equals(i.Source, full, StringComparison.OrdinalIgnoreCase))) continue;
            Batch.Items.Add(new VideoItem(full));
            added++;
        }
        if (Batch.LastError == "Eklenen dosyalar video değil.") Batch.LastError = null;
        if (selected is null && Batch.Items.Count > 0) Select(Batch.Items[0]);
        _ = EnsureToolsAsync();
        Refresh();
        return added;
    }

    void ChooseFiles()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Video seç", Multiselect = true,
            Filter = "Videolar|*.mp4;*.mov;*.m4v;*.avi;*.mkv;*.webm;*.ts;*.mts;*.3gp|Tüm dosyalar|*.*",
        };
        var owner = Window.GetWindow(this);
        if ((owner is null ? dialog.ShowDialog() : dialog.ShowDialog(owner)) == true) AddFiles(dialog.FileNames);
    }

    void ChooseOutput()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Çıktı klasörünü seç" };
        if (settings.OutputDirectory.Length > 0 && Directory.Exists(settings.OutputDirectory)) dialog.InitialDirectory = settings.OutputDirectory;
        var owner = Window.GetWindow(this);
        if ((owner is null ? dialog.ShowDialog() : dialog.ShowDialog(owner)) == true) SetOutputDirectory(dialog.FolderName);
    }

    /// <summary>Kullanıcı klasör seçince (ya da sıfırlayınca) kalıcı olur; boş = videonun yanındaki klasör.</summary>
    public void SetOutputDirectory(string directory)
    {
        settings.OutputDirectory = directory;
        settings.Save();
        UpdateLabels();
    }

    public void Select(VideoItem item)
    {
        if (item == selected) return;
        SaveEditorSettings();
        selected = item;
        LoadEditor(item);
        Refresh();
    }

    void RemoveSelected()
    {
        if (selected is null || Batch.Busy) return;
        var index = Batch.Items.IndexOf(selected);
        Batch.Items.Remove(selected);
        selected = null;
        dirty = false;
        CancelEditorWork();
        info = null;
        autoNote = editorError = null;
        preview.Image.Source = null;
        if (Batch.Items.Count > 0) Select(Batch.Items[Math.Clamp(index, 0, Batch.Items.Count - 1)]);
        Refresh();
    }

    /// <summary>
    /// Düzenleyicideki değerleri seçili öğeye yazar — YALNIZ kullanıcı gerçekten bir şey değiştirdiyse. Aksi hâlde öğe
    /// "otomatik" kalır ve işlemde otomatik kurallar uygulanır (videoya sadece bakmak kuralları bozmaz).
    /// </summary>
    public void SaveEditorSettings()
    {
        if (!dirty || selected is null || info is null) return;
        var s = new VideoItemSettings(trimStart, trimEnd, preview.CropEnabled, preview.X, preview.Y, preview.W, preview.H);
        if (selected.Settings == s) return;
        selected.Settings = s;
        if (selected.Status == VideoStatus.Done) selected.Status = VideoStatus.Waiting;
    }

    void CancelEditorWork()
    {
        generation++;
        analysisCts?.Cancel();
        frameCts?.Cancel();
    }

    /// <summary>
    /// Videoyu düzenleyicide açar. Elle ayarlanmışsa o ayarlar geri gelir ve otomatik algılama ÇALIŞMAZ; değilse
    /// düz/siyah giriş algılanır ve (kullanıcı bu arada dokunmadıysa) başlangıç otomatik ileri alınır.
    /// </summary>
    async void LoadEditor(VideoItem item)
    {
        CancelEditorWork();
        var gen = generation;
        var cts = analysisCts = new CancellationTokenSource();
        dirty = false;
        info = null;
        autoNote = editorError = null;
        preview.Image.Source = null;
        preview.CropEnabled = false;
        Analyzing = VideoTools.IsInstalled;
        Refresh();
        if (!VideoTools.IsInstalled) return;
        try
        {
            var vi = await VideoAnalysis.ProbeAsync(item.Source, cts.Token);
            if (gen != generation) return;
            info = vi;
            SizePreview();
            if (item.Settings is { } s)
            {
                trimStart = Math.Min(Math.Max(0, s.TrimStart), vi.Duration);
                trimEnd = Math.Min(Math.Max(trimStart + 0.1, s.TrimEnd), vi.Duration);
                preview.SetRect(s.CropX, s.CropY, s.CropW, s.CropH);
                preview.CropEnabled = s.CropEnabled;
                position = trimStart;
                SyncControls();
                RequestFrame(trimStart);
                return;
            }
            trimStart = 0;
            trimEnd = vi.Duration;
            position = 0;
            preview.SetRect(0, 0, 1, 1);
            preview.CropEnabled = false;
            SyncControls();
            RequestFrame(0);
            var flat = await VideoAnalysis.DetectLeadingFlatAsync(item.Source, vi.Duration, cts.Token);
            if (gen != generation || dirty) return;
            var start = VideoRules.AutoTrimStart(vi.Duration, flat);
            if (start > trimStart && start <= trimEnd - 0.5)
            {
                trimStart = start;
                position = start;
                autoNote = $"WhatsApp kapağı düzgün çıksın diye videonun ilk {start:0.0} sn’si otomatik atlandı — istersen Başlangıç kaydıracından geri alabilirsin.";
                SyncControls();
                RequestFrame(start);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            if (gen == generation)
            {
                info = null;
                editorError = e is VideoException ? e.Message : "Video açılamadı: " + e.Message;
            }
        }
        finally
        {
            if (gen == generation)
            {
                Analyzing = false;
                Refresh();
            }
        }
    }

    void SizePreview()
    {
        if (info is null) { preview.SetSize(480, 270); return; }
        const double maxWidth = 560, maxHeight = 360;
        var scale = Math.Min(maxWidth / info.Width, maxHeight / info.Height);
        preview.SetSize(Math.Max(60, Math.Round(info.Width * scale)), Math.Max(60, Math.Round(info.Height * scale)));
    }

    /// <summary>İstenen saniyenin karesi (son istek kazanır; öncekinin ffmpeg'i durdurulur).</summary>
    async void RequestFrame(double seconds)
    {
        if (info is not { } vi || selected is not { } item) return;
        frameCts?.Cancel();
        var cts = frameCts = new CancellationTokenSource();
        var gen = generation;
        try
        {
            await Task.Delay(80, cts.Token);
            var bytes = await VideoAnalysis.GrabFrameAsync(item.Source, seconds, vi, 720, cts.Token);
            if (cts.IsCancellationRequested || gen != generation) return;
            if (Decode(bytes) is { } image)
            {
                preview.Image.Source = image;
                FramesShown++;
            }
            UpdateLabels();
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { Log.Write("video önizleme: " + e.GetType().Name + " " + e.Message); }
    }

    static BitmapSource? Decode(byte[] bytes)
    {
        if (bytes.Length < 54) return null;
        try
        {
            using var stream = new MemoryStream(bytes);
            var frame = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            frame.Freeze();
            return frame;
        }
        catch { return null; }
    }

    void SetTrimStart(double value)
    {
        if (info is null) return;
        trimStart = Math.Max(0, Math.Min(value, trimEnd - 0.1));
        dirty = true;
        position = trimStart;
        SyncControls();
        RequestFrame(trimStart);
    }

    void SetTrimEnd(double value)
    {
        if (info is null) return;
        trimEnd = Math.Min(info.Duration, Math.Max(value, trimStart + 0.1));
        dirty = true;
        position = trimEnd;
        SyncControls();
        RequestFrame(trimEnd);
    }

    /// <summary>Kullanıcının kırpma kutusunu açıp sürüklemesiyle aynı (sınama da bunu kullanır).</summary>
    public void SetCrop(bool enabled, double x, double y, double w, double h)
    {
        preview.SetRect(x, y, w, h);
        preview.CropEnabled = enabled;
        dirty = true;
        SyncControls();
    }

    /// <summary>Kullanıcının "eşit parçalara böl" seçmesiyle aynı.</summary>
    public void SetSplit(bool enabled, double maxMinutes)
    {
        SplitEnabled = enabled;
        MaxPartMinutes = maxMinutes;
        SyncControls();
    }

    // ---------- İşle ----------

    public async Task ProcessAsync()
    {
        if (Batch.Busy || Batch.Items.Count == 0) return;
        SaveEditorSettings();
        frameCts?.Cancel();
        if (!await EnsureToolsAsync())
        {
            Batch.LastError = installError ?? "ffmpeg kurulamadı.";
            Refresh();
            return;
        }
        string? encoder = null;
        if (settings.UseHardware)
        {
            try { encoder = await VideoAnalysis.DetectHardwareEncoderAsync(CancellationToken.None); }
            catch (Exception e) { Log.Write("donanım kodlayıcı: " + e.Message); }
        }
        var options = new VideoBatchOptions(settings.OutputDirectory, SplitEnabled ? MaxPartMinutes * 60 : (double?)null, settings.Level, encoder);
        await Batch.RunAsync(options);
        // Her video için ayrı pencere açmak yerine bitince çıktı klasörü BİR kez.
        if (!Batch.LastRunCancelled && OpenFolderWhenDone && Batch.DoneCount > 0) OpenFolder(Batch.LastOutputDirectory, LastOutput());
    }

    string? LastOutput() => Batch.Items.LastOrDefault(i => i.Status == VideoStatus.Done && i.Outputs.Count > 0)?.Outputs[0];

    static void OpenFolder(string? directory, string? file)
    {
        try
        {
            if (file is not null && File.Exists(file)) Process.Start("explorer.exe", $"/select,\"{file}\"");
            else if (directory is not null && Directory.Exists(directory)) Process.Start("explorer.exe", $"\"{directory}\"");
        }
        catch (Exception e) { Log.Write("klasör açılamadı: " + e.Message); }
    }

    // ---------- Görünüm ----------

    void SyncControls()
    {
        syncing = true;
        try
        {
            var duration = Math.Max(0.1, info?.Duration ?? 1);
            foreach (var slider in new[] { positionSlider, startSlider, endSlider }) slider.Maximum = duration;
            positionSlider.Value = Math.Clamp(position, 0, duration);
            startSlider.Value = Math.Clamp(trimStart, 0, duration);
            endSlider.Value = Math.Clamp(trimEnd, 0, duration);
            cropCheck.IsChecked = preview.CropEnabled;
            splitCheck.IsChecked = SplitEnabled;
            var minutes = ((int)Math.Round(MaxPartMinutes)).ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (maxCombo.Items.Contains(minutes)) maxCombo.SelectedItem = minutes;
        }
        finally { syncing = false; }
        UpdateLabels();
    }

    void RefreshInstall()
    {
        var ready = VideoTools.IsInstalled;
        if (installing)
        {
            toolStatus.Text = installText;
            toolStatus.Foreground = Ui.Secondary;
        }
        else if (installError is not null)
        {
            toolStatus.Text = installError;
            toolStatus.Foreground = Ui.Red;
        }
        else if (ready)
        {
            var name = VideoTools.InstalledName;
            toolStatus.Text = "ffmpeg hazır" + (name.Length > 0 ? $" · {name.Replace(".zip", "")}" : "") + " · " + VideoTools.Folder;
            toolStatus.Foreground = Ui.Secondary;
        }
        else
        {
            toolStatus.Text = "Video işlemek için ffmpeg gerekir. İlk kullanımda bir kez GitHub’dan indirilir (~90 MB), SHA-256 ile doğrulanır ve " +
                              "%LOCALAPPDATA%\\Gozcu\\Araclar\\ffmpeg altına açılır. Video eklediğinde kendiliğinden başlar.";
            toolStatus.Foreground = Ui.Secondary;
        }
        installBar.Visibility = installing ? Visibility.Visible : Visibility.Collapsed;
        installBar.Value = installFraction;
        installButton.Visibility = !ready && !installing ? Visibility.Visible : Visibility.Collapsed;
        if (installError is not null) installButton.Content = Ui.IconLabel("", "Tekrar dene");
    }

    public void Refresh()
    {
        RefreshInstall();
        RebuildQueue();
        var hasSelection = selected is not null;
        editorSection.Visibility = trimSection.Visibility = hasSelection ? Visibility.Visible : Visibility.Collapsed;
        removeButton.IsEnabled = hasSelection && !Batch.Busy;
        processButton.Content = Batch.Busy ? "İşleniyor…" : Batch.Items.Count > 1 ? $"{Batch.Items.Count} videoyu sırayla işle" : "İşle ve kaydet";
        processButton.IsEnabled = !Batch.Busy && Batch.Items.Count > 0 && !installing;
        cancelButton.Visibility = Batch.Busy ? Visibility.Visible : Visibility.Collapsed;
        progressBar.Visibility = Batch.Busy ? Visibility.Visible : Visibility.Collapsed;
        progressBar.Value = Batch.Fraction;
        progressText.Text = Batch.Busy ? Batch.Progress : "";
        progressText.Visibility = Batch.Busy ? Visibility.Visible : Visibility.Collapsed;
        errorText.Text = Batch.LastError ?? "";
        errorText.Visibility = Batch.LastError is null ? Visibility.Collapsed : Visibility.Visible;
        var message = selected switch
        {
            { Status: VideoStatus.Failed, Error: { } error } => (error, Ui.Red),
            { Warning: { } warning } => (warning, Ui.Orange),
            _ => ((string?)null, Ui.Secondary),
        };
        itemMessage.Text = message.Item1 ?? "";
        itemMessage.Foreground = message.Item2;
        itemMessage.Visibility = message.Item1 is null ? Visibility.Collapsed : Visibility.Visible;
        var done = !Batch.Busy && Batch.DoneCount > 0;
        doneText.Text = done ? $"Tamamlandı: {Batch.DoneCount} video" + (Batch.FailedCount > 0 ? $" ({Batch.FailedCount} hata)" : "") : "";
        doneText.Visibility = done ? Visibility.Visible : Visibility.Collapsed;
        showButton.Visibility = done && Batch.LastOutputDirectory is not null ? Visibility.Visible : Visibility.Collapsed;
        UpdateLabels();
    }

    void RebuildQueue()
    {
        queueTitle.Text = Batch.Items.Count == 0 ? "Sıra"
            : $"Sıra ({Batch.Items.Count})" + (Batch.DoneCount + Batch.FailedCount > 0 ? $"  ·  ✓ {Batch.DoneCount}  ·  ⛔ {Batch.FailedCount}" : "");
        queueList.Children.Clear();
        for (var i = 0; i < Batch.Items.Count; i++) Ui.Add(queueList, QueueRow(Batch.Items[i], i), 0);
        queueList.Visibility = Batch.Items.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    UIElement QueueRow(VideoItem item, int index)
    {
        var (glyph, text, color) = item.Status switch
        {
            VideoStatus.Processing => ("", "İşleniyor…", Ui.Purple),
            VideoStatus.Done => ("", item.Outputs.Count > 1 ? $"Bitti · {item.Outputs.Count} parça" : "Bitti", Ui.Green),
            VideoStatus.Failed => ("", "Hata", Ui.Red),
            _ => ("", item.Settings is null ? "Sırada · otomatik" : "Sırada · elle ayarlı", Ui.Secondary),
        };
        var on = item == selected;
        var icon = Ui.Glyph(glyph, 13, color);
        icon.Margin = new Thickness(0, 0, 8, 0);
        var status = Ui.Text(text, 12, color: color);
        status.Margin = new Thickness(10, 0, 0, 0);
        status.VerticalAlignment = VerticalAlignment.Center;
        var name = Ui.Text($"{index + 1}. {item.Name}", 13, on ? FontWeights.SemiBold : FontWeights.Normal);
        name.VerticalAlignment = VerticalAlignment.Center;
        var dock = new DockPanel();
        DockPanel.SetDock(icon, Dock.Left);
        DockPanel.SetDock(status, Dock.Right);
        dock.Children.Add(icon);
        dock.Children.Add(status);
        dock.Children.Add(name);
        var row = new Button
        {
            Content = dock, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(0, 0, 0, 2), BorderThickness = new Thickness(0),
            Background = on ? Ui.PurpleWash : Brushes.Transparent, ToolTip = item.Error ?? item.Source,
        };
        row.Click += (_, _) => Select(item);
        return row;
    }

    void UpdateLabels()
    {
        if (info is { } vi)
        {
            var size = vi.IsHdr ? (vi.NeedsToneMap ? " · HDR → BT.709’a çevrilecek" : " · 10-bit / geniş renk → BT.709") : "";
            infoText.Text = $"Süre: {VideoRules.Time(vi.Duration)}  ·  {vi.Width}×{vi.Height}  ·  {vi.Codec.ToUpperInvariant()}{size}";
            previewText.Text = preview.Image.Source is null ? "Önizleme hazırlanıyor…" : "";
            var crop = preview.CropEnabled ? VideoRules.PixelCrop(preview.X, preview.Y, preview.W, preview.H, vi.Width, vi.Height) : null;
            var w = crop?.Width ?? vi.Width;
            var h = crop?.Height ?? vi.Height;
            cropText.Text = (preview.CropEnabled ? "Kutunun kenarlarını ya da içini sürükle (alt yazı bandı için alt kenarı yukarı çek). " : "")
                + $"Çıktı: {w}×{h} · {VideoRules.BitrateKbps(w, h) / 1000} Mbps";
        }
        else
        {
            infoText.Text = selected is null ? "" : Analyzing ? "Video okunuyor…" : "";
            previewText.Text = editorError is not null ? "" : selected is null ? ""
                : !VideoTools.IsInstalled ? "ffmpeg hazır olunca önizleme açılır."
                : "Önizleme hazırlanıyor…";
            cropText.Text = "";
        }
        previewText.Visibility = previewText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        positionLabel.Text = $"Konum {VideoRules.Time(position)}";
        startLabel.Text = $"Başlangıç: {VideoRules.Time(trimStart)}";
        endLabel.Text = $"Bitiş: {VideoRules.Time(trimEnd)}";
        var selection = Math.Max(0, trimEnd - trimStart);
        rangeLabel.Text = $"Seçili aralık: {VideoRules.Time(selection)}";
        noteText.Text = autoNote ?? "";
        noteText.Visibility = autoNote is null ? Visibility.Collapsed : Visibility.Visible;
        editorErrorText.Text = editorError ?? "";
        editorErrorText.Visibility = editorError is null ? Visibility.Collapsed : Visibility.Visible;
        if (SplitEnabled && info is not null && selection > 0)
        {
            var parts = VideoRules.EqualSplits(trimStart, trimEnd, MaxPartMinutes * 60).Count;
            splitText.Text = parts > 1 ? $"{VideoRules.Time(selection)} süre → {parts} eşit parça ({VideoRules.Time(selection / parts)}’er)" : $"{VideoRules.Time(selection)} süre → bölünmez (tek parça)";
        }
        else splitText.Text = SplitEnabled ? "Her video kendi süresine göre eşit parçalara bölünür." : "Kapalı: her video tek dosya.";
        outputText.Text = settings.OutputDirectory.Length > 0 ? settings.OutputDirectory : "Videonun bulunduğu klasör";
        outputReset.Visibility = settings.OutputDirectory.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        resourceHint.Text = settings.Level switch
        {
            VideoResourceLevel.Low => "Düşük: bilgisayarı yormaz (en düşük öncelik, 2 çekirdek); işlem daha uzun sürer.",
            VideoResourceLevel.Medium => "Orta: dengeli — bilgisayarı kullanmaya devam edebilirsin.",
            _ => "Yüksek: en hızlı; işlem sırasında bilgisayar yoğun çalışır.",
        };
        hardwareLabel.Text = settings.UseHardware ? hardwareText ?? "" : "Kapalı: libx264 (en uyumlu). Açarsan aynı bit hızıyla ekran kartı kullanılır.";
    }
}

/// <summary>
/// Önizleme karesi + kırpma kutusu (normalize 0…1 koordinatlar). Kutunun içi sürüklenince taşınır, kenar ve köşeleri
/// sürüklenince boyutlanır; kutu dışı karartılır.
/// </summary>
sealed class CropPreview : Grid
{
    public readonly Image Image = new() { Stretch = Stretch.Fill };
    readonly Canvas canvas = new() { Background = Brushes.Transparent, ClipToBounds = true };
    readonly Shapes.Path mask = new() { IsHitTestVisible = false };
    readonly Border box = new() { BorderThickness = new Thickness(2), IsHitTestVisible = false };
    readonly Shapes.Rectangle[] handles = new Shapes.Rectangle[4];
    static readonly Brush Accent = Frozen(new SolidColorBrush(Color.FromRgb(0xFF, 0xD6, 0x0A)));
    static readonly Brush Shade = Frozen(new SolidColorBrush(Color.FromArgb(0x8C, 0, 0, 0)));
    bool cropEnabled;
    [Flags] enum Mode { None = 0, Left = 1, Top = 2, Right = 4, Bottom = 8, Move = 16 }
    Mode mode;
    Point dragStart;
    (double X, double Y, double W, double H) origin;

    public double X { get; private set; }
    public double Y { get; private set; }
    public double W { get; private set; } = 1;
    public double H { get; private set; } = 1;
    /// <summary>Kullanıcı kutuyu sürükledi.</summary>
    public event Action? Edited;

    public bool CropEnabled
    {
        get => cropEnabled;
        set { cropEnabled = value; Draw(); }
    }

    static Brush Frozen(SolidColorBrush brush) { brush.Freeze(); return brush; }

    public CropPreview()
    {
        mask.Fill = Shade;
        box.BorderBrush = Accent;
        Children.Add(Image);
        canvas.Children.Add(mask);
        canvas.Children.Add(box);
        for (var i = 0; i < handles.Length; i++)
        {
            handles[i] = new Shapes.Rectangle { Width = 10, Height = 10, Fill = Accent, IsHitTestVisible = false };
            canvas.Children.Add(handles[i]);
        }
        Children.Add(canvas);
        canvas.MouseLeftButtonDown += OnDown;
        canvas.MouseMove += OnMove;
        canvas.MouseLeftButtonUp += (_, _) => { if (canvas.IsMouseCaptured) canvas.ReleaseMouseCapture(); mode = Mode.None; };
        canvas.LostMouseCapture += (_, _) => mode = Mode.None;
        SetSize(480, 270);
    }

    public void SetSize(double width, double height)
    {
        Width = width;
        Height = height;
        Draw();
    }

    public void SetRect(double x, double y, double w, double h)
    {
        W = Clamp(w, 0.05, 1);
        H = Clamp(h, 0.05, 1);
        X = Clamp(x, 0, 1 - W);
        Y = Clamp(y, 0, 1 - H);
        Draw();
    }

    static double Clamp(double v, double lo, double hi) => Math.Max(lo, Math.Min(hi, v));

    Rect Pixels => new(X * Width, Y * Height, W * Width, H * Height);

    void Draw()
    {
        canvas.Visibility = cropEnabled ? Visibility.Visible : Visibility.Collapsed;
        if (double.IsNaN(Width) || double.IsNaN(Height)) return;
        var r = Pixels;
        mask.Data = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new Rect(0, 0, Width, Height)), new RectangleGeometry(r));
        Canvas.SetLeft(box, r.X);
        Canvas.SetTop(box, r.Y);
        box.Width = r.Width;
        box.Height = r.Height;
        var corners = new[] { r.TopLeft, r.TopRight, r.BottomLeft, r.BottomRight };
        for (var i = 0; i < handles.Length; i++)
        {
            Canvas.SetLeft(handles[i], corners[i].X - 5);
            Canvas.SetTop(handles[i], corners[i].Y - 5);
        }
    }

    Mode HitTest(Point p)
    {
        var r = Pixels;
        const double t = 9;
        var withinY = p.Y >= r.Top - t && p.Y <= r.Bottom + t;
        var withinX = p.X >= r.Left - t && p.X <= r.Right + t;
        var m = Mode.None;
        if (withinY && Math.Abs(p.X - r.Right) <= t) m |= Mode.Right;
        else if (withinY && Math.Abs(p.X - r.Left) <= t) m |= Mode.Left;
        if (withinX && Math.Abs(p.Y - r.Bottom) <= t) m |= Mode.Bottom;
        else if (withinX && Math.Abs(p.Y - r.Top) <= t) m |= Mode.Top;
        if (m == Mode.None && r.Contains(p)) m = Mode.Move;
        return m;
    }

    static Cursor CursorFor(Mode m)
    {
        if (m == Mode.Move) return Cursors.SizeAll;
        var horizontal = (m & (Mode.Left | Mode.Right)) != 0;
        var vertical = (m & (Mode.Top | Mode.Bottom)) != 0;
        if (horizontal && vertical) return ((m & Mode.Left) != 0) == ((m & Mode.Top) != 0) ? Cursors.SizeNWSE : Cursors.SizeNESW;
        if (horizontal) return Cursors.SizeWE;
        if (vertical) return Cursors.SizeNS;
        return Cursors.Arrow;
    }

    void OnDown(object sender, MouseButtonEventArgs e)
    {
        if (!cropEnabled) return;
        var p = e.GetPosition(canvas);
        mode = HitTest(p);
        if (mode == Mode.None) return;
        dragStart = p;
        origin = (X, Y, W, H);
        canvas.CaptureMouse();
        e.Handled = true;
    }

    void OnMove(object sender, MouseEventArgs e)
    {
        var p = e.GetPosition(canvas);
        if (mode == Mode.None || !canvas.IsMouseCaptured)
        {
            canvas.Cursor = CursorFor(HitTest(p));
            return;
        }
        var dx = (p.X - dragStart.X) / Width;
        var dy = (p.Y - dragStart.Y) / Height;
        const double min = 0.05;
        var (sx, sy, sw, sh) = origin;
        if (mode == Mode.Move)
        {
            X = Clamp(sx + dx, 0, 1 - sw);
            Y = Clamp(sy + dy, 0, 1 - sh);
        }
        else
        {
            double left = sx, top = sy, right = sx + sw, bottom = sy + sh;
            if ((mode & Mode.Left) != 0) left = Clamp(sx + dx, 0, right - min);
            if ((mode & Mode.Right) != 0) right = Clamp(sx + sw + dx, left + min, 1);
            if ((mode & Mode.Top) != 0) top = Clamp(sy + dy, 0, bottom - min);
            if ((mode & Mode.Bottom) != 0) bottom = Clamp(sy + sh + dy, top + min, 1);
            X = left;
            Y = top;
            W = right - left;
            H = bottom - top;
        }
        Draw();
        Edited?.Invoke();
    }
}
