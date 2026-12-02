namespace Gozcu.Core;

public enum CardCorner { TopLeft, TopRight, BottomLeft, BottomRight }

/// <summary>
/// Müşteri kartının yeri: ekranın bir KÖŞESİNE bağlı uzaklık. Kart büyüyüp küçülse de bağlı olduğu köşe yerinde kalır
/// (üst köşede aşağı, alt köşede yukarı uzar), böylece kart "yer değiştirip durmaz". Sürükleyip bırakınca en yakın
/// köşeye bağlanır; kenara <see cref="Snap"/> kadar yaklaşmışsa kenara oturur. Mac'teki CardPlacement ile aynı kural.
/// Koordinatlar: alan (ekranın kullanılabilir bölümü) içinde, sol üstten aşağı doğru.
/// </summary>
public sealed record CardPlacement(CardCorner Corner, double Dx, double Dy, string? Screen)
{
    public const double Margin = 12;
    public const double Snap = 48;
    public static CardPlacement Standard { get; } = new(CardCorner.TopRight, Margin, Margin, null);

    public bool IsLeft => Corner is CardCorner.TopLeft or CardCorner.BottomLeft;
    public bool IsTop => Corner is CardCorner.TopLeft or CardCorner.TopRight;

    /// <summary>Kartın alan içindeki sol üst noktası. Kart alandan büyükse üstü/solu görünür kalır.</summary>
    public (double X, double Y) Origin(double cardWidth, double cardHeight, double areaWidth, double areaHeight)
    {
        var x = IsLeft ? Dx : areaWidth - cardWidth - Dx;
        var y = IsTop ? Dy : areaHeight - cardHeight - Dy;
        return (Clamp(x, Math.Max(0, areaWidth - cardWidth)), Clamp(y, Math.Max(0, areaHeight - cardHeight)));
    }

    /// <summary>Sürükleyip bırakılan kartın yeni yeri. Boşluklar kartın alan kenarlarına uzaklığıdır (taşmışsa eksi).</summary>
    public static CardPlacement Dropped(double left, double top, double right, double bottom, string? screen)
    {
        var corner = (left <= right, top <= bottom) switch
        {
            (true, true) => CardCorner.TopLeft,
            (false, true) => CardCorner.TopRight,
            (true, false) => CardCorner.BottomLeft,
            _ => CardCorner.BottomRight,
        };
        var horizontal = corner is CardCorner.TopLeft or CardCorner.BottomLeft ? left : right;
        var vertical = corner is CardCorner.TopLeft or CardCorner.TopRight ? top : bottom;
        return new CardPlacement(corner, Settle(horizontal), Settle(vertical), screen);
    }

    /// <summary>Kenara yakınsa (ya da taşmışsa) kenar payına oturur; değilse olduğu yerde kalır (tam piksel).</summary>
    static double Settle(double gap) => gap < Snap ? Margin : Math.Round(gap, MidpointRounding.AwayFromZero);

    static double Clamp(double value, double upper) => Math.Min(Math.Max(value, 0), upper);
}
