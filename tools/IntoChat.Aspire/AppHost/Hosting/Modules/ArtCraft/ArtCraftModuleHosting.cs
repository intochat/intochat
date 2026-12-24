using IntoChat.Modules.Configuration;
using IntoChat.Modules.Options;
using IntoChat.Aspire.Hosting;
using Microsoft.Extensions.Configuration;

namespace IntoChat.Modules.ArtCraft.Aspire.Hosting;

internal sealed class ArtCraftHostingOptions
{
    public bool Host { get; set; }
    public string? BaseUrl { get; set; }
    public string? ImageRegistry { get; set; }
    public string? ImageTag { get; set; }
    public bool ExplicitStartAll { get; set; }
}

public sealed class ArtCraftModuleHosting : ModuleHosting<IntoChat.Provisioning.ProvisioningModule>
{
    public override ModuleId Module { get; } = new(ModuleName);
    public const string ModuleName = "artcraft";
    public const string PrebuiltRegistry = "ghcr.io/intochat";
    public const string SuiteImageName = "os-artcraft-mcp";
    public const string DefaultTag = "v1.0.0";
    private const string LegacyResourceName = "artcraft-mcp";

    public override void Configure(IntoChatOSBuilder brain)
    {
        ArgumentNullException.ThrowIfNull(brain);
        var moduleConfig = brain.GetModuleConfiguration(ModuleName);
        var options = new ArtCraftHostingOptions();
        moduleConfig.GetSection(ModuleConfiguration.ModuleOptionsSection(ModuleName)).Bind(options);
        if (!options.Host
            || !string.IsNullOrWhiteSpace(options.BaseUrl)
            || string.Equals(moduleConfig["UseContainer"], "false", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var name = brain.ShowsShortNames
            ? brain.ChildName(ModuleName, "mcp", LegacyResourceName)
            : brain.ResourceName("artcraft-mcp");
        var mcp = CreateContainer(brain, options, name)
            .WithHttpEndpoint(targetPort: 8000, name: "mcp", isProxied: false)
            .WithHttpHealthCheck("/status", endpointName: "mcp")
            .WithLifetime(ContainerLifetime.Persistent)
            .WithParentRelationship(brain.GetOrAddModuleNode(ModuleName));
        ConfigureMountAndStartup(brain, options, mcp);
        brain.AddProjection(new ArtCraftKernelProjection(mcp));
    }

    public static string ResolveDockerContext(string appHostDirectory)
    {
        if (RepositoryRoot.Find() is { } repoRoot)
        {
            var inRepo = Path.Combine(repoRoot, "tools", "IntoChat.Aspire", "AppHost", "Hosting", "Modules", "ArtCraft", "docker");
            if (Directory.Exists(inRepo))
            {
                return inRepo;
            }
        }

        var shipped = Path.Combine(AppContext.BaseDirectory, "Hosting", "Modules", "ArtCraft", "docker");
        return Directory.Exists(shipped)
            ? shipped
            : Path.GetFullPath(Path.Combine(appHostDirectory, "Hosting", "Modules", "ArtCraft", "docker"));
    }

    private static void ConfigureMountAndStartup(IntoChatOSBuilder brain, ArtCraftHostingOptions options, IResourceBuilder<ContainerResource> mcp)
    {
        if (brain.Profile is { } profile && !string.IsNullOrWhiteSpace(profile.Home))
        {
            var hostHome = KernelExecutableHosting.KernelHome(brain, profile);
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
    }

    private static IResourceBuilder<ContainerResource> CreateContainer(IntoChatOSBuilder brain, ArtCraftHostingOptions options, string name)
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
            builder.WithEnvironment(ModuleConfiguration.EnvironmentName(optionsPrefix, nameof(ArtCraftHostingOptions.BaseUrl)), mcp.GetEndpoint("mcp"));
        }
    }
}
