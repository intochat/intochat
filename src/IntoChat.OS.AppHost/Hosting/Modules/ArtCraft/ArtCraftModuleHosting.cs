using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using DigitalBrain.Modules.Configuration;
using DigitalBrain.Modules.Options;
using IntoChat.OS.Aspire.Hosting;
using IntoChat.OS.Host.Configuration;

namespace IntoChat.OS.Modules.ArtCraft.Aspire.Hosting;

/// <summary>
/// Provisions the unified ArtCraft MCP suite container (<c>os-artcraft-mcp</c>) hosting all 15 headless ArtCraft CLIs
/// behind <c>mcp-proxy --named-server-config</c> on port <c>8000</c> (<c>/servers/{studio}/mcp</c>).
/// WASM web studios are served directly by the OS Kernel under <c>/artcraft/{studio}/*</c> with zero web containers.
/// </summary>
public sealed class ArtCraftModuleHosting : ModuleHosting<ArtCraftModule>
{
    public const string ModuleName = "artcraft";
    public const string PrebuiltRegistry = "ghcr.io/intochat";
    public const string SuiteImageName = "os-artcraft-mcp";
    public const string DefaultTag = "v1.0.0";
    private const string LegacyResourceName = "artcraft-mcp";

    public override void Configure(IntoChatOSBuilder brain)
    {
        ArgumentNullException.ThrowIfNull(brain);
        var options = brain.GetModuleConfiguration(ModuleName).GetModuleOptions<ArtCraftModuleOptions>(ModuleName);
        if (!options.Host) { return; }

        var name = brain.ShowsShortNames
            ? brain.ChildName(ModuleName, "mcp", LegacyResourceName)
            : brain.ResourceName("artcraft-mcp");
        var mcp = CreateContainer(brain, options, name)
            .WithHttpEndpoint(targetPort: 8000, name: "mcp", isProxied: false)
            .WithHttpHealthCheck("/status", endpointName: "mcp")
            .WithLifetime(ContainerLifetime.Persistent)
            .WithParentRelationship(brain.GetOrAddModuleNode(ModuleName));

        if (brain.Profile is { } profile && !string.IsNullOrWhiteSpace(profile.Home))
        {
            var hostHome = OperatingSystemHosting.KernelHome(brain, profile);
            Directory.CreateDirectory(hostHome);
            mcp.WithBindMount(hostHome, ArtCraftWorkspaceMount.DefaultMountRoot);
        }
        else
        {
            mcp.WithVolume("intochat-os-artcraft-work", ArtCraftWorkspaceMount.DefaultMountRoot);
        }

        if (options.ExplicitStartAll)
        {
            mcp.WithExplicitStart();
        }

        brain.AddProjection(new ArtCraftKernelProjection(mcp));
    }

    public static string ResolveDockerContext(string appHostDirectory)
    {
        if (RepositoryRoot.Find() is { } repoRoot)
        {
            var inRepo = Path.Combine(repoRoot, "src", "IntoChat.OS.AppHost", "Hosting", "Modules", "ArtCraft", "docker");
            if (Directory.Exists(inRepo)) { return inRepo; }
        }

        var shipped = Path.Combine(AppContext.BaseDirectory, "Hosting", "Modules", "ArtCraft", "docker");
        return Directory.Exists(shipped)
            ? shipped
            : Path.GetFullPath(Path.Combine(appHostDirectory, "Hosting", "Modules", "ArtCraft", "docker"));
    }

    private static IResourceBuilder<ContainerResource> CreateContainer(IntoChatOSBuilder brain, ArtCraftModuleOptions options, string name)
    {
        if (string.IsNullOrWhiteSpace(options.ImageRegistry))
        {
            var docker = ResolveDockerContext(brain.ApplicationBuilder.AppHostDirectory);
            return brain.ApplicationBuilder.AddDockerfile(name, docker, "craft-mcp.Dockerfile");
        }

        var tag = string.IsNullOrWhiteSpace(options.ImageTag) ? DefaultTag : options.ImageTag.Trim();
        return brain.ApplicationBuilder.AddContainer(name, $"{options.ImageRegistry.TrimEnd('/')}/{SuiteImageName}", tag);
    }

    private sealed class ArtCraftKernelProjection(IResourceBuilder<ContainerResource> mcp) : IntoChatOSModuleProjection
    {
        public override void Apply<TResource>(IResourceBuilder<TResource> builder)
        {
            var optionsPrefix = ModuleConfiguration.ModuleOptionsSection(new ModuleId(ModuleName));
            builder.WithEnvironment(ModuleConfiguration.EnvironmentName(optionsPrefix, nameof(ArtCraftModuleOptions.BaseUrl)), mcp.GetEndpoint("mcp"));
        }
    }
}
