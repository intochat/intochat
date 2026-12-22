using IntoChat.Software;

namespace IntoChat.Software.Github.Github;

[SoftwarePackage("github", "github", "1.0.0")]
public sealed class GitHubPackage : ISoftware
{
    public static SoftwareDescriptor Descriptor => new(new SoftwareId("github", "github"), "1.0.0")
    {
        Title = "GitHub",
        Description = "GitHub MCP integration with pull-request review scripts and SNI-allowlisted egress.",
        Isolation = SoftwareIsolation.SandboxScript,
        AllowOsNativeFallback = true,
        Mcp = SoftwareMcp.Http(
            "https://api.githubcopilot.com/mcp/",
            new Dictionary<string, string> { ["GITHUB_TOKEN"] = "vault:github/token" }),
        ProvidesNeuronAliases = ["IGitHubWorkspace"],
        Scripts = ["scripts/github-pr.cs"],
        AllowedEgressSniHosts = ["api.github.com", "api.githubcopilot.com"],
    };
}
