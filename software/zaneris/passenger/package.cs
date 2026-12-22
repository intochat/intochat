using IntoChat.Software;

namespace IntoChat.Software.Zaneris.Passenger;

[SoftwarePackage("zaneris", "passenger", "1.0.0")]
public sealed class PassengerPackage : ISoftware
{
    public static SoftwareDescriptor Descriptor => new(new SoftwareId("zaneris", "passenger"), "1.0.0")
    {
        Title = "Passenger IDE",
        Description = "Semantic C# and multi-language IDE exposed over MCP for symbol search, usages, diagnostics, refactoring, and builds.",
        Isolation = SoftwareIsolation.DevContainer,
        AllowOsNativeFallback = true,
        Mcp = SoftwareMcp.Stdio("passenger", ["--mcp"]),
        ProvidesNeuronAliases = ["IPassengerIde"],
        Scripts = ["scripts/engineering.cs"],
        Knowledge = ["knowledge/synapses.json"],
    };
}
