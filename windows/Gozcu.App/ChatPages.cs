using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using Gozcu.Core;

namespace Gozcu.App;

/// <summary>Okumanın yapıldığı açık sayfa (web belgesi) ve nasıl bulunduğu.</summary>
/// <param name="Shared">Pencerede üst üste duran başka sayfalar da var (Ferdium'un gizli hesapları): noktaya sorulan
/// "burada ne var" sorusunun cevabına güvenilmez, okuma yalnız bu sayfanın içinde yapılır.</param>
public sealed record PageScope(AutomationElement Doc, Rect Page, bool Shared, int Pages, string How);

/// <summary>
/// ÇOK HESAPLI PENCERELER (Ferdium). Ferdium her WhatsApp hesabını ayrı bir web görünümünde tutar; gizli hesaplar
/// silinmez, AYNI konumda z-index ile altta durur (ölçüldü: ferdium-app services.scss). Windows'ta bunun iki sonucu var:
///  1) Erişilebilirlik ağacında beş hesabın başlığı, listesi, yazı kutusu üst üste ve hepsi "ekranda" görünür.
///  2) Chromium "bu noktada ne var" sorusuna (UI Automation FromPoint) ilk seferde YAKLAŞIK cevap verir: z-index'i bilmez,
///     ağaçta SONRA gelen görünümü — çoğu kez gizli bir hesabı — döndürür; gerçek cevap arka planda hesaplanır.
/// Önceki okuyucu başlığı ve listeyi nokta sorularıyla okuduğu için bazı hesaplarda gizli hesabın kişisini okuyordu
/// (numara yok / yanlış numara / kart değişmiyor). Burada üç yol birlikte kullanılır:
///  A) Açık hesabın sayfası: klavye odağı (Ferdium hesap değişince odağı yeni hesaba taşır) + hesap başına hafıza
///     (başlıktaki servis adı → sayfa) + iki kez sorulan isabet testi.
///  B) Okuma yalnız o sayfanın İÇİNDE, konuma göre budanmış gezintiyle yapılır (Mac'teki AXWebArea araması gibi);
///     değişiklik sondası da noktaya değil, okunan öğenin kendisine sorar.
///  C) Görüntü teyidi: odak kabuktaysa ve hafıza yoksa ekranda GÖRÜNEN başlık OCR ile okunur ve hangi sayfanınkiyle
///     eşleştiğine bakılır. Emin olunamazsa yanlış numara yerine okuma yapılmaz.
/// </summary>
public static partial class ChatReader
{
    sealed record PageDoc(AutomationElement Doc, string Id, Rect Frame);
    sealed record Memory(PageDoc Page, bool ByFocus);

    /// <summary>Sayfa başlığının okunması (kapsamlı yol).</summary>
    sealed record Head(string? Phone, string? Name, AutomationElement? Element, string? ElementText, Rect? Region, bool Complete, string Trace,
        double? BandBottom = null)
    {
        public string Key => Phone is { } p ? PaydaPhone.Canonical(p) : Name is { } n ? "ad:" + n : "";
    }

    /// <param name="Clipped">Chromium "ekran dışı" diyor ama çerçevesi alana değiyor: kırpılmış öğe (dar sohbet sütununda sıfır
    /// genişliğe sıkışmış başlık yazısı — EFE, 3.4.1). Yalnız başlıkta görünür aday kalmazsa kullanılır.</param>
    readonly record struct Node(AutomationElement Element, Rect Frame, string Name, ControlType Type, string AutomationId, bool Clipped = false);

