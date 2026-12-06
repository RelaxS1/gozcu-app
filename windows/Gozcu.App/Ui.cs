using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Markup;

namespace Gozcu.App;

/// <summary>Kodla kurulan arayüz için küçük yardımcılar. Renkler Windows 11 Fluent temasından okunur (açık/koyu uyumlu).</summary>
public static class Ui
{
    static readonly Brush LightPurple = Freeze(new SolidColorBrush(Color.FromRgb(0x7C, 0x3A, 0xED)));
    static readonly Brush LightPurpleWash = Freeze(new SolidColorBrush(Color.FromArgb(0x26, 0x7C, 0x3A, 0xED)));
    static readonly Brush LightRed = Freeze(new SolidColorBrush(Color.FromRgb(0xDC, 0x26, 0x26)));
    static readonly Brush LightRedWash = Freeze(new SolidColorBrush(Color.FromArgb(0x22, 0xDC, 0x26, 0x26)));
    static readonly Brush LightGreen = Freeze(new SolidColorBrush(Color.FromRgb(0x16, 0xA3, 0x4A)));
    static readonly Brush LightOrange = Freeze(new SolidColorBrush(Color.FromRgb(0xEA, 0x88, 0x0C)));

    // Mac kartının (koyu "HUD" panel) renkleri: macOS koyu görünüm sistem renkleri.
    static readonly Brush DarkPurple = Freeze(new SolidColorBrush(Color.FromRgb(0xBF, 0x5A, 0xF2)));
    static readonly Brush DarkPurpleWash = Freeze(new SolidColorBrush(Color.FromArgb(0x2E, 0xBF, 0x5A, 0xF2)));
    static readonly Brush DarkRed = Freeze(new SolidColorBrush(Color.FromRgb(0xFF, 0x45, 0x3A)));
    static readonly Brush DarkRedWash = Freeze(new SolidColorBrush(Color.FromArgb(0x2E, 0xFF, 0x45, 0x3A)));
    static readonly Brush DarkGreen = Freeze(new SolidColorBrush(Color.FromRgb(0x30, 0xD1, 0x58)));
    static readonly Brush DarkOrange = Freeze(new SolidColorBrush(Color.FromRgb(0xFF, 0x9F, 0x0A)));
    static readonly Brush DarkText = Freeze(new SolidColorBrush(Color.FromRgb(0xF5, 0xF5, 0xF7)));
    static readonly Brush DarkSecondary = Freeze(new SolidColorBrush(Color.FromRgb(0xA1, 0xA1, 0xA6)));
    static readonly Brush DarkTertiary = Freeze(new SolidColorBrush(Color.FromRgb(0x6E, 0x6E, 0x73)));
    static readonly Brush DarkSurface = Freeze(new SolidColorBrush(Color.FromArgb(0xF5, 0x24, 0x24, 0x28)));
    static readonly Brush DarkLayer = Freeze(new SolidColorBrush(Color.FromArgb(0x12, 0xFF, 0xFF, 0xFF)));
    static readonly Brush DarkStroke = Freeze(new SolidColorBrush(Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF)));

    /// <summary>Müşteri kartı Mac'teki gibi HEP koyu çizilir: kart kurulurken bu kapsam açılır, renkler ve düğmeler koyu olur.</summary>
    [ThreadStatic] static bool dark;
    public static bool IsDark => dark;
    /// <summary>Sahip: "Mac'teki gibi aynı görüntü" → bütün uygulama Mac'in koyu görünümündeki renklerle (Fluent koyu tema).</summary>
    public static bool AlwaysDark { get; set; } = true;
    static bool DarkColors => dark || AlwaysDark;
    public static IDisposable DarkScope()
    {
        var previous = dark;
        dark = true;
        return new Restore(() => dark = previous);
    }
    sealed class Restore(Action action) : IDisposable { public void Dispose() => action(); }

    public static Brush Purple => DarkColors ? DarkPurple : LightPurple;
    public static Brush PurpleWash => DarkColors ? DarkPurpleWash : LightPurpleWash;
    public static Brush Red => DarkColors ? DarkRed : LightRed;
    public static Brush RedWash => DarkColors ? DarkRedWash : LightRedWash;
    public static Brush Green => DarkColors ? DarkGreen : LightGreen;
    public static Brush Orange => DarkColors ? DarkOrange : LightOrange;
    public static readonly FontFamily Icons = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    /// <summary>Rengin saydam hâli (ör. düğme zemini %8, çerçeve %55).</summary>
    public static Brush Wash(Brush brush, byte alpha)
    {
        var c = brush is SolidColorBrush solid ? solid.Color : Colors.Gray;
        return Freeze(new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B)));
    }

    /// <summary>Kart düğmesi (Mac CardButtonStyle): yuvarlak köşe 6, ince renkli çerçeve, hafif renkli zemin.</summary>
    // Tembel: şablon yalnız arayüz iş parçacığında (ilk kart düğmesinde) kurulur.
    static ControlTemplate? cardButtonTemplate;
    static ControlTemplate CardButtonTemplate => cardButtonTemplate ??= (ControlTemplate)XamlReader.Parse("""
        <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                         xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="Button">
          <Border x:Name="b" CornerRadius="6" BorderThickness="1" BorderBrush="{TemplateBinding BorderBrush}"
                  Background="{TemplateBinding Background}" Padding="{TemplateBinding Padding}" SnapsToDevicePixels="True">
            <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center" TextElement.Foreground="{TemplateBinding Foreground}"/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="b" Property="Opacity" Value="0.82"/></Trigger>
            <Trigger Property="IsPressed" Value="True"><Setter TargetName="b" Property="Opacity" Value="0.65"/></Trigger>
            <Trigger Property="IsEnabled" Value="False"><Setter TargetName="b" Property="Opacity" Value="0.45"/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
        """);

    /// <summary>Kart düğmesini renkli çerçeveli yapar (Cam istiyor mor, Buluşma turuncu, Dolandırıcı kırmızı).</summary>
    public static void Outline(Button button, Brush color)
    {
        button.Foreground = color;
        button.BorderBrush = Wash(color, 0x8C);
        button.Background = Wash(color, 0x16);
    }

    static Brush Freeze(SolidColorBrush brush) { brush.Freeze(); return brush; }

    static Brush Theme(string key, Color fallback) =>
        Application.Current?.TryFindResource(key) as Brush ?? Freeze(new SolidColorBrush(fallback));

    public static Brush Primary => DarkColors ? DarkText : Theme("TextFillColorPrimaryBrush", Color.FromRgb(0x1B, 0x1B, 0x1F));
    public static Brush Secondary => DarkColors ? DarkSecondary : Theme("TextFillColorSecondaryBrush", Color.FromRgb(0x5F, 0x5F, 0x68));
    public static Brush Tertiary => DarkColors ? DarkTertiary : Theme("TextFillColorTertiaryBrush", Color.FromRgb(0x8A, 0x8A, 0x93));
    public static Brush Surface => dark ? DarkSurface : Theme("SolidBackgroundFillColorBaseBrush", Color.FromRgb(0xF7, 0xF7, 0xF9));
    public static Brush Layer => DarkColors ? DarkLayer : Theme("CardBackgroundFillColorDefaultBrush", Color.FromArgb(0xB3, 0xFF, 0xFF, 0xFF));
    public static Brush Stroke => DarkColors ? DarkStroke : Theme("CardStrokeColorDefaultBrush", Color.FromArgb(0x1F, 0x00, 0x00, 0x00));

    public static TextBlock Text(string text, double size = 13, FontWeight? weight = null, Brush? color = null, bool wrap = false, double maxWidth = double.PositiveInfinity)
    {
        var block = new TextBlock
        {
            Text = text, FontSize = size, FontWeight = weight ?? FontWeights.Normal,
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
            TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis,
            MaxWidth = maxWidth,
        };
        if (color is not null) block.Foreground = color;
        return block;
    }

    public static TextBlock Caption(string text, bool wrap = false) => Text(text, 11.5, color: Secondary, wrap: wrap);
    public static TextBlock Title(string text) => Text(text, 18, FontWeights.SemiBold);
    public static TextBlock Glyph(string code, double size = 14, Brush? color = null)
    {
        var block = Text(code, size, color: color);
        block.FontFamily = Icons;
        block.VerticalAlignment = VerticalAlignment.Center;
        return block;
    }

    public static Button Button(object content, Action onClick, bool primary = false, string? tip = null, Brush? tint = null, bool small = false)
    {
        var button = new Button
        {
            Content = content is string s ? s : content,
            Padding = small ? new Thickness(8, 3, 8, 3) : new Thickness(12, 5, 12, 6),
            MinWidth = 0,
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (dark)
        {
            // Kartta Mac'teki düğme: renkliyse dolu, değilse nötr ince çerçeve (Kaydet… dahil; Mac'te mavi dolu düğme yok).
            button.Template = CardButtonTemplate;
            button.Padding = small ? new Thickness(8, 3, 8, 4) : new Thickness(10, 4, 10, 5);
            button.Cursor = System.Windows.Input.Cursors.Hand;
            if (tint is not null) { button.Background = tint; button.Foreground = Brushes.White; button.BorderBrush = Brushes.Transparent; }
            else { button.Background = DarkLayer; button.BorderBrush = Wash(DarkText, 0x3A); button.Foreground = DarkText; }
        }
        else
        {
            if (primary && Application.Current?.TryFindResource("AccentButtonStyle") is Style accent) button.Style = accent;
            if (tint is not null) { button.Background = tint; button.Foreground = Brushes.White; button.BorderBrush = tint; }
        }
        if (tip is not null) button.ToolTip = tip;
        button.Click += (_, _) => onClick();
        return button;
    }

    /// <summary>Simge + yazı içeren düğme içeriği.</summary>
    public static StackPanel IconLabel(string glyph, string? label, double size = 13)
    {
        var row = Row(6, Glyph(glyph, size));
        if (label is not null) row.Children.Add(Text(label, size - 0.5));
        return row;
    }

    public static StackPanel Row(double spacing, params UIElement[] children) => Stack(Orientation.Horizontal, spacing, children);
    public static StackPanel Column(double spacing, params UIElement[] children) => Stack(Orientation.Vertical, spacing, children);

    public static StackPanel Stack(Orientation orientation, double spacing, params UIElement[] children)
    {
        var panel = new StackPanel { Orientation = orientation };
        foreach (var child in children)
        {
            // Yatay satırda yazılar düğme/kutularla aynı hizada dursun.
            if (orientation == Orientation.Horizontal && child is TextBlock text) text.VerticalAlignment = VerticalAlignment.Center;
            Add(panel, child, spacing);
        }
        return panel;
    }

    public static void Add(Panel panel, UIElement child, double spacing)
    {
        if (panel.Children.Count > 0 && child is FrameworkElement element)
        {
            var m = element.Margin;
            element.Margin = panel is StackPanel { Orientation: Orientation.Horizontal } || panel is WrapPanel
                ? new Thickness(m.Left + spacing, m.Top, m.Right, m.Bottom)
                : new Thickness(m.Left, m.Top + spacing, m.Right, m.Bottom);
        }
        panel.Children.Add(child);
    }

    public static Border Pill(string text, Brush foreground, Brush background) => new()
    {
        Background = background, CornerRadius = new CornerRadius(9), Padding = new Thickness(7, 1, 7, 2),
        Child = Text(text, 11, FontWeights.SemiBold, foreground), VerticalAlignment = VerticalAlignment.Center,
    };

    public static Border Box(UIElement child, Brush? background = null, double radius = 8, Thickness? padding = null) => new()
    {
        Background = background ?? Layer, CornerRadius = new CornerRadius(radius), Padding = padding ?? new Thickness(8, 6, 8, 6),
        BorderBrush = Stroke, BorderThickness = new Thickness(1), Child = child,
    };

    public static Effect Shadow() => new DropShadowEffect { BlurRadius = 18, ShadowDepth = 3, Opacity = 0.28, Direction = 270 };

    public static ComboBox Combo(IEnumerable<string> items, string? selected, Action<string>? changed = null, double width = 220)
    {
        var combo = new ComboBox { Width = width, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var item in items) combo.Items.Add(item);
        if (selected is not null && combo.Items.Contains(selected)) combo.SelectedItem = selected;
        if (changed is not null) combo.SelectionChanged += (_, _) => { if (combo.SelectedItem is string s) changed(s); };
        return combo;
    }

    public static CheckBox Check(string text, bool value, Action<bool> changed)
    {
        var box = new CheckBox { Content = text, IsChecked = value };
        box.Checked += (_, _) => changed(true);
        box.Unchecked += (_, _) => changed(false);
        return box;
    }

    /// <summary>Etiket solda, içerik sağda iki sütunlu form ızgarası.</summary>
    public sealed class FormGrid : Grid
    {
        public FormGrid(double labelWidth = 130)
        {
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(labelWidth) });
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }

        public void AddRow(string label, UIElement content, string? source = null)
        {
            var row = RowDefinitions.Count;
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var title = Text(label, 13, color: Secondary);
            title.Margin = new Thickness(0, 9, 12, 0);
            title.HorizontalAlignment = HorizontalAlignment.Right;
            SetRow(title, row);
            Children.Add(title);
            var cell = Column(2, content);
            if (source is not null)
            {
                var hint = Text("✦ " + source, 11, color: Purple);
                hint.TextTrimming = TextTrimming.CharacterEllipsis;
                cell.Children.Add(hint);
            }
            cell.Margin = new Thickness(0, 5, 0, 0);
            SetRow(cell, row);
            SetColumn(cell, 1);
            Children.Add(cell);
        }
    }

    /// <summary>Etkinleşen (yazı girilebilen) küçük pencere: kapanınca sohbet penceresine dönülür.</summary>
    public static Window Dialog(string title, UIElement content, double width)
    {
        var window = new Window
        {
            Title = title, Width = Math.Min(width, SystemParameters.WorkArea.Width),
            MaxHeight = SystemParameters.WorkArea.Height, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterScreen, Topmost = true, ShowInTaskbar = true,
            Content = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = content is FormContent ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto,
                Content = new Border { Padding = new Thickness(20, 16, 20, 18), Child = content },
            },
        };
        if (Application.Current?.Resources["GozcuIcon"] is ImageSource icon) window.Icon = icon;
        // NETLİK: Payda formları da piksel ızgarasına oturan yazıyla (Display + ClearType).
        window.UseLayoutRounding = true;
        window.SnapsToDevicePixels = true;
        TextOptions.SetTextFormattingMode(window, TextFormattingMode.Display);
        TextOptions.SetTextRenderingMode(window, TextRenderingMode.ClearType);
        return window;
    }

    public static string Ago(DateTimeOffset date)
    {
        var span = DateTimeOffset.Now - date;
        if (span.TotalSeconds < 0)
        {
            var ahead = -span;
            if (ahead.TotalHours < 1) return $"{Math.Max(1, (int)ahead.TotalMinutes)} dk sonra";
            if (ahead.TotalDays < 1) return $"{(int)ahead.TotalHours} sa sonra";
            return (int)ahead.TotalDays == 1 ? "yarın" : $"{(int)ahead.TotalDays} gün sonra";
        }
        if (span.TotalMinutes < 1) return "az önce";
        if (span.TotalHours < 1) return $"{(int)span.TotalMinutes} dk önce";
        if (span.TotalDays < 1) return $"{(int)span.TotalHours} sa önce";
        return (int)span.TotalDays == 1 ? "dün" : $"{(int)span.TotalDays} gün önce";
    }

    public static string ShortDate(double ms) =>
        DateTimeOffset.FromUnixTimeMilliseconds((long)ms).LocalDateTime.ToString("d MMM", System.Globalization.CultureInfo.GetCultureInfo("tr-TR"));
}
