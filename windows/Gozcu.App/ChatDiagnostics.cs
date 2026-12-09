using System.Diagnostics;
using System.Text;
using System.Windows;
using System.Windows.Automation;

namespace Gozcu.App;

/// <summary>
/// "Tanı paketi": öndeki sohbet penceresinin erişilebilirlik YAPISINI (öğe türü, konum, boyut) yazar; metinler MASKELİ
/// (harf → x, rakam → 9). Mesaj içeriği, numara ya da ad dosyaya girmez. Amaç: kullanıcının gerçek WhatsApp / Ferdium
/// sürümündeki başlık ve liste yapısını görüp okumayı tahminle değil gerçek yapıyla düzeltmek.
/// </summary>
public static class ChatDiagnostics
{
    static string Shape(string text)
    {
        var s = new StringBuilder();
        foreach (var c in text.Length > 48 ? text[..48] : text)
            s.Append(char.IsLetter(c) ? 'x' : char.IsDigit(c) ? '9' : c is '‪' or '‬' or '‎' or '‏' ? '¦' : c);
        if (text.Length > 48) s.Append('…');
        return s.ToString();
    }

    /// <summary>Öğeden yukarı: türler (D = belge), pencere köküne mi masaüstüne mi varıldığı (kopuk ağaç teşhisi).</summary>
    static string Ancestry(AutomationElement? start, AutomationElement root)
    {
        if (start is null) return "odak yok";
        var parts = new List<string>();
        var node = start;
        var walker = TreeWalker.ControlViewWalker;
        for (var i = 0; i < 60 && node is not null; i++)
        {
            if (Automation.Compare(node, root)) { parts.Add("KÖK"); return string.Join("<", parts); }
            try
            {
                var c = node.Current;
                parts.Add(c.ControlType == ControlType.Document ? $"D{(int)c.BoundingRectangle.Width}x{(int)c.BoundingRectangle.Height}"
                    : c.ControlType.ProgrammaticName.Replace("ControlType.", "")[..Math.Min(4, c.ControlType.ProgrammaticName.Length - 12)]);
                node = walker.GetParent(node);
            }
            catch (Exception e) { parts.Add("hata " + e.GetType().Name); break; }
        }
        parts.Add(node is null ? "masaüstü (KÖKE VARILMADI)" : "…");
        return string.Join("<", parts);
    }

    static string Rel(Rect r, Rect page) => $"[{(int)(r.X - page.X)},{(int)(r.Y - page.Y)} {(int)r.Width}x{(int)r.Height}]";

