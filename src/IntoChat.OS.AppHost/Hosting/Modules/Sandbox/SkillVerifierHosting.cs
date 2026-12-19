using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Dotnet;
using IntoChat.Aspire.Hosting;

namespace IntoChat.OS.Aspire.Hosting;

internal static class SkillVerifierHosting
{
    private const string LegacyResourceName = "sandbox-skill-verifier";
    private const string SkillVerifierProject = "src/IntoChat.OS.SkillVerifier/IntoChat.OS.SkillVerifier.csproj";

    internal static IResourceBuilder<DotnetProjectResource>? Create(
        IntoChatOSBuilder brain,
        string repoRoot,
        IResourceBuilder<ContainerResource> sandbox,
        string enrollKey)
    {
        var projectPath = Path.Combine(repoRoot, SkillVerifierProject);
        if (!File.Exists(projectPath))
        {
            return null;
        }

        var name = brain.ChildName(SandboxModuleHosting.ModuleName, "skill-verifier", LegacyResourceName);
        var verifier = AspireModuleHosting.OnDynamicPorts(
            brain.ApplicationBuilder.AddDotnetProject(name, projectPath));
        return verifier
            .WithHttpHealthCheck("/health", endpointName: "http")
            .WithEnvironment("SANDBOX_ENROLL_KEY", enrollKey)
            .WithEnvironment("SANDBOX_URL", sandbox.GetEndpoint("http"))
            .WithParentRelationship(brain.GetOrAddModuleNode(SandboxModuleHosting.ModuleName));
    }
}
