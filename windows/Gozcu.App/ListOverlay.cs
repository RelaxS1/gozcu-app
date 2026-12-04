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
    volatile bool stopping;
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
        Content = canvas;
        service.ListChanged += () => Dispatcher.BeginInvoke(() => { if (last is { } l && chatHwnd != IntPtr.Zero) Apply(chatHwnd, l); });
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Native.MakeClickThrough(new WindowInteropHelper(this).Handle);
    }

    /// <summary>Arka planda (MTA) öndeki sohbet penceresinin listesini okur: odak değişince hemen, yoksa 350 ms'de bir.</summary>
    public void Start()
    {
        if (reader is not null) return;
        var own = (uint)Environment.ProcessId;
        reader = new Thread(() =>
        {
            while (!stopping)
            {
                try
                {
                    var hwnd = Native.GetForegroundWindow();
                    (Rect Window, List<ChatListRow> Rows)? rows = null;
                    if (hwnd != IntPtr.Zero && Native.ProcessId(hwnd) != own && enabled() && service.IsReady && ChatReader.ChatApp(hwnd) is not null)
                        rows = ChatReader.ListRows(hwnd);
                    Dispatcher.BeginInvoke(() =>
                    {
                        // Gözcü'nün kendi penceresi (kart, form) öndeyken katman olduğu gibi kalır.
                        if (stopping || hwnd != Native.GetForegroundWindow() || (hwnd != IntPtr.Zero && Native.ProcessId(hwnd) == own)) return;
                        if (rows is { } r) Apply(hwnd, r); else Clear();
                    });
                }
                catch (Exception e) { Log.Write("liste okuma: " + e.GetType().Name); }
                ChatSignals.List.WaitOne(350);
            }
        }) { IsBackground = true, Name = "Gözcü liste işaretleri" };
        reader.SetApartmentState(ApartmentState.MTA);
        reader.Start();
    }

    public void Stop()
    {
        stopping = true;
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
        service.RequestListStatuses(result.Rows.Select(r => r.Phone));
        var badges = new List<RenderedBadge>(result.Rows.Count);
        foreach (var row in result.Rows)
        {
            if (service.ListEntryFor(row.Phone) is { } entry)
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
            if (badge.TitleRight is { } titleRight)
            {
                // Numara metninin hemen sağı (Mac'teki gibi numara ile saat arasında; numaranın üstüne binmez).
                pills.HorizontalAlignment = HorizontalAlignment.Left;
                Canvas.SetLeft(pills, (titleRight - window.X) / scale + 6);
                Canvas.SetTop(pills, y + topInset);
                canvas.Children.Add(pills);
            }
            else
            {
                var slot = new Grid { Width = w * 0.40, Children = { pills } };
                Canvas.SetLeft(slot, x + w * 0.41);
                Canvas.SetTop(slot, y + topInset);
                canvas.Children.Add(slot);
            }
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
