using System.Text.Json.Serialization;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Modules;
using DigitalBrain.Modules.Configuration;
using DigitalBrain.Modules.Options;
using DigitalBrain.Runtime.Http.Surface;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Strategies;
using IntoChat.SystemLifecycle.Domain;
using IntoChat.SystemLifecycle.Presentation;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace IntoChat.SystemLifecycle;

[JsonSerializable(typeof(SignedOsReleaseManifest))]
[JsonSerializable(typeof(SystemUpdateSnapshot))]
[JsonSerializable(typeof(SiliconValidationReport))]
internal sealed partial class SystemLifecycleJsonContext : JsonSerializerContext;

public sealed class SystemLifecycleOptions : IModuleOptions
{
    [Setting("HTTPS URL of the signed Sovereign OS release manifest feed.")]
    public string ReleaseManifestUrl { get; set; } = "https://releases.intochat.com/sovereign-os/stable/manifest.json";

    [Setting("Mount path of the UEFI System Partition (ESP), kept read-only except during atomic +3-0.efi staging.")]
    public string EspMountPath { get; set; } = "/boot";

    public void Validate()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ReleaseManifestUrl);
        if (!Uri.TryCreate(ReleaseManifestUrl, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps)
        {
            throw new ArgumentException($"SystemLifecycleOptions.ReleaseManifestUrl must be an https:// URI, got '{ReleaseManifestUrl}'.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(EspMountPath);
    }
}

[Module(ManifestName)]
public sealed class SystemLifecycleModule : Module, IHttpModule
{
    public const string ManifestName = ISystemUpdate.ModuleId;

    public static ModuleManifest Manifest { get; } = new(
        Provides: [],
        Requires: [],
        Needs: [],
        Settings: [Setting.Of<SystemLifecycleOptions>(ModuleConfiguration.ModuleOptionsSection(ManifestName))],
        Secrets: []);

    public static System.Reflection.Assembly? Contracts => typeof(ISystemUpdate).Assembly;

    public void Configure(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        SystemUpdateCacheEndpoints.Map(endpoints);
    }

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var section = ModuleConfiguration.ModuleOptionsSection(ManifestName);
        services.AddOptions<SystemLifecycleOptions>().BindConfiguration(section);
        services.TryAddSingleton(sp => sp.GetRequiredService<IOptions<SystemLifecycleOptions>>().Value);

        services.AddEgressClient(SystemUpdateDownloader.PublicUpdateEgressClient, EgressPolicy.Public);
        services.TryAddSingleton<Ed25519ReleaseVerifier>();
        services.TryAddSingleton(sp => new SystemUpdateDownloader(sp.GetRequiredService<IEgress>()));
        services.TryAddSingleton<UefiSecureBootKeyEnroller>();
        services.TryAddSingleton<PortablePartitionExpander>();
        services.TryAddSingleton<BareMetalNvmeInstaller>();
        services.TryAddSingleton<SovereignSiliconDiagnosticRunner>();

        var isSovereign = IntoChatOSNames.IsSovereignTopology(configuration[IntoChatOSNames.TopologyKey]);
        services.TryAddSingleton<ISystemUpdateApplier>(sp =>
        {
            var verifier = sp.GetRequiredService<Ed25519ReleaseVerifier>();
            var slotWriter = sp.GetService<InactiveSlotBlockWriter>();
            var payloadSource = sp.GetService<ISystemUpdatePayloadSource>();
            if (isSovereign || slotWriter is not null || payloadSource is not null)
            {
                return new BareMetalAbSlotUpdateApplier(verifier, payloadSource, slotWriter);
            }

            var home = sp.GetService<SovereignHome>() ?? SovereignHome.Resolve(configuration);
            return new VelopackDesktopUpdateApplier(
                sp.GetRequiredService<IEgress>(),
                home,
                sp.GetService<SystemLifecycleOptions>(),
                verifier);
        });
    }
}
