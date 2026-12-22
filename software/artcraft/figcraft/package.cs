using IntoChat.Software;

namespace IntoChat.Software.Artcraft.Figcraft;

[SoftwarePackage("artcraft", "figcraft", "1.0.0")]
public sealed class FigcraftPackage : ISoftware
{
    public static SoftwareDescriptor Descriptor => new(new SoftwareId("artcraft", "figcraft"), "1.0.0")
    {
        Title = "FigCraft",
        Description = "Vector and UI design studio exposed over MCP for component frames, tokens, and SVG export.",
        Isolation = SoftwareIsolation.OsNativeSandbox,
        AllowOsNativeFallback = true,
        Mcp = SoftwareMcp.Stdio("figcraft", ["--mcp"]),
        ProvidesNeuronAliases = ["IFigCraft"],
        Scripts = ["scripts/fig.cs"],
        Knowledge = ["knowledge/synapses.json"],
    };
}
