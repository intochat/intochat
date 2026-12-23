namespace IntoChat.Software.Artcraft.Photocraft;

[SoftwarePackage("artcraft", "photocraft", "1.0.0")]
public sealed class PhotocraftPackage : ISoftware
{
    public static SoftwareDescriptor Descriptor => new(new SoftwareId("artcraft", "photocraft"), "1.0.0")
    {
        Title = "PhotoCraft",
        Description = "Layered raster image editor exposed over MCP for non-destructive adjustments, masks, and exports.",
        Isolation = SoftwareIsolation.OsNativeSandbox,
        AllowOsNativeFallback = true,
        OciImage = "ghcr.io/intochat/artcraft-photocraft:latest",
        Hosting = new SoftwareHosting(
            ResourceName: "photocraft",
            Endpoints: [new("http", TargetPort: 8080)],
            ExplicitStart: true),
        Mcp = SoftwareMcp.Stdio("photocraft", ["--mcp"]),
        ProvidesNeuronAliases = ["IPhotoCraft"],
        Scripts = ["scripts/photo.cs"],
        Knowledge = ["knowledge/synapses.json"],
    };
}