    static readonly System.Windows.Automation.Condition DocumentCondition =
        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document);
    static readonly CacheRequest DocumentCache = MakeDocumentCache();
    static readonly CacheRequest WalkCache = MakeWalkCache();

    static readonly object pageLock = new();
    static readonly Dictionary<string, (List<PageDoc> Pages, long At, TimeSpan Cost)> nestedPages = new();
    static readonly Dictionary<string, Memory> pageForKey = new();
    static readonly Dictionary<string, string> keyForPage = new();
    static readonly HashSet<string> sharedKeys = new();
    static readonly Dictionary<IntPtr, (string Key, long At)> keySeen = new();
    static (string Key, string Id, long At)? pending;
    static (string Key, int Revision, long At, PageScope? Scope)? recentGuess;

    static CacheRequest MakeDocumentCache()
    {
        var cache = new CacheRequest { TreeScope = TreeScope.Element };
        cache.Add(AutomationElement.ControlTypeProperty);
        cache.Add(AutomationElement.BoundingRectangleProperty);
        cache.Add(AutomationElement.RuntimeIdProperty);
        return cache;
    }

    /// <summary>
    /// Ham ağaç: doğrudan çocuklar. Denetim görünümünde bir "çocuk" sorusu, denetim sayılmayan kapların içini baştan sona taratır.
    /// </summary>
    static readonly CacheRequest RawDocumentCache = MakeRawDocumentCache();

    static CacheRequest MakeRawDocumentCache()
    {
        var cache = MakeDocumentCache();
        cache.TreeFilter = Automation.RawViewCondition;
        return cache;
    }

    static CacheRequest MakeWalkCache()
    {
        var cache = new CacheRequest { TreeScope = TreeScope.Element };
        cache.Add(AutomationElement.NameProperty);
        cache.Add(AutomationElement.BoundingRectangleProperty);
        cache.Add(AutomationElement.ControlTypeProperty);
        cache.Add(AutomationElement.IsOffscreenProperty);
        cache.Add(AutomationElement.AutomationIdProperty);
        return cache;
    }

    /// <summary>Sınama: sayfa hafızasını ve önbellekleri unutur (hiç görülmemiş hesaplar gibi).</summary>
    public static void ForgetPages()
    {
        lock (pageLock)
        {
            nestedPages.Clear(); pageForKey.Clear(); keyForPage.Clear(); sharedKeys.Clear(); keySeen.Clear(); focusSeen.Clear();
            pending = null; recentGuess = null;
        }
        Volatile.Write(ref probe, null);
        paneCache = null;
    }

    static string IdOf(AutomationElement element)
    {
        try { if (element.GetCachedPropertyValue(AutomationElement.RuntimeIdProperty) is int[] cached) return string.Join(".", cached); }
        catch { }
        try { return string.Join(".", element.GetRuntimeId()); } catch { return ""; }
    }

    /// <summary>İçerik penceresindeki (WebView2) en büyük sayfa: yalnız ilk birkaç kat gezilir, sayfanın içine inilmez.</summary>
    static PageScope? ContentPage(AutomationElement root, Rect window)
    {
        var queue = new Queue<(AutomationElement Element, int Depth)>();
        queue.Enqueue((root, 0));
        PageDoc? best = null;
        var expanded = 0;
        while (queue.Count > 0 && expanded < 40)
        {
            var (node, depth) = queue.Dequeue();
            AutomationElementCollection children;
            try { using (DocumentCache.Activate()) children = node.FindAll(TreeScope.Children, System.Windows.Automation.Condition.TrueCondition); }
            catch { continue; }
            expanded++;
            foreach (AutomationElement child in children)
            {
                ControlType type;
                Rect frame;
                try { type = child.Cached.ControlType; frame = child.Cached.BoundingRectangle; }
                catch { continue; }
                if (type == ControlType.Document)
                {
                    if (Big(frame, window) && (best is null || frame.Width * frame.Height > best.Frame.Width * best.Frame.Height))
                        best = new PageDoc(child, IdOf(child), frame);
                    continue;
                }
                if (depth < 4) queue.Enqueue((child, depth + 1));
            }
        }
        return best is null ? null : new PageScope(best.Doc, best.Frame, false, 1, "WebView2 penceresi");
    }

    static bool Big(Rect frame, Rect window) => !frame.IsEmpty && frame.Width > window.Width * 0.5 && frame.Height > Math.Min(150, window.Height * 0.3);

    static bool Alive(PageDoc page)
    {
        try { return !page.Doc.Current.BoundingRectangle.IsEmpty; } catch { return false; }
    }

    /// <summary>
    /// Öğeden pencere köküne yürür; yoldaki büyük belgeler (içten dışa). Öğe bu pencerede değilse null.
    /// <paramref name="detachedOk"/>: öğenin bu pencereye ait olduğu başka yoldan kesinse (pencere önde ve odak/nokta onda)
    /// kök hiç görülmese de belgeler kabul edilir. WhatsApp'ın yeni Windows uygulaması sayfayı (WebView2) pencerenin
    /// erişilebilirlik ağacına bağlamıyor: sayfadan yukarı yürüyünce pencereye değil masaüstüne varılıyor (EFE, 3.4.0).
    /// </summary>
    static List<PageDoc>? DocsAbove(AutomationElement? start, string rootId, Rect window, bool detachedOk = false) =>
        DocsAbove(start, rootId, window, detachedOk, out _);

    static List<PageDoc>? DocsAbove(AutomationElement? start, string rootId, Rect window, bool detachedOk, out bool detached)
    {
        detached = false;
        if (start is null || rootId.Length == 0) return null;
        var docs = new List<PageDoc>();
        var walker = TreeWalker.ControlViewWalker;
        var node = start;
        for (var i = 0; i < 160 && node is not null; i++)
        {
            var id = IdOf(node);
            if (id == rootId) return docs;
            ControlType type;
            Rect frame;
            try { type = node.Cached.ControlType; frame = node.Cached.BoundingRectangle; }
            catch
            {
                try { type = node.Current.ControlType; frame = node.Current.BoundingRectangle; }
                catch { return null; }
            }
            if (type == ControlType.Document && Big(frame, window)) docs.Add(new PageDoc(node, id, frame));
            try { node = walker.GetParent(node, DocumentCache); } catch { return null; }
        }
        // Kök görülmedi. Pencereye ait olduğu kesinse ve belgeler pencerenin içindeyse (kopuk ağaç) kabul.
        if (!detachedOk || docs.Count == 0) return null;
        var inside = new Rect(window.X - 8, window.Y - 8, window.Width + 16, window.Height + 16);
        if (!docs.All(d => inside.Contains(d.Frame))) return null;
        detached = true;
        return docs;
    }

    /// <summary>Belgenin içindeki büyük belgeler (Ferdium kabuğunda her hesabın sayfası). Tek sayfalık pencerede boştur.</summary>
    static List<PageDoc> NestedPages(PageDoc doc, Rect window)
    {
        lock (pageLock)
            if (nestedPages.TryGetValue(doc.Id, out var hit)
                && Stopwatch.GetElapsedTime(hit.At) < (hit.Pages.Count > 0 ? TimeSpan.FromSeconds(15) + hit.Cost * 20 : TimeSpan.FromMinutes(5)))
                return hit.Pages;
        var started = Stopwatch.GetTimestamp();
        var pages = ShellPages(doc.Doc, window) ?? AllPages(doc.Doc, window);
        lock (pageLock)
        {
            if (nestedPages.Count > 64) nestedPages.Clear();
            nestedPages[doc.Id] = (pages, Stopwatch.GetTimestamp(), Stopwatch.GetElapsedTime(started));
        }
        return pages;
    }

    /// <summary>
    /// Kabuktaki büyük sayfalar, SAYFALARIN İÇİNE GİRMEDEN. Tam tarama (<see cref="AllPages"/>) her hesabın bütün mesajlarını da
    /// geziyordu: on hesaplı Ferdium'da tek soru 30-80 sn sürüyor, bu sırada Ferdium da takılıyordu (FERDIUM, 3.7.0; kabuğun kendisi
    /// 46 öğe). Yalnız sayfa sığabilecek büyüklükteki (ya da boyutsuz) kaplara inilir. Bulunamazsa ya da bütçe biterse null.
    /// </summary>
    static List<PageDoc>? ShellPages(AutomationElement shell, Rect window)
    {
        var pages = new List<PageDoc>();
        var queue = new Queue<AutomationElement>();
        var later = new Queue<AutomationElement>();
        queue.Enqueue(shell);
        var watch = Stopwatch.StartNew();
        for (var expanded = 0; queue.Count > 0 || later.Count > 0; expanded++)
        {
            // Yarım liste verilmez: açık hesap eksikse başkasının sayfası okunabilirdi.
            if (expanded >= 400 || watch.ElapsedMilliseconds > 3000) return null;
            var node = queue.Count > 0 ? queue.Dequeue() : later.Dequeue();
            foreach (var (child, type, frame) in RawChildren(node))
            {
                if (type != ControlType.Document)
                {
                    if (Big(frame, window)) queue.Enqueue(child);
                    else if (frame.IsEmpty || frame.Width < 1 || frame.Height < 1) later.Enqueue(child);
                    continue;
                }
                if (!Big(frame, window)) continue;
                // <webview>: dış belgenin doğrudan çocuğu sayfanın kendi belgesidir. Yalnız en içteki alınır; ikisi birden alınırsa her
                // hesap iki kez sayılır ve görüntü teyidi "tek eşleşme" bulamaz.
                var inner = RawChildren(child).Where(c => c.Type == ControlType.Document && Big(c.Frame, window)).ToList();
                if (inner.Count == 0) inner.Add((child, type, frame));
                pages.AddRange(inner.Select(c => new PageDoc(c.Element, IdOf(c.Element), c.Frame)));
            }
        }
        return pages.Count > 0 ? pages : null;
    }

    static List<(AutomationElement Element, ControlType Type, Rect Frame)> RawChildren(AutomationElement node)
    {
        var result = new List<(AutomationElement, ControlType, Rect)>();
        AutomationElementCollection children;
        try { using (RawDocumentCache.Activate()) children = node.FindAll(TreeScope.Children, System.Windows.Automation.Condition.TrueCondition); }
        catch { return result; }
        foreach (AutomationElement child in children)
            try { result.Add((child, child.Cached.ControlType, child.Cached.BoundingRectangle)); } catch { }
        return result;
    }

    static List<PageDoc> AllPages(AutomationElement shell, Rect window)
    {
        var pages = new List<PageDoc>();
        try
        {
            AutomationElementCollection found;
            using (DocumentCache.Activate()) found = shell.FindAll(TreeScope.Descendants, DocumentCondition);
            foreach (AutomationElement element in found)
            {
                Rect frame;
                try { frame = element.Cached.BoundingRectangle; } catch { continue; }
                if (Big(frame, window)) pages.Add(new PageDoc(element, IdOf(element), frame));
            }
        }
        catch { }
        return pages;
    }

    /// <summary>Sınama: sayfa listesi ile Telegram listesinin yeri unutulur (hesap hafızası kalır), sonraki okuma en pahalısıdır.</summary>
    internal static void ExpirePageLists()
    {
        lock (pageLock) { nestedPages.Clear(); recentGuess = null; }
        lock (telegramLock) { telegramLists.Clear(); telegramPages.Clear(); }
    }

    /// <summary>Sınama: aynı pencerede yeni ve eski arama (süre, bulunan sayfalar aynı mı). Pencerenin kabuk belgesi verilir.</summary>
    internal static (long NewMs, long OldMs, int NewCount, int OldCount, bool Same) ComparePageSearch(IntPtr hwnd)
    {
        var root = AutomationElement.FromHandle(hwnd);
        var window = root.Current.BoundingRectangle;
        AutomationElement shell;
        using (DocumentCache.Activate()) shell = root.FindFirst(TreeScope.Descendants, DocumentCondition);
        var watch = Stopwatch.StartNew();
        var fresh = ShellPages(shell, window) ?? [];
        var newMs = watch.ElapsedMilliseconds;
        watch.Restart();
        var old = AllPages(shell, window);
        return (newMs, watch.ElapsedMilliseconds, fresh.Count, old.Count, fresh.Select(p => p.Id).Order().SequenceEqual(old.Select(p => p.Id).Order()));
    }

    /// <summary>Hesap anahtarı: Ferdium'da başlıktaki servis adı; başka uygulamada okunmamış sayısı atılmış başlık.</summary>
    static string PageKey(IntPtr hwnd, out TimeSpan age)
    {
        var title = Native.WindowTitle(hwnd);
        var account = ChatIdentity.AccountOf(ProcessName(Native.ProcessId(hwnd)) ?? "", title);
        var key = $"{hwnd}|{(account.Length > 0 ? account : Regex.Replace(title, @"^\(\d+\)\s*", ""))}";
        lock (pageLock)
        {
            if (!keySeen.TryGetValue(hwnd, out var seen)) keySeen[hwnd] = seen = (key, 0);
            else if (seen.Key != key) keySeen[hwnd] = seen = (key, Stopwatch.GetTimestamp());
            age = seen.At == 0 ? TimeSpan.MaxValue : Stopwatch.GetElapsedTime(seen.At);
        }
        return key;
    }

    static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(250);
    static readonly Dictionary<IntPtr, (string Id, long At)> focusSeen = new();

    /// <summary>Odaktaki sayfa en son ne zaman değişti; <paramref name="afterKey"/>: hesap (başlık) değişiminden sonra mı.</summary>
    static TimeSpan FocusAge(IntPtr hwnd, string pageId, out bool afterKey)
    {
        lock (pageLock)
        {
            if (!focusSeen.TryGetValue(hwnd, out var seen)) focusSeen[hwnd] = seen = (pageId, 0);
            else if (seen.Id != pageId) focusSeen[hwnd] = seen = (pageId, Stopwatch.GetTimestamp());
            afterKey = !keySeen.TryGetValue(hwnd, out var key) || seen.At >= key.At;
            return seen.At == 0 ? TimeSpan.MaxValue : Stopwatch.GetElapsedTime(seen.At);
        }
    }

    /// <summary>Odakla görülen (anahtar → sayfa) eşlemesi, 150 ms arayla iki kez görülünce kalıcılaşır; görüntüyle bulunan hemen.</summary>
    static void Remember(string key, PageDoc page, bool byFocus)
    {
        lock (pageLock)
        {
            if (byFocus)
            {
                if (pending is not { } p || p.Key != key || p.Id != page.Id) { pending = (key, page.Id, Stopwatch.GetTimestamp()); return; }
                if (Stopwatch.GetElapsedTime(p.At) < TimeSpan.FromMilliseconds(150)) return;
                if (pageForKey.TryGetValue(key, out var old) && old.Page.Id == page.Id && old.ByFocus) return;
                // Aynı adlı iki hesap (ör. ikisi de "WhatsApp"): ad hesabı ayırmaz, hafıza bu ad için kullanılmaz.
                if (old is { ByFocus: true } && old.Page.Id != page.Id && Alive(old.Page)) sharedKeys.Add(key);
            }
            if (!sharedKeys.Contains(key))
                foreach (var other in keyForPage.Where(kv => kv.Value == key && kv.Key != page.Id).Select(kv => kv.Key).ToList())
                    keyForPage.Remove(other);
            pageForKey[key] = new Memory(page, byFocus);
            keyForPage[page.Id] = key;
        }
    }

    /// <summary>
    /// Açık sayfa. Önce klavye odağı; odak Ferdium'un kendi kabuğundaysa (kenar çubuğu) ya da başka hesaba ait bilinen
    /// sayfadaysa (hesap geçişi anı) hafıza, isabet testi ve görüntü teyidi. <paramref name="undecided"/>: üst üste sayfalar
    /// var ama hangisinin açık olduğu kesin değil — bu durumda okuma yapılmamalı (gizli hesabın kişisi okunmasın).
    /// </summary>
    public static PageScope? ResolvePage(IntPtr hwnd, AutomationElement root, Rect window, double scale, StringBuilder? trace, out bool undecided)
    {
        undecided = false;
        // WhatsApp masaüstü: kök WebView2'nin kendi penceresi. Odak ve isabet testi uygulama penceresinde kalır (o pencere
        // isabet almaz); tek sayfadır, sayfa doğrudan kökün altında aranır.
        if (ChatContentWindow.For(hwnd) != hwnd && ContentPage(root, window) is { } direct) return direct;
        var rootId = IdOf(root);
        List<PageDoc>? chain = null;
        var foreground = Native.GetForegroundWindow() == hwnd;
        try
        {
            AutomationElement? focused;
            using (DocumentCache.Activate()) focused = AutomationElement.FocusedElement;
            chain = DocsAbove(focused, rootId, window, foreground, out var detached);
            if (detached) trace?.Append("ağaç kopuk (odak) · ");
        }
        catch { }

        if (chain is { Count: >= 2 })
        {
            var key = PageKey(hwnd, out var age);
            var inner = chain[0];
            var focusAge = FocusAge(hwnd, inner.Id, out var focusAfterKey);
            string? known;
            lock (pageLock) keyForPage.TryGetValue(inner.Id, out known);
            // Hesap geçişinde pencere başlığı (servis adı) ve odak birkaç ms arayla, hangisi önce belli olmadan değişir.
            // Odak, bu hesabın bilinen sayfasındaysa hemen; değilse ikisi de oturunca ve odak hesap değişiminden SONRA
            // taşındıysa güvenilir. Odak hesap değişiminden önceki sayfada takılı kaldıysa (yeni hesabın görünümü odak
            // almadı) odağa güvenilmez.
            var settling = age < Settle || focusAge < Settle;
            if (known == key || !settling && focusAfterKey)
            {
                Remember(key, inner, byFocus: true);
                return new PageScope(inner.Doc, inner.Frame, true, 0, "odak");
            }
            if (settling)
            {
                undecided = true;
                trace?.Append("hesap geçişi bekleniyor · ");
                return null;
            }
            trace?.Append("odak eski hesabın sayfasında · ");
            return Decide(hwnd, key, age, NestedPages(chain[1], window), window, scale, rootId, trace, out undecided);
        }
        if (chain is { Count: 1 })
        {
            var nested = NestedPages(chain[0], window);
            if (nested.Count == 0) return new PageScope(chain[0].Doc, chain[0].Frame, false, 1, "odak");
            trace?.Append("odak kabukta · ");
            var key = PageKey(hwnd, out var age);
            return Decide(hwnd, key, age, nested, window, scale, rootId, trace, out undecided);
        }

        // Odak bir sayfada değil (tarayıcının adres çubuğu, sınama penceresi…): sohbet bölmesinde ekranda görünen nokta.
        foreach (var (fx, fy) in new[] { (0.66, 0.5), (0.66, 0.3), (0.5, 0.75) })
        {
            List<PageDoc>? docs = null;
            try
            {
                var point = new Point(window.X + window.Width * fx, window.Y + window.Height * fy);
                // Nokta gerçekten bu pencerenin üstünde mi (kart ya da başka pencere örtmüyor)? Öyleyse kopuk ağaç da kabul.
                var top = Native.GetAncestor(Native.WindowFromPoint(new Native.POINT((int)point.X, (int)point.Y)), 2);
                var ours = foreground && (top == hwnd || top == ChatContentWindow.For(hwnd));
                AutomationElement? hit;
                using (DocumentCache.Activate()) hit = AutomationElement.FromPoint(point);
                docs = DocsAbove(hit, rootId, window, ours, out var detached);
                if (detached) trace?.Append("ağaç kopuk (nokta) · ");
            }
            catch { }
            if (docs is not { Count: > 0 }) continue;
            var nested = NestedPages(docs[^1], window);
            if (docs.Count == 1 && nested.Count == 0) return new PageScope(docs[0].Doc, docs[0].Frame, false, 1, "isabet testi");
            var key = PageKey(hwnd, out var age);
            return Decide(hwnd, key, age, nested, window, scale, rootId, trace, out undecided);
        }
        return null;
    }

    /// <summary>Üst üste sayfalardan açık olanı odak olmadan seçer: hafıza → (isabet testi + görüntü teyidi).</summary>
    static PageScope? Decide(IntPtr hwnd, string key, TimeSpan keyAge, List<PageDoc> pages, Rect window, double scale, string rootId,
        StringBuilder? trace, out bool undecided)
    {
        undecided = false;
        if (pages.Count == 0) return null;
        if (pages.Count == 1) return new PageScope(pages[0].Doc, pages[0].Frame, false, 1, "tek sayfa");
        lock (pageLock)
            if (!sharedKeys.Contains(key) && pageForKey.TryGetValue(key, out var memory) && pages.Any(p => p.Id == memory.Page.Id))
                return new PageScope(memory.Page.Doc, memory.Page.Frame, true, pages.Count, "hafıza");

        // Hesap az önce değiştiyse ekran henüz yeni hesabı çizmemiş olabilir; odak birkaç ms içinde yeni sayfaya geçer.
        if (keyAge < Settle)
        {
            undecided = true;
            trace?.Append("hesap geçişi bekleniyor · ");
            return null;
        }
        // Başlık ve liste okuyucuları aynı anda gelirse pahalı karar (isabet testi + OCR) bir kez yapılır.
        lock (decideLock)
        {
            var revision = ChatSignals.Revision;
            lock (pageLock)
                if (recentGuess is { } g && g.Key == key && g.Revision == revision && Stopwatch.GetElapsedTime(g.At) < TimeSpan.FromSeconds(1.5))
                {
                    undecided = g.Scope is null;
                    trace?.Append("son karar · ");
                    return g.Scope;
                }
            return DecideSlow(hwnd, key, revision, pages, window, scale, rootId, trace, out undecided);
        }
    }

    static readonly object decideLock = new();

    static PageScope? DecideSlow(IntPtr hwnd, string key, int revision, List<PageDoc> pages, Rect window, double scale, string rootId,
        StringBuilder? trace, out bool undecided)
    {
        var (hitId, settled) = WarmHit(pages, window, rootId);
        var heads = pages.Select(p => (Page: p, Head: ScopedHeader(p, scale))).ToList();
        PageScope? scope = null;
        var ocr = OcrMatch(hwnd, heads, out var ocrNote);
        if (ocr is not null)
        {
            Remember(key, ocr, byFocus: false);
            scope = new PageScope(ocr.Doc, ocr.Frame, true, pages.Count, "görüntü teyidi");
        }
        else if (settled && pages.FirstOrDefault(p => p.Id == hitId) is { } hitPage)
            scope = new PageScope(hitPage.Doc, hitPage.Frame, true, pages.Count, "isabet testi (ikinci cevap)");
        var hitPart = hitId is null ? "isabet yok" : settled ? "isabet ikinci cevapta değişti" : "isabet değişmedi";
        if (ocr is not null && hitId is not null) hitPart += ocr.Id == hitId ? " (görüntüyle aynı sayfa)" : " (görüntüden FARKLI sayfa)";
        trace?.Append($"{pages.Count} sayfa, {ocrNote}, {hitPart} · ");
        lock (pageLock) recentGuess = (key, revision, Stopwatch.GetTimestamp(), scope);
        undecided = scope is null;
        return scope;
    }

    /// <summary>
    /// Chromium'un isabet testi ilk soruda yaklaşıktır (z-index'i bilmez); gerçek cevap arka planda hesaplanıp bir sonraki
    /// soruya saklanır. Aynı nokta birkaç kez sorulur; cevap değiştiyse son cevap gerçek (üstteki) sayfadır.
    /// </summary>
    static (string? Id, bool Settled) WarmHit(List<PageDoc> pages, Rect window, string rootId)
    {
        var f = pages[0].Frame;
        var point = new Point(f.X + f.Width * 0.66, f.Y + f.Height * 0.5);
        string? first = null, last = null;
        for (var i = 0; i < 4; i++)
        {
            if (i > 0) Thread.Sleep(30);
            try
            {
                AutomationElement? hit;
                using (DocumentCache.Activate()) hit = AutomationElement.FromPoint(point);
                var docs = DocsAbove(hit, rootId, window);
                var id = docs is { Count: > 0 } ? docs[0].Id : null;
                if (i == 0) first = id;
                last = id;
            }
            catch { }
        }
        return (last, first is not null && last is not null && first != last);
    }

    /// <summary>Ekranda görünen başlık (OCR) hangi sayfanın başlığıyla eşleşiyor? Yalnız TEK eşleşme kabul edilir.</summary>
    static PageDoc? OcrMatch(IntPtr hwnd, List<(PageDoc Page, Head Head)> heads, out string note)
    {
        if (heads.Select(h => h.Head.Key).Distinct().Count() < 2) { note = "başlıklar aynı"; return null; }
        if (heads.Select(h => h.Head.Region).FirstOrDefault(r => r is not null) is not { } region) { note = "başlık yeri yok"; return null; }
        var lines = HeaderOcr.VisibleLines(hwnd, region);
        if (lines is not { Count: > 0 }) { note = "görüntü okunamadı"; return null; }
        var matches = heads.Where(h => HeadMatches(h.Head, lines)).Select(h => h.Page).ToList();
        note = $"görüntüde {matches.Count} eşleşme";
        return matches.Count == 1 ? matches[0] : null;
    }

    static string Digits(string text) => new(text.Where(char.IsDigit).ToArray());
    static string Letters(string text) => new(text.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

    static int Distance(string a, string b)
    {
        var row = Enumerable.Range(0, b.Length + 1).ToArray();
        for (var i = 1; i <= a.Length; i++)
        {
            var previous = row[0];
            row[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var current = row[j];
                row[j] = Math.Min(Math.Min(row[j] + 1, row[j - 1] + 1), previous + (a[i - 1] == b[j - 1] ? 0 : 1));
                previous = current;
            }
        }
        return row[b.Length];
    }

    static bool HeadMatches(Head head, IReadOnlyList<string> lines)
    {
        if (head.Phone is { } phone)
        {
            var digits = Digits(phone);
            return lines.Any(line => Digits(line) is { Length: >= 7 } d && (d.Contains(digits) || Distance(d, digits) <= 1));
        }
        if (head.Name is { } name && Letters(name) is { Length: >= 3 } wanted)
            return lines.Any(line => Letters(line) is var seen && (seen.Contains(wanted) || wanted.Length >= 6 && Distance(seen, wanted) <= 2));
        return false;
    }

    /// <summary>
    /// Kapsamın (yalnız o sayfanın) içinde, verilen alanlara değen öğeleri genişlik öncelikli gezer: alanın dışında kalan
    /// dallar (sohbet listesi, mesajlar) hiç açılmaz. İç içe başka sayfaya girilmez.
    /// </summary>
    static List<Node> Walk(AutomationElement scope, Rect[] areas, int maxExpand, int maxMilliseconds, out bool complete) =>
        Walk(scope, areas, maxExpand, maxMilliseconds, out complete, out _);

    static List<Node> Walk(AutomationElement scope, Rect[] areas, int maxExpand, int maxMilliseconds, out bool complete, out string note)
    {
        var found = new List<Node>();
        var queue = new Queue<(AutomationElement Element, int Depth)>();
        // Boyutsuz düğümler (çerçevesi boş: gizli/kırpılmış öğeler) sona bırakılır: gerçek WhatsApp sayfasında yüzlercesi
        // var ve bütçeyi başlığa ulaşmadan bitiriyorlardı.
        var later = new Queue<(AutomationElement Element, int Depth)>();
        queue.Enqueue((scope, 0));
        var watch = Stopwatch.StartNew();
        var expanded = 0;
        var unsized = 0;
        var clipped = 0;
        while ((queue.Count > 0 || later.Count > 0) && expanded < maxExpand && watch.ElapsedMilliseconds < maxMilliseconds)
        {
            var (node, depth) = queue.Count > 0 ? queue.Dequeue() : later.Dequeue();
            AutomationElementCollection children;
            try { using (WalkCache.Activate()) children = node.FindAll(TreeScope.Children, System.Windows.Automation.Condition.TrueCondition); }
            catch { continue; }
            expanded++;
            foreach (AutomationElement child in children)
            {
                Rect frame;
                string name, id;
                ControlType type;
                bool offscreen;
                try
                {
                    frame = (Rect)child.GetCachedPropertyValue(AutomationElement.BoundingRectangleProperty);
                    name = child.Cached.Name ?? "";
                    type = child.Cached.ControlType;
                    id = child.Cached.AutomationId ?? "";
                    offscreen = child.GetCachedPropertyValue(AutomationElement.IsOffscreenProperty) is true;
                }
                catch { continue; }
                var sized = !frame.IsEmpty && frame.Width > 0 && frame.Height > 0;
                if (sized && !areas.Any(a => a.IntersectsWith(frame))) continue;
                if (type == ControlType.Document) continue;
                // Kırpılmış öğe yalnız toplanır, içine inilmez: gizli yüzlerce düğümlü dallar gezinti bütçesini yiyordu.
                // İçine gerekirse (görünür aday yoksa) ClippedInside küçük bütçeyle iner.
                if (sized && offscreen) { found.Add(new Node(child, frame, name, type, id, Clipped: true)); clipped++; continue; }
                if (sized) found.Add(new Node(child, frame, name, type, id));
                else unsized++;
                if (depth < 64) (sized ? queue : later).Enqueue((child, depth + 1));
            }
        }
        // Tam: alana değen (çerçeveli) her düğüm açıldı. Açılmadan kalan boyutsuz düğümler yalnız izde belirtilir.
        complete = queue.Count == 0;
        note = $"{expanded} açılım{(unsized > 0 ? $", {unsized} boyutsuz" : "")}{(clipped > 0 ? $", {clipped} ekran dışı" : "")}"
            + $"{(complete && later.Count > 0 ? $" ({later.Count} boyutsuz açılmadı)" : "")}";
        return found;
    }

    /// <summary>Kırpılmış kutuların içindeki öğeler (yalnız başlıkta görünür aday yoksa): en çok 3 kat, 24 açılım, 120 ms.</summary>
    static List<Node> ClippedInside(List<Node> boxes, Rect band)
    {
        var result = new List<Node>();
        var queue = new Queue<(AutomationElement Element, int Hops)>(boxes.Select(b => (b.Element, 0)));
        var watch = Stopwatch.StartNew();
        var expanded = 0;
        while (queue.Count > 0 && expanded < 24 && watch.ElapsedMilliseconds < 120)
        {
            var (node, hops) = queue.Dequeue();
            AutomationElementCollection children;
            try { using (WalkCache.Activate()) children = node.FindAll(TreeScope.Children, System.Windows.Automation.Condition.TrueCondition); }
            catch { continue; }
            expanded++;
            foreach (AutomationElement child in children)
            {
                Rect frame;
                string name, id;
                ControlType type;
                try
                {
                    frame = (Rect)child.GetCachedPropertyValue(AutomationElement.BoundingRectangleProperty);
                    name = child.Cached.Name ?? "";
                    type = child.Cached.ControlType;
                    id = child.Cached.AutomationId ?? "";
                }
                catch { continue; }
                if (type == ControlType.Document) continue;
                var sized = !frame.IsEmpty && frame.Width > 0 && frame.Height > 0;
                if (sized && !band.IntersectsWith(frame)) continue;
                if (sized) result.Add(new Node(child, frame, name, type, id, Clipped: true));
                if (hops + 1 < 3) queue.Enqueue((child, hops + 1));
            }
        }
        return result;
    }

    /// <summary>
    /// Başlık, YALNIZ verilen sayfanın içinde: sohbet bölmesinin sol kenarı (WhatsApp'ın "main" bölmesi ya da yazı kutusu)
    /// bulunur, başlık şeridinde numara (yoksa kişi adı) aranır. Nokta sorusu kullanılmaz.
    /// Şerit, başlığın GERÇEK alt kenarında biter (başlık kutusu ya da hemen altından başlayan mesaj alanı): sayfa küçültülmüş
    /// (yakınlaştırma &lt; %100) olunca sabit 72 px şerit başlığın altındaki "Bugün" gün ayırıcısını ve "Engelle" düğmesini
    /// de alıyordu; bunlar kişi adı sanılıyordu (EFE, 3.4.0).
    /// </summary>
    static Head ScopedHeader(PageDoc page, double scale)
    {
        var f = page.Frame;
        var top = new Rect(f.X + f.Width * 0.2, f.Y, f.Width * 0.8, 72 * scale);
        var bottom = new Rect(f.X + f.Width * 0.5, Math.Max(f.Y, f.Bottom - 90 * scale), f.Width * 0.5, Math.Min(f.Height, 90 * scale));
        var watch = Stopwatch.StartNew();
        // Önce yalnız başlık şeridi gezilir; sohbet bölmesi ("main") orada bulunursa yazı kutusu alanına hiç inilmez —
        // gezinti bütçesi başlığa kalır (yarım kalan gezinti başlığı kaçırıp altındaki yazıyı ad sanıyordu).
        var nodes = Walk(page.Doc, [top], 700, 450, out var complete, out var walkNote);

        double? paneLeft = null;
        var source = "tahmin";
        foreach (var n in nodes)
            if (n.AutomationId == "main" && n.Frame.Width > f.Width * 0.3 && n.Frame.X > f.X + f.Width * 0.15)
            { paneLeft = n.Frame.X; source = "sohbet bölmesi"; break; }
        if (paneLeft is null)
        {
            Rect? composer = null;
            foreach (var n in Walk(page.Doc, [bottom], 400, 250, out _))
                if (!n.Clipped && n.Type == ControlType.Edit && n.Frame.Width > 160 * scale && n.Frame.Height is > 20 and < 160
                    && n.Frame.X > f.X + f.Width * 0.2 && n.Frame.Width < f.Width * 0.85 && n.Frame.Y + n.Frame.Height / 2 > f.Y + f.Height * 0.6
                    && (composer is null || n.Frame.Width > composer.Value.Width))
                    composer = n.Frame;
            if (composer is { } box) { paneLeft = Math.Max(f.X + f.Width * 0.22, box.X - 140 * scale); source = "yazı kutusu"; }
        }
        var left = paneLeft ?? f.X + f.Width * 0.30;
        var headerBottom = HeaderBottom(nodes, f, left, scale, out var bottomHow);
        var bandHeight = headerBottom is { } hb ? Math.Clamp(hb - f.Y, 20, 100 * scale) : 72 * scale;
        var band = new Rect(left, f.Y, Math.Max(10, f.Right - left), bandHeight);
        var region = f.Right - left >= 120 * scale
            ? new Rect(left, f.Y + 4 * scale, Math.Min(f.Right, left + 430 * scale) - left, Math.Max(16, Math.Min(56 * scale, bandHeight - 6 * scale)))
            : (Rect?)null;

        string? phone = null, commaName = null, firstText = null, wideButton = null;
        Node? phoneNode = null, nameNode = null;
        var wideWidth = 0.0;
        // Kişi adı olabilecek başlık düğmesi geniştir (adı içeren bilgi düğmesi). Sağdaki eylem düğmeleri ("Görüntülü arama",
        // "Listeye ekle", 40–74 px) ad değildir: başlık yazısı sıkışınca en geniş düğme onlardan biri kalıyordu (EFE, 3.4.1).
        var minNameButton = Math.Max(120 * scale, band.Width * 0.3);
        var inBand = 0;
        var skipped = 0;
        foreach (var n in nodes)
        {
            if (n.Clipped || n.Name.Length == 0 || !Inside(band, n.Frame)) continue;
            inBand++;
            var subject = ChatHeader.Subject(n.Name);
            var found = PaydaPhone.Detect(subject) ?? (n.Type == ControlType.Text ? null : LeadingPhone(subject));
            if (found is not null)
            {
                if (phone is null) { phone = found; phoneNode = n; }
                // Değişiklik sondası için düz metin öğesi yeğlenir (düğmenin adı "yazıyor…" ile değişir).
                if (n.Type == ControlType.Text && PaydaPhone.Canonical(found) == PaydaPhone.Canonical(phone)) { phoneNode = n; break; }
                continue;
            }
            if (phone is not null) continue;
            if (ChatHeader.NotAName(subject)) { skipped++; continue; }
            if (n.Type == ControlType.Button)
            {
                if (commaName is null && n.Name.Contains(',') && LooksLikeName(subject)) commaName = subject;
                if (n.Frame.Width >= minNameButton && n.Frame.Width > wideWidth) { wideWidth = n.Frame.Width; wideButton = WithoutStatus(subject); }
            }
            if (firstText is null && n.Type == ControlType.Text && LooksLikeName(subject)) { firstText = subject; nameNode = n; }
        }
        // Görünür başlık yazısı yoksa kırpılmış (ekran dışı) başlık yazısı: dar sohbet sütununda (Ferdium'da liste + sohbet
        // 752 px) eylem düğmeleri yeri doldurunca WhatsApp adı/numarayı sıfır genişliğe sıkıştırır; yazı ağaçta durur.
        string? clippedName = null;
        Node? clippedNameNode = null;
        var clippedNote = "";
        void ScanClipped(IEnumerable<Node> candidates)
        {
            foreach (var n in candidates)
            {
                if (n.Type != ControlType.Text || n.Name.Length == 0 || !Inside(band, n.Frame)) continue;
                var subject = ChatHeader.Subject(n.Name);
                if (PaydaPhone.Detect(subject) is { } clippedPhone) { phone = clippedPhone; phoneNode = n; clippedNote = " · numara kırpılmış başlık yazısında"; return; }
                if (clippedName is null && LooksLikeName(subject)) { clippedName = subject; clippedNameNode = n; }
            }
        }
        if (phone is null && firstText is null && commaName is null)
        {
            var clippedInBand = nodes.Where(n => n.Clipped && band.IntersectsWith(n.Frame)).ToList();
            ScanClipped(clippedInBand);
            if (phone is null && clippedName is null && clippedInBand.Where(n => n.Type != ControlType.Text).ToList() is { Count: > 0 } boxes)
                ScanClipped(ClippedInside(boxes, band));
        }
        if (phone is null && clippedName is not null) clippedNote = " · ad kırpılmış başlık yazısında";
        var trace = $"kapsamlı okuma · bölme {source} · başlık altı {bottomHow} · {nodes.Count} öğe, {walkNote}{(complete ? "" : " (yarım)")} · " +
            $"şeritte {inBand}{(skipped > 0 ? $" ({skipped} gün/düğme yazısı atlandı)" : "")}{clippedNote} · {watch.ElapsedMilliseconds} ms ";
        if (phone is not null)
            return new Head(phone, null, phoneNode?.Element, phoneNode?.Name, region, complete, trace, f.Y + bandHeight);
        var name = commaName ?? firstText ?? clippedName ?? (wideButton is { Length: > 0 } w && LooksLikeName(w) ? w : null);
        var probeNode = name is null ? null : name == firstText ? nameNode : name == clippedName ? clippedNameNode : null;
        return new Head(null, name, probeNode?.Element, probeNode?.Name, region, complete, trace, f.Y + bandHeight);
    }

    /// <summary>
    /// Başlığın alt kenarı (ekran pikseli): sohbet sütununun en üstündeki, sütun genişliğinde ve başlık yüksekliğindeki kutu
    /// (WhatsApp'ın &lt;header&gt;'ı) ya da başlığın hemen altından başlayan uzun mesaj alanı. Bulunamazsa null.
    /// </summary>
    static double? HeaderBottom(List<Node> nodes, Rect page, double left, double scale, out string how)
    {
        double? header = null, conversation = null;
        foreach (var n in nodes)
        {
            if (n.Clipped) continue;
            var r = n.Frame;
            // Sohbet sütunu: sayfanın sağ kenarına dayanır, sol kenarı listenin sağında.
            // (Sol kenar tahminse — "main" bulunamadı, yazı kutusundan — 120 px pay.)
            if (r.Right < page.Right - 10 * scale || r.Left < page.X + page.Width * 0.15 || r.Left > left + 120 * scale
                || r.Width < Math.Max(page.Width * 0.3, (page.Right - Math.Max(left, r.Left)) * 0.85)) continue;
            if (Math.Abs(r.Top - page.Top) <= 6 * scale && r.Height >= 24 && r.Height <= 100 * scale)
                header = Math.Max(header ?? 0, r.Bottom);
            else if (r.Top > page.Top + 24 && r.Top < page.Top + 110 * scale && r.Height >= 120 * scale)
                conversation = Math.Min(conversation ?? double.MaxValue, r.Top);
        }
        if (header is { } h && conversation is { } c) { how = "kutu+mesaj alanı"; return Math.Min(h, c); }
        if (header is { } onlyHeader) { how = "başlık kutusu"; return onlyHeader; }
        if (conversation is { } onlyConversation) { how = "mesaj alanı"; return onlyConversation; }
        how = "bulunamadı (72 px)";
        return null;
    }
}
