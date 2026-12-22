using IntoChat.Software;

namespace IntoChat.Software.Artcraft.Gridcraft;

[SoftwarePackage("artcraft", "gridcraft", "1.0.0")]
public sealed class GridcraftPackage : ISoftware
{
    public static SoftwareDescriptor Descriptor => new(new SoftwareId("artcraft", "gridcraft"), "1.0.0")
    {
        Title = "GridCraft",
        Description = "Spreadsheet engine and MCP server for Excel-compatible workbooks, formulas, and pivot analysis.",
        Isolation = SoftwareIsolation.OsNativeSandbox,
        AllowOsNativeFallback = true,
        Mcp = SoftwareMcp.Stdio("gridcraft", ["--mcp"]),
        ProvidesNeuronAliases = ["IGridCraft"],
        Scripts = ["scripts/grid.cs"],
        Knowledge = ["knowledge/synapses.json"],
    };
}
