using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices.WindowsRuntime;
using Gozcu.Core;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace Gozcu.App;

internal static class HeaderOcr
{
    static bool IsVisible(IntPtr hwnd, Rectangle area)
    {
        if (Native.GetForegroundWindow() != hwnd || !Native.GetWindowRect(hwnd, out var bounds)
            || area.Left < bounds.Left || area.Top < bounds.Top || area.Right > bounds.Right || area.Bottom > bounds.Bottom)
            return false;
        foreach (var x in new[] { area.Left, area.Left + area.Width / 2, area.Right - 1 })
            foreach (var y in new[] { area.Top, area.Top + area.Height / 2, area.Bottom - 1 })
            {
                var hit = Native.WindowFromPoint(new Native.POINT(x, y));
                if (hit != hwnd && Native.GetAncestor(hit, 2) != hwnd) return false;
            }
        return true;
    }

    internal static async Task<string?> SuggestAsync(IntPtr hwnd, System.Windows.Rect bounds, Func<bool> isCurrent)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041)) return null;
        try
        {
            return await Task.Run(async () =>
            {
                var area = Rectangle.FromLTRB((int)Math.Ceiling(bounds.Left), (int)Math.Ceiling(bounds.Top),
                    (int)Math.Floor(bounds.Right), (int)Math.Floor(bounds.Bottom));
                if (area.Width is < 80 or > 2500 || area.Height is < 24 or > 300 || !isCurrent() || !IsVisible(hwnd, area))
                    return null;
                using var bitmap = new Bitmap(area.Width, area.Height, PixelFormat.Format32bppArgb);
                using (var graphics = Graphics.FromImage(bitmap))
                    graphics.CopyFromScreen(area.Location, Point.Empty, area.Size);
                if (!isCurrent() || !IsVisible(hwnd, area)) return null;
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                var suggestion = await RecognizeAsync(bitmap, timeout.Token).ConfigureAwait(false);
                return isCurrent() ? suggestion : null;
            }).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            Log.Write("başlık OCR: " + e.GetType().Name);
            return null;
        }
    }

    internal static async Task<string?> RecognizeAsync(Bitmap bitmap, CancellationToken token)
    {
        var engine = OcrEngine.TryCreateFromUserProfileLanguages()
            ?? OcrEngine.AvailableRecognizerLanguages.Select(OcrEngine.TryCreateFromLanguage).FirstOrDefault(x => x is not null);
        if (engine is null) return null;
        using var png = new MemoryStream();
        bitmap.Save(png, ImageFormat.Png);
        using var stream = new InMemoryRandomAccessStream();
        await stream.WriteAsync(png.ToArray().AsBuffer()).AsTask(token).ConfigureAwait(false);
        stream.Seek(0);
        var decoder = await BitmapDecoder.CreateAsync(stream).AsTask(token).ConfigureAwait(false);
        using var pixels = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore)
            .AsTask(token).ConfigureAwait(false);
        var result = await engine.RecognizeAsync(pixels).AsTask(token).ConfigureAwait(false);
        return PaydaPhone.SuggestFromHeader(result.Lines.Select(line => line.Text));
    }
}
