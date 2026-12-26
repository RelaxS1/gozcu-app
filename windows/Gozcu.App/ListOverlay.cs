using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Gozcu.Core;

namespace Gozcu.App;

/// <summary>
/// Sohbet listesinin üstüne çizilen, tıklamayı GEÇİREN işaret katmanı (Mac'teki PaydaListOverlay karşılığı): her satırın
/// solunda renkli şerit, numara ile saat arasında durum etiketi ("Müşteri · 3", "Yeni", "Boş yapıyor", "ENGELLE",
/// "DOLANDIRICI") ve bugün yazışılıp Payda'ya girilmediyse mor ✎. Yalnız sohbet uygulaması öndeyken görünür.
/// </summary>
public sealed class ListOverlay : Window
{
    public static readonly Brush Green = Freeze(Color.FromRgb(0x30, 0xD1, 0x58));
    public static readonly Brush Orange = Freeze(Color.FromRgb(0xFF, 0x9F, 0x0A));
    public static readonly Brush Red = Freeze(Color.FromRgb(0xFF, 0x45, 0x3A));
    public static readonly Brush Blue = Freeze(Color.FromRgb(0x0A, 0x84, 0xFF));
    public static readonly Brush Purple = Freeze(Color.FromRgb(0xBF, 0x5A, 0xF2));

    readonly PaydaService service;
    readonly Func<bool> enabled;
    readonly Canvas canvas = new() { IsHitTestVisible = false };
    Thread? reader;
    volatile bool stopping, canRead;
    IntPtr chatHwnd;
    (Rect Window, List<ChatListRow> Rows)? last;
    Rect? drawnWindow;
    double drawnScale;
    RenderedBadge[] drawn = [];
    readonly record struct RenderedBadge(Rect Frame, double? TitleRight, ListStatusKind Kind, string Label, bool NeedsEntry);

    /// <summary>Son çizilen işaret sayısı (sınama).</summary>
    public int BadgeCount { get; private set; }

    static Brush Freeze(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    public ListOverlay(PaydaService service, Func<bool> enabled)
    {
        this.service = service;
        this.enabled = enabled;
        Title = "Gözcü — liste işaretleri";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        IsHitTestVisible = false;
        // NETLİK: etiket yazıları piksel ızgarasına oturur (bulanık değil).
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        TextOptions.SetTextRenderingMode(this, TextRenderingMode.Grayscale);
        Content = canvas;
        service.Changed += UpdateAvailability;
        service.ListChanged += () => Dispatcher.BeginInvoke(() =>
        {
            var foreground = Native.GetForegroundWindow();
            if (canRead && last is { } l && chatHwnd != IntPtr.Zero
                && (foreground == chatHwnd || Native.ProcessId(foreground) == (uint)Environment.ProcessId))
                Apply(chatHwnd, l);
        });
        UpdateAvailability();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Native.MakeClickThrough(new WindowInteropHelper(this).Handle);
    }

    public void UpdateAvailability()
    {
        var next = enabled() && service.IsReady;
        if (next == canRead) return;
        canRead = next;
        if (!next) Clear();
        ChatSignals.WakeList();
    }

    /// <summary>Arka planda (MTA) olayla uyanır; değişiklik yokken seyrek kontrol eder.</summary>
    public void Start()
    {
        if (reader is not null) return;
        var own = (uint)Environment.ProcessId;
        reader = new Thread(() =>
        {
            (Rect Window, List<ChatListRow> Rows)? prior = null;
            var priorWindow = IntPtr.Zero;
            var priorRevision = -1;
            long lastRead = 0;
            while (!stopping)
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                var active = false;
                var unchanged = false;
                var hwnd = Native.GetForegroundWindow();
                var revision = ChatSignals.ListRevision;
                var isOwnWindow = hwnd != IntPtr.Zero && Native.ProcessId(hwnd) == own;
                // 3.4.4: kullanıcı dokunmuyorsa ve olay yoksa liste en çok 10 sn'de bir okunur (bkz. ChatReadCadence).
                var quiet = canRead && hwnd != IntPtr.Zero && priorWindow == hwnd && priorRevision == revision
                    && !ChatReadCadence.ListNeedsRead(false, (long)Native.IdleTime().TotalMilliseconds, Environment.TickCount64 - lastRead);
                if (quiet)
                {
                    active = true;
                    unchanged = true;
                }
                else if (canRead && hwnd != IntPtr.Zero && !isOwnWindow)
                {
                    lastRead = Environment.TickCount64;
                    try
                    {
                        active = ChatReader.ChatApp(hwnd) is not null;
                        var rows = active ? ChatReader.ListRows(hwnd) : null;
                        unchanged = priorWindow == hwnd && priorRevision == revision && SameRows(prior, rows);
                        prior = rows;
                        priorWindow = hwnd;
                        priorRevision = revision;
                        Dispatcher.BeginInvoke(() =>
                        {
                            if (stopping || !canRead || revision != ChatSignals.ListRevision || hwnd != Native.GetForegroundWindow()) return;
                            if (rows is { } result) Apply(hwnd, result);
                            else if (last is not null) Clear();
                        });
                    }
                    catch (Exception e)
                    {
                        Log.Write("liste okuma: " + e.GetType().Name);
                        Dispatcher.BeginInvoke(() =>
                        {
                            if (!stopping && revision == ChatSignals.ListRevision && hwnd == Native.GetForegroundWindow() && last is not null)
                                Clear();
                        });
                    }
                }
                else
                {
                    prior = null;
                    priorWindow = IntPtr.Zero;
                    priorRevision = -1;
                }
                ChatSignals.List.WaitOne(ChatReadCadence.NextDelay(active, unchanged, watch.ElapsedMilliseconds, 350, 850));
            }
        }) { IsBackground = true, Name = "Gözcü liste işaretleri" };
        reader.SetApartmentState(ApartmentState.MTA);
        reader.Start();
    }

