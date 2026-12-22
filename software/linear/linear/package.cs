using IntoChat.Software;

namespace IntoChat.Software.Linear.Linear;

[SoftwarePackage("linear", "linear", "1.0.0")]
public sealed class LinearPackage : ISoftware
{
    public static SoftwareDescriptor Descriptor => new(new SoftwareId("linear", "linear"), "1.0.0")
    {
        Title = "Linear",
        Description = "Linear MCP integration with declarative IntoChat.UI issue board and SNI-allowlisted egress.",
        Isolation = SoftwareIsolation.SandboxScript,
        AllowOsNativeFallback = true,
        Mcp = SoftwareMcp.Http(
            "https://mcp.linear.app/mcp",
            new Dictionary<string, string> { ["LINEAR_API_KEY"] = "vault:linear/api-key" }),
        ProvidesNeuronAliases = ["ILinearWorkspace"],
        Scripts = ["scripts/linear-app.cs"],
        AllowedEgressSniHosts = ["api.linear.app", "mcp.linear.app"],
    };
}
