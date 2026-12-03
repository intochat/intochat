using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using DigitalBrain.Modules.Options;
using IntoChat.OS.Aspire.Hosting;
using IntoChat.OS.Host.Configuration;

namespace IntoChat.OS.Modules.ArtCraft.Aspire.Hosting;

// Every catalog studio with an upstream repository runs twice: its headless CLI as an MCP server, and its wasm build behind
// nginx (optional in headless/cloud mode; the kernel serves every studio's web bundle itself under /artcraft). Images build from
// src/IntoChat.OS.AppHost/Hosting/Modules/ArtCraft/docker on the fixed ports ArtCraftCatalog names (the same ports
// WithHostedApps writes into the brain's endpoints). The pinned studios start with the AppHost (and have prebuilt images);
// the others build from their release tag and start on demand, when someone starts them from the dashboard.
public sealed class ArtCraftModuleHosting : ModuleHosting<ArtCraftModule>
{
    public const string PhotoCraftRef = "d7d5c6069c8f763b8ea3bf1290440bf76a4eed3a";
    public const string FilmCraftRef = "7b6c134472287db4367fca80bcb498240ba36567";
    public const string PrebuiltRegistry = "ghcr.io/intochat";

    // The studios that start with the AppHost, at a pinned upstream commit (artcraft-images.yml warms these).
    public static readonly IReadOnlyDictionary<string, string> PinnedRefs = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["photocraft"] = PhotoCraftRef,
        ["filmcraft"] = FilmCraftRef,
    };

    // The upstream ref a studio's containers build from: its pinned commit, else its release tag; null for a catalog entry with
    // no upstream repository (the ArtCraft hub, SolidCraft), which the kernel serves itself.
    public static string? UpstreamRef(ArtCraftAppDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        if (PinnedRefs.TryGetValue(descriptor.Id, out var pinned)) { return pinned; }
        return descriptor.WebReleaseVersion is { } version && descriptor.Capabilities.HasFlag(ArtCraftCapabilities.McpServer) ? "v" + version : null;
    }

    private static IResourceBuilder<ContainerResource> Web(IResourceBuilder<ContainerResource> web, int port) => web
        .WithHttpEndpoint(port: port, targetPort: 80, name: "http", isProxied: false)
        .WithHttpHealthCheck("/", endpointName: "http")
        .WithLifetime(ContainerLifetime.Persistent);

    public override void Configure(IntoChatOSBuilder brain)
    {
        ArgumentNullException.ThrowIfNull(brain);
        var options = brain.GetModuleConfiguration("artcraft").GetModuleOptions<ArtCraftModuleOptions>("artcraft");
        if (!options.Host) { return; }
        var module = new IntoChatOSModuleBuilder<ArtCraftModuleHosting>(brain);
        var docker = ResolveDockerContext(brain.ApplicationBuilder.AppHostDirectory);
        foreach (var descriptor in ArtCraftCatalog.All)
        {
            if (UpstreamRef(descriptor) is not { } reference) { continue; }
            var app = descriptor.Id;
            var onDemand = options.ExplicitStartAll || !PinnedRefs.ContainsKey(app);
            var mcp = Image(brain, options, docker, app, "mcp", reference, "craft-mcp.Dockerfile")
                .WithHttpEndpoint(port: descriptor.DefaultMcpPort, targetPort: 8000, name: "mcp", isProxied: false)
                .WithHttpHealthCheck("/status", endpointName: "mcp")
                .WithVolume("intochat-os-artcraft-work", "/work")
                .WithLifetime(ContainerLifetime.Persistent)
                .WithParentRelationship(module.Resource);
            if (onDemand) { mcp.WithExplicitStart(); }

            if (!string.IsNullOrWhiteSpace(options.GetWeb(app)))
            {
                var web = Web(Image(brain, options, docker, app, "web", reference, "craft-web.Dockerfile"), descriptor.DefaultWebPort)
                    .WithParentRelationship(module.Resource);
                if (onDemand) { web.WithExplicitStart(); }
            }
        }
    }

    public static string ResolveDockerContext(string appHostDirectory)
    {
        if (RepositoryRoot.Find() is { } repoRoot)
        {
            var inRepo = Path.Combine(
                repoRoot,
                "src",
                "IntoChat.OS.AppHost",
                "Hosting",
                "Modules",
                "ArtCraft",
                "docker");
            if (Directory.Exists(inRepo))
            {
                return inRepo;
            }
        }

        // A downstream AppHost gets the Dockerfiles from the package, copied next to its own output.
        var shipped = Path.Combine(AppContext.BaseDirectory, "Hosting", "Modules", "ArtCraft", "docker");
        if (Directory.Exists(shipped))
        {
            return shipped;
        }

        return Path.GetFullPath(Path.Combine(
            appHostDirectory,
            "Hosting",
            "Modules",
            "ArtCraft",
            "docker"));
    }

    // The warm workflow (artcraft-images.yml) publishes ghcr.io/intochat/os-artcraft-<app>-<mcp|web>:<ref12>.
    private static IResourceBuilder<ContainerResource> Image(IntoChatOSBuilder brain, ArtCraftModuleOptions options, string docker, string app, string kind, string reference, string dockerfile)
    {
        var name = brain.ResourceName(app + "-" + kind);
        // Only the pinned studios have prebuilt images; the others always build from their release tag.
        if (string.IsNullOrWhiteSpace(options.ImageRegistry) || !PinnedRefs.ContainsKey(app))
        {
            return brain.ApplicationBuilder.AddDockerfile(name, docker, dockerfile).WithBuildArg("APP", app).WithBuildArg("REF", reference);
        }
        return brain.ApplicationBuilder.AddContainer(name, $"{options.ImageRegistry.TrimEnd('/')}/os-artcraft-{app}-{kind}", reference[..12]);
    }
}
