using ArtCraft.Software.Suite.Contracts;
using ArtCraft.Software.Suite.Internal;
using ArtCraft.Software.Suite.Internal.Codecs;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Http;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Tools;
using IntoChat.Sdk.Tools.Agents.Tools;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace ArtCraft.Software.Suite;

public sealed class ArtCraftOptions
{
    public const string DefaultWorkspaceMountRoot = "/workspaces";

    public bool Host { get; set; } = true;
    public bool UseContainer { get; set; }
    public bool ExplicitStartAll { get; set; }
    public string? BaseUrl { get; set; }
    public string WorkspaceMountRoot { get; set; } = DefaultWorkspaceMountRoot;
    public string? HostWorkspaceRoot { get; set; }
    public string? ImageRegistry { get; set; }
    public string ImageTag { get; set; } = "v1.0.0";
    public Dictionary<string, string?> McpEndpoints { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public TimeSpan DomToolTimeout { get; set; } = TimeSpan.FromSeconds(30);

    public string? ResolveMcpUrl(string? studioId)
    {
        if (string.IsNullOrWhiteSpace(studioId))
        {
            return null;
        }

        var normalized = studioId.Trim().ToLowerInvariant() switch
        {
            "videocraft" => "filmcraft",
            var id => id,
        };

        if (McpEndpoints.TryGetValue(normalized, out var explicitUrl) && !string.IsNullOrWhiteSpace(explicitUrl))
        {
            return explicitUrl.Trim();
        }

        if (Host && !string.IsNullOrWhiteSpace(BaseUrl) && ArtCraftCatalog.Find(normalized) is { HasUpstreamMcp: true })
        {
            return $"{BaseUrl.Trim().TrimEnd('/')}/servers/{normalized}/mcp";
        }

        return null;
    }
}

internal sealed class ArtCraftOptionsValidator : IValidateOptions<ArtCraftOptions>
{
    public ValidateOptionsResult Validate(string? name, ArtCraftOptions options)
    {
        if (options.DomToolTimeout <= TimeSpan.Zero)
        {
            return ValidateOptionsResult.Fail("DomToolTimeout must be positive.");
        }

        if (!string.IsNullOrWhiteSpace(options.BaseUrl)
            && (!Uri.TryCreate(options.BaseUrl.Trim(), UriKind.Absolute, out var baseUri)
                || baseUri.Scheme is not ("http" or "https")))
        {
            return ValidateOptionsResult.Fail($"ArtCraft BaseUrl '{options.BaseUrl}' must be an absolute http(s) URL.");
        }

        foreach (var (key, url) in options.McpEndpoints)
        {
            if (!string.IsNullOrWhiteSpace(url)
                && (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)
                    || uri.Scheme is not ("http" or "https")))
            {
                return ValidateOptionsResult.Fail($"ArtCraft McpEndpoints['{key}']='{url}' must be an absolute http(s) URL.");
            }
        }

        return ValidateOptionsResult.Success;
    }
}

[SoftwarePackage("artcraft", "suite", "1.0.0")]
public sealed class ArtCraftSuiteSoftware : ISoftware<ArtCraftOptions, ArtCraftOptionsValidator>
{
    public static readonly SoftwareId PackageId = new("artcraft", "suite");

    public static SoftwareDescriptor Descriptor { get; } = new(PackageId, "1.0.0")
    {
        SoftwareType = typeof(ArtCraftSuiteSoftware),
        NeuronTypes = [typeof(ArtCraftStudio), typeof(ArtCraftHubScreen), typeof(WebViewBridge)],
        ContractsAssembly = typeof(IArtCraftStudio).Assembly,
        ConfigureServicesAction = ConfigureServices,
        Title = "ArtCraft Suite",
        Description = "18 clean-room ArtCraft creative, office & CAD studios with 3-tier execution (WebView2/WASM, *-cli MCP, embedded IStorageMounts codecs).",
        Category = SoftwareCategory.App,
        Delivery = SoftwareDeliveryKind.BuiltIn,
        Isolation = SoftwareIsolation.HostTrusted,
        ProvidedCapabilities = ["artcraft.suite@1"],
    };

