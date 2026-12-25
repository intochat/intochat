using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ArtCraft.Suite;

[SoftwarePackage("artcraft", "suite", "1.0.0")]
public sealed class ArtCraftSuiteSoftware : ISoftware
{
    public static readonly SoftwareId PackageId = new("artcraft", "suite");

    public static SoftwareDescriptor Descriptor { get; } = new(PackageId, "1.0.0")
    {
        Title = "ArtCraft Studio Suite",
        Description = "All 18 ArtCraft creative, CAD & spreadsheet studios (GridCraft, FigCraft, PhotoCraft, FilmCraft, Sculta, etc.) exposed as separate OS apps and MCP tool servers.",
        Isolation = SoftwareIsolation.OsNativeSandbox,
        AllowOsNativeFallback = true,
        SoftwareType = typeof(ArtCraftSuiteSoftware),
        NeuronTypes = [typeof(ArtCraftStudio)],
        ConfigureServicesAction = ConfigureServices,
        ContractsAssembly = typeof(IArtCraftStudio).Assembly,
    };

    public static IReadOnlyList<SoftwareDescriptor> AllStudioDescriptors { get; } =
        [.. ArtCraftCatalog.All.Select(ToSoftwareDescriptor)];

    public static SoftwareDescriptor ToSoftwareDescriptor(ArtCraftAppDescriptor studio)
    {
        ArgumentNullException.ThrowIfNull(studio);
        return new SoftwareDescriptor(
            new SoftwareId("artcraft", studio.Id),
            string.IsNullOrWhiteSpace(studio.WebReleaseVersion) ? "1.0.0" : studio.WebReleaseVersion)
        {
            Title = studio.Title,
            Description = studio.Description,
            Isolation = SoftwareIsolation.OsNativeSandbox,
            AllowOsNativeFallback = true,
            Hosting = new SoftwareHosting(
                ResourceName: studio.Id,
                Endpoints: [new("http", TargetPort: studio.DefaultWebPort)],
                ExplicitStart: true,
                WebBundle: string.IsNullOrWhiteSpace(studio.WebReleaseZipUrl)
                    ? null
                    : new SoftwareWebBundle(studio.WebReleaseZipUrl, StaticPathPrefix: studio.StaticWebPath)),
            Mcp = studio.Capabilities.HasFlag(ArtCraftCapabilities.McpServer)
                ? SoftwareMcp.Stdio(studio.CliBinary, ["--mcp"])
                : null,
        };
    }

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var homeRoot = configuration["IntoChatOS:Home"];
        services.AddSingleton(sp => new ArtCraftHeadlessWorkspaceEngine(rootOverride: homeRoot, clock: sp.GetService<TimeProvider>()));
        services.AddSingleton<IArtCraftWorkspaceEngine>(static sp => sp.GetRequiredService<ArtCraftHeadlessWorkspaceEngine>());
        foreach (var descriptor in AllStudioDescriptors)
        {
            services.AddSingleton(descriptor);
        }
    }
}
