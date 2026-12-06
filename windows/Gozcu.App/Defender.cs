namespace Gozcu.App;

/// <summary>
/// Windows Defender, Engelsiz Erişim'in motorunu (zapret winws.exe / WinDivert sürücüsü) bilinen bir YANLIŞ ALARMLA
/// (HackTool/PUA türü) karantinaya alabilir — bunlar meşru, açık kaynak araçlar, içlerinde zararlı bir şey yok.
/// Kullanıcı sayfada "Aç"a basınca, yönetici adımı YALNIZ Gözcü'nün kendi motor klasörü (Program Files\Gozcu\Erisim)
/// için bir Defender tarama istisnası ekler; başka hiçbir klasöre dokunmaz, Defender'ı ya da başka bir antivirüsü KAPATMAZ.
/// Kapat ve Kaldır bu istisnayı siler. Komutlar yalnız yönetici adımında (AccessAdmin) çağrılır.
/// </summary>
public static class Defender
{
    public enum State { Active, Inactive, ThirdParty, Unknown }

    /// <summary>
    /// Microsoft Defender durumu. Active = Defender birincil ve gerçek zamanlı koruma açık (klasör istisnası işe yarar).
    /// ThirdParty = başka bir antivirüs birincil (Defender pasif). Inactive/Unknown = Defender yok ya da koruma kapalı.
    /// </summary>
    public static (State State, string Detail) Status()
    {
        var (code, output) = Ps("try { $s = Get-MpComputerStatus -ErrorAction Stop; \"$($s.RealTimeProtectionEnabled)|$($s.AMRunningMode)\" } catch { 'yok' }");
        var text = output.Trim();
        if (code != 0 || text.Length == 0 || text.Equals("yok", StringComparison.OrdinalIgnoreCase))
            return (State.Unknown, "Windows Defender durumu okunamadı (başka bir güvenlik yazılımı olabilir)");
        var parts = text.Split('|');
        var realtime = parts[0].Trim().Equals("True", StringComparison.OrdinalIgnoreCase);
        var mode = parts.Length > 1 ? parts[1].Trim() : "";
        // "Normal" dışındaki mod (Passive, SxS Passive Mode, EDR Block Mode…) başka bir antivirüsün birincil olduğunu gösterir.
        if (mode.Length > 0 && !mode.Equals("Normal", StringComparison.OrdinalIgnoreCase))
            return (State.ThirdParty, $"Microsoft Defender birincil değil (mod: {mode}); başka bir antivirüs etkin olabilir");
        return realtime
            ? (State.Active, "Microsoft Defender etkin")
            : (State.Inactive, "Microsoft Defender gerçek zamanlı koruması kapalı");
    }

    /// <summary>Verilen klasör Defender tarama istisnasında mı?</summary>
    public static bool HasExclusion(string path)
    {
        var (code, output) = Ps($"[bool]((Get-MpPreference -ErrorAction Stop).ExclusionPath -contains {Lit(path)})");
        return code == 0 && output.Trim().Equals("True", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Yalnız verilen klasör için istisna ekler (zaten varsa dokunmaz). true = eklendi ya da zaten vardı.</summary>
    public static bool AddExclusion(string path)
    {
        if (HasExclusion(path)) return true;
        Ps($"Add-MpPreference -ExclusionPath {Lit(path)} -ErrorAction Stop");
        return HasExclusion(path);
    }

    /// <summary>Verilen klasörün istisnasını siler (yoksa bir şey yapmaz). true = artık istisnada değil.</summary>
    public static bool RemoveExclusion(string path)
    {
        if (!HasExclusion(path)) return true;
        Ps($"Remove-MpPreference -ExclusionPath {Lit(path)} -ErrorAction SilentlyContinue");
        return !HasExclusion(path);
    }

    /// <summary>PowerShell tek tırnak değişmezi (yol içinde tek tırnak varsa iki tırnağa kaçar).</summary>
    static string Lit(string path) => "'" + path.Replace("'", "''") + "'";

    static (int Code, string Output) Ps(string command) =>
        AccessAdmin.Run("powershell.exe", $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command \"{command}\"", 40);
}