    public static void BindOptions(ArtCraftOptions options, IConfigurationSection section)
        => section.Bind(options);

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddOptions<ArtCraftOptions>()
            .Bind(configuration.GetSection("IntoChatOS:Software:artcraft:suite"))
            .PostConfigure(opts =>
            {
                if (string.IsNullOrWhiteSpace(opts.HostWorkspaceRoot))
                {
                    var home = configuration["IntoChatOS:Home"];
                    if (string.IsNullOrWhiteSpace(home))
                    {
                        home = Path.Combine(
                            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                            ".intochat");
                    }

                    var workspacesDir = Path.Combine(Path.GetFullPath(home), "artcraft-workspaces");
                    Directory.CreateDirectory(workspacesDir);
                    opts.HostWorkspaceRoot = workspacesDir;
                }
            });
        services.AddHttpClient(ArtCraftBundleProvisioner.HttpClientName, static client =>
        {
            client.Timeout = TimeSpan.FromMinutes(5);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("IntoChat-OS/1.0");
        });
        if (!services.Any(static d => d.ServiceType == typeof(ArtCraftBundleProvisioner)))
        {
            services.AddSingleton<ArtCraftBundleProvisioner>();
            services.AddSingleton<ISoftwarePackageProvisioner>(
                static sp => sp.GetRequiredService<ArtCraftBundleProvisioner>());
        }
        services.TryAddSingleton<IArtCraftCodecRegistry, ArtCraftCodecRegistry>();
        services.TryAddSingleton<StudioBridgeHub>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ISoftwareToolContributor, GridCraftToolContributor>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ISoftwareToolContributor, ArtCraftLiveToolContributor>());
        _ = services.AddModuleEndpoints(ArtCraftWebEndpoints.Map);
        RuntimeProtocol.Register(ArtCraftHubJsonContext.Default);
        ScreenPackageRegistry.Register(typeof(ArtCraftHubScreen), static () => ArtCraftHubScreen.Bundle);
        ScreenOperationsCatalog.RegisterScreenType(typeof(ArtCraftHubScreen));
        foreach (var studio in ArtCraftCatalog.All)
        {
            if (string.Equals(studio.Id, "artcraft", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var captured = studio;
            var description = captured.SupportedExtensions.Length > 0
                ? $"{captured.Subtitle} ({string.Join(", ", captured.SupportedExtensions)})"
                : captured.Subtitle;
            ScreenPackageRegistry.RegisterTile(
                captured.Id,
                () => new IntoChat.Sdk.Sandbox.Catalog.AppTile(
                    captured.Id,
                    captured.Title,
                    captured.Id,
                    captured.Category,
                    null,
                    default,
                    "compiled",
                    description,
                    "ArtCraft",
                    "1.6.0",
                    Window: new IntoChat.Sdk.UI.Screens.WindowSpec(Role: IntoChat.Sdk.UI.Screens.WindowRole.Studio),
                    Preview: true));
        }
        services.AddSingleton<ISettingsContributor, ArtCraftSettingsContributor>();
        foreach (var descriptor in ArtCraftCatalog.All)
        {
            if (!descriptor.HasUpstreamMcp)
            {
                continue;
            }

            var studioId = descriptor.Id;
            var title = descriptor.Title;
            services.AddSingleton<IMcpConnectionSeedProvider>(
                sp => new ArtCraftMcpSeedProvider(studioId, title, sp.GetRequiredService<IOptions<ArtCraftOptions>>()));
            var studio = descriptor;
            services.AddSingleton<ISoftwareMcpServer>(sp => new ArtCraftStudioMcpServer(
                studio,
                sp.GetRequiredService<INeuronProxies>(),
                sp.GetRequiredService<IOptions<ArtCraftOptions>>(),
                sp.GetRequiredService<TimeProvider>()));
        }
    }
}
