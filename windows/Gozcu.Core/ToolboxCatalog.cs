using System.Text.Json;

namespace Gozcu.Core;

public sealed record ToolboxLayout(
    double WindowWidth, double WindowHeight, double MinimumWidth, double MinimumHeight,
    double SidebarWidth, double PagePadding, double CardSize, double CardWidth, double Gap, double Radius,
    string Background, string Sidebar, string Card, string Border, string Selection, string Text, string Secondary,
    string Subheading, string Subtitle);

public sealed record ToolboxTool(string Id, string Title, string? Detail, string Tint, double[][] Lines);

public sealed record ToolboxCatalog(ToolboxLayout Layout, ToolboxTool[] Tools)
{
    /// <summary>
    /// Mac ile ortak listede olup Windows'ta İSTENMEYEN araçlar (sahip, 2026-12-06: "Windows'ta Görev Yöneticisi istemiyorum").
    /// Mac'teki liste değişmez.
    /// </summary>
    public static readonly string[] HiddenOnWindows = ["tasks", "awake", "masa"];

    public static ToolboxCatalog Shared { get; } = Load();

    static ToolboxCatalog Load()
    {
        using var stream = typeof(ToolboxCatalog).Assembly.GetManifestResourceStream("Gozcu.Toolbox.json")
            ?? throw new InvalidDataException("Toolbox.json Gözcü paketinde bulunamadı.");
        var catalog = JsonSerializer.Deserialize<ToolboxCatalog>(stream, new JsonSerializerOptions(JsonSerializerDefaults.Web))
            ?? throw new InvalidDataException("Toolbox.json okunamadı.");
        return catalog with { Tools = catalog.Tools.Where(t => !HiddenOnWindows.Contains(t.Id)).ToArray() };
    }
}