    static bool SameRows((Rect Window, List<ChatListRow> Rows)? old, (Rect Window, List<ChatListRow> Rows)? next)
        => old is { } a && next is { } b ? a.Window == b.Window && a.Rows.SequenceEqual(b.Rows) : old is null && next is null;

    public void Stop()
    {
        stopping = true;
        service.Changed -= UpdateAvailability;
        ChatSignals.WakeList();
        Clear();
    }

    public void Clear()
    {
        last = null;
        chatHwnd = IntPtr.Zero;
        drawn = [];
        drawnWindow = null;
        BadgeCount = 0;
        canvas.Children.Clear();
        if (IsVisible) Hide();
    }

    /// <summary>Okunan satırları çizer (sınama da doğrudan çağırır).</summary>
    public void Apply(IntPtr hwnd, (Rect Window, List<ChatListRow> Rows) result)
    {
        if (result.Rows.Count == 0) { Clear(); return; }
        last = result;
        chatHwnd = hwnd;
        var people = result.Rows.Select(row => (Row: row, Person: service.ListPerson(row))).ToList();
        service.RequestListStatuses(people.Select(p => p.Person.Key).OfType<string>());
        var badges = new List<RenderedBadge>(result.Rows.Count);
        // Her numaraya TEK etiket: aynı numara iki kez okunduysa (iç içe öğe) en uzun satır çerçevesi kalır.
        var rowsByPhone = people.Where(p => p.Person.Key is not null).GroupBy(p => PaydaPhone.Canonical(p.Person.Key!))
            .Select(g => g.OrderByDescending(p => p.Row.Frame.Height).First());
        foreach (var (row, person) in rowsByPhone.Concat(people.Where(p => p.Person.Unsaved)).OrderBy(p => p.Row.Frame.Top))
        {
            if (person.Unsaved)
            {
                var status = new PaydaListStatus(ListStatusKind.New);
                badges.Add(new RenderedBadge(row.Frame, row.TitleRight, status.Kind, status.Label, PaydaListStatus.NeedsEntry(row.Time, null)));
            }
            else if (service.ListEntryFor(person.Key!) is { } entry)
                badges.Add(new RenderedBadge(row.Frame, row.TitleRight, entry.Status.Kind, entry.Status.Label,
                    PaydaListStatus.NeedsEntry(row.Time, entry.LastRecordMs)));
        }
        if (badges.Count == 0)
        {
            if (IsVisible) Hide();
            canvas.Children.Clear();
            BadgeCount = 0;
            drawn = [];
            drawnWindow = null;
            return;
        }
        var window = result.Window;
        var wasVisible = IsVisible;
        if (!wasVisible) Show();
        var handle = new WindowInteropHelper(this).Handle;
        var moved = !wasVisible || drawnWindow != window;
        if (moved)
            Native.SetWindowPos(handle, Native.HWND_TOPMOST, (int)window.X, (int)window.Y, (int)window.Width, (int)window.Height,
                Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);
        var scale = Math.Max(0.5, Native.GetDpiForWindow(handle) / 96.0);
        if (!moved && drawnScale == scale && drawn.SequenceEqual(badges)) return;
        drawnWindow = window;
        drawnScale = scale;
        drawn = badges.ToArray();
        canvas.Children.Clear();
        foreach (var badge in badges)
        {
            var f = badge.Frame;
            double x = (f.X - window.X) / scale, y = (f.Y - window.Y) / scale, w = f.Width / scale, h = f.Height / scale;
            var color = ColorFor(badge.Kind);
            var topInset = Math.Min(12, h * 0.17);
            // Sol kenarda ince şerit.
            var strip = new Border { Width = 4, Height = Math.Max(8, h - 16), CornerRadius = new CornerRadius(2), Background = color };
            Canvas.SetLeft(strip, x + 2);
            Canvas.SetTop(strip, y + 8);
            canvas.Children.Add(strip);
            // Üst satırda, numara ile saat arasında (saat satırın sağ %18'inde kalır).
            var pills = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            if (badge.NeedsEntry)
                pills.Children.Add(Pill("✎", Purple, new Thickness(5, 0, 5, 1)));
            var label = Pill(badge.Label, color, new Thickness(7, 1, 7, 2));
            label.Margin = new Thickness(pills.Children.Count > 0 ? 3 : 0, 0, 0, 0);
            pills.Children.Add(label);
            // YAZININ ÜSTÜNE BİNMEZ: numaranın hemen sağında (Mac'teki gibi) ancak numara ile saat arasında gerçekten yer
            // varsa; dar listede (Ferdium) numara zaten kısaltılmış olduğundan etiket avatarın altına, yazısız alana konur.
            pills.HorizontalAlignment = HorizontalAlignment.Left;
            pills.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var pillWidth = pills.DesiredSize.Width;
            var pillHeight = pills.DesiredSize.Height;
            var timeLeft = x + w - 62;   // saat sağda ~45 px + kenar boşluğu
            var afterTitle = badge.TitleRight is { } titleRight ? (titleRight - window.X) / scale + 8 : double.NaN;
            if (!double.IsNaN(afterTitle) && afterTitle + pillWidth <= timeLeft)
            {
                Canvas.SetLeft(pills, afterTitle);
                Canvas.SetTop(pills, y + topInset);
            }
            else
            {
                Canvas.SetLeft(pills, x + 10);
                Canvas.SetTop(pills, y + h - pillHeight - 2);
            }
            canvas.Children.Add(pills);
        }
        BadgeCount = badges.Count;
    }

    static Border Pill(string text, Brush color, Thickness padding) => new()
    {
        Background = color, CornerRadius = new CornerRadius(8), Padding = padding, Opacity = 0.95,
        Child = new TextBlock { Text = text, FontSize = 10.5, FontWeight = FontWeights.Bold, Foreground = Brushes.White },
    };

    public static Brush ColorFor(ListStatusKind kind) => kind switch
    {
        ListStatusKind.Customer => Green,
        ListStatusKind.TimeWaster => Orange,
        ListStatusKind.BlockSuggested or ListStatusKind.Blocked or ListStatusKind.Fraud => Red,
        _ => Blue,
    };
}