    public static string Dump(IntPtr hwnd)
    {
        var sb = new StringBuilder();
        var watch = Stopwatch.StartNew();
        try
        {
            var app = ChatReader.ChatApp(hwnd);
            var content = ChatContentWindow.For(hwnd, out var contentHow);
            var root = AutomationElement.FromHandle(content);
            var window = root.Current.BoundingRectangle;
            var scale = Native.GetDpiForWindow(hwnd) / 96.0;
            sb.AppendLine($"Gözcü {Updater.CurrentVersion} · Windows {Environment.OSVersion.Version} · ölçek {scale:0.##}");
            sb.AppendLine($"uygulama: {app?.Process ?? "?"} ({app?.App ?? "sohbet uygulaması değil"}) · başlık: {Shape(Native.WindowTitle(hwnd))}");
            sb.AppendLine($"pencere: {(int)window.Width}x{(int)window.Height}{(contentHow.Length > 0 ? " · " + contentHow : "")}");
            var resolution = new StringBuilder();
            var scope = ChatReader.ResolvePage(hwnd, root, window, scale, resolution, out var undecided);
            var doc = scope?.Doc;
            var page = scope?.Page ?? window;
            sb.AppendLine(doc is null
                ? $"açık sayfa (Document): {(undecided ? "üst üste sayfalar, açık olan KESİN DEĞİL" : "YOK")} · {resolution}"
                : $"açık sayfa: {Rel(page, window)} · {scope!.How}{(scope.Shared ? $" · üst üste sayfalar ({(scope.Pages > 0 ? scope.Pages.ToString() : "?")})" : "")} · {resolution}");
            // Sonuç da maskeli: numaranın yalnız son 2 rakamı, ad yalnız "var/yok".
            sb.AppendLine($"başlık okuma: {Run(() => { var h = ChatReader.ReadHeader(hwnd, refresh: true); return $"numara {(h.Phone is { Length: > 2 } p ? "…" + p[^2..] : "yok")}, ad {(h.Name is null ? "yok" : "var")}"; })} · {ChatReader.LastTrace}");
            sb.AppendLine($"liste okuma: {Run(() => ChatReader.ListRows(hwnd)?.Rows.Count ?? -1)} satır · {ChatReader.LastListTrace}");
            sb.AppendLine($"önde: {(Native.GetForegroundWindow() == hwnd ? "evet" : "hayır")} · odak zinciri: {Run(() => Ancestry(AutomationElement.FocusedElement, root))}");
            sb.AppendLine($"pencere ağacındaki belgeler: {Run(() => root.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document)).Count)}");

            // Başlık şeridi ve yazı kutusu noktalarında ne var (zincir: en içten dışa)
            sb.AppendLine("--- noktalar (en içten dışa: tür, konum, metin biçimi)");
            foreach (var (label, fx, fy) in new[] { ("başlık %40/22", 0.40, 22.0), ("başlık %50/22", 0.50, 22.0), ("başlık %60/22", 0.60, 22.0),
                         ("başlık %45/34", 0.45, 34.0), ("yazı kutusu %75", 0.75, -31.0), ("liste %15/200", 0.15, 200.0), ("liste %15/280", 0.15, 280.0) })
            {
                var point = new Point(page.X + page.Width * fx, fy < 0 ? page.Bottom + fy * scale : page.Y + fy * scale);
                sb.Append($"{label}: ");
                try
                {
                    var node = AutomationElement.FromPoint(point);
                    var walker = TreeWalker.ControlViewWalker;
                    for (var i = 0; i < 7 && node is not null; i++)
                    {
                        var c = node.Current;
                        sb.Append($"{c.ControlType.ProgrammaticName.Replace("ControlType.", "")}{Rel(c.BoundingRectangle, page)}\"{Shape(c.Name ?? "")}\" < ");
                        if (Automation.Compare(node, root)) break;
                        node = walker.GetParent(node);
                    }
                }
                catch (Exception e) { sb.Append("hata " + e.GetType().Name); }
                sb.AppendLine();
            }

            // Başlık şeridi (sayfanın üstü 0–90 px) ve listenin ilk satırları (sol %45, 90–400 px): sınırlı ağaç dökümü
            sb.AppendLine("--- ağaç (yalnız başlık şeridi ve listenin üstü)");
            var count = 0;
            void Walk(AutomationElement node, int depth)
            {
                if (count > 500 || depth > 40 || watch.ElapsedMilliseconds > 8000) return;
                AutomationElement.AutomationElementInformation c;
                try { c = node.Current; } catch { return; }
                var r = c.BoundingRectangle;
                var inHeader = !r.IsEmpty && r.Y < page.Y + 90 * scale && r.Bottom > page.Y;
                var inList = !r.IsEmpty && r.X < page.X + page.Width * 0.45 && r.Y < page.Y + 400 * scale && r.Bottom > page.Y + 90 * scale;
                var container = r.IsEmpty || (r.Height > 140 * scale && r.Y <= page.Y + 400 * scale);
                if (!inHeader && !inList && !container) return;
                if ((inHeader || inList) && r.Height <= 140 * scale)
                {
                    count++;
                    sb.AppendLine($"{new string(' ', Math.Min(depth, 30))}{c.ControlType.ProgrammaticName.Replace("ControlType.", "")}{Rel(r, page)} \"{Shape(c.Name ?? "")}\"{(c.IsOffscreen ? " (ekran dışı)" : "")}");
                }
                AutomationElement? child;
                try { child = TreeWalker.ControlViewWalker.GetFirstChild(node); } catch { return; }
                while (child is not null)
                {
                    Walk(child, depth + 1);
                    try { child = TreeWalker.ControlViewWalker.GetNextSibling(child); } catch { break; }
                }
            }
            Walk(doc ?? root, 0);
            sb.AppendLine($"--- {count} öğe · {watch.ElapsedMilliseconds} ms");
        }
        catch (Exception e) { sb.AppendLine("tanı yarıda kaldı: " + e.GetType().Name); }
        return sb.ToString();
    }

    static string Run<T>(Func<T> read)
    {
        var w = Stopwatch.StartNew();
        try { var value = read(); return $"{value} ({w.ElapsedMilliseconds} ms)"; }
        catch (Exception e) { return $"hata {e.GetType().Name} ({w.ElapsedMilliseconds} ms)"; }
    }
}
