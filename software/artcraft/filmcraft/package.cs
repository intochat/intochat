using IntoChat.Software;

namespace IntoChat.Software.Artcraft.Filmcraft;

[SoftwarePackage("artcraft", "filmcraft", "1.0.0")]
public sealed class FilmcraftPackage : ISoftware
{
    public static SoftwareDescriptor Descriptor => new(new SoftwareId("artcraft", "filmcraft"), "1.0.0")
    {
        Title = "FilmCraft",
        Description = "Non-linear timeline video editor exposed over MCP for sequence inspection, cuts, and preview rendering.",
        Isolation = SoftwareIsolation.OsNativeSandbox,
        AllowOsNativeFallback = true,
        Mcp = SoftwareMcp.Stdio("filmcraft", ["--mcp"]),
        ProvidesNeuronAliases = ["IFilmCraft"],
        Scripts = ["scripts/film.cs"],
        Knowledge = ["knowledge/synapses.json"],
    };
}
