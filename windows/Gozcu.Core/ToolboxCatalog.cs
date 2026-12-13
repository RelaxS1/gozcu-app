using System.Text.Json;

namespace Gozcu.Core;

public sealed record ToolboxLayout(
    double WindowWidth, double WindowHeight, double MinimumWidth, double MinimumHeight,
    double SidebarWidth, double PagePadding, double CardSize, double CardWidth, double Gap, double Radius,
    string Background, string Sidebar, string Card, string Border, string Selection, string Text, string Secondary,
    string Subheading, string Subtitle);

public sealed record ToolboxTool(string Id, string Title, string? Detail, string Tint, double[][] Lines);

public sealed record VirtualCameraStep(string Title, string Mac, string Windows);

public sealed record VirtualCameraProfile(string Summary, string Details, string Download,
    string Player, string MacInstaller, string WindowsInstaller,
    VirtualCameraStep[] Steps, string[] InputArguments, string[] OutputArguments)
{
    public string[] Arguments(string input, string output) =>
        [.. InputArguments, "-i", input, .. OutputArguments, output];
}

public sealed record ToolboxCatalog(ToolboxLayout Layout, ToolboxTool[] Tools, VirtualCameraProfile VirtualCamera)
{
    public static ToolboxCatalog Shared { get; } = Load();

    static ToolboxCatalog Load()
    {
        using var stream = typeof(ToolboxCatalog).Assembly.GetManifestResourceStream("Gozcu.Toolbox.json")
            ?? throw new InvalidDataException("Toolbox.json Gözcü paketinde bulunamadı.");
        return JsonSerializer.Deserialize<ToolboxCatalog>(stream, new JsonSerializerOptions(JsonSerializerDefaults.Web))
            ?? throw new InvalidDataException("Toolbox.json okunamadı.");
    }
}
