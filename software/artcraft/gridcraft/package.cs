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
        OciImage = "ghcr.io/intochat/artcraft-gridcraft:latest",
        Hosting = new SoftwareHosting(
            ResourceName: "gridcraft",
            Endpoints: [new("http", TargetPort: 8080)],
            ExplicitStart: true),
        Mcp = SoftwareMcp.Stdio("gridcraft", ["--mcp"]),
        ProvidesNeuronAliases = ["IGridCraft"],
        Scripts = ["scripts/grid.cs"],
        Knowledge = ["knowledge/synapses.json"],
    };
}
