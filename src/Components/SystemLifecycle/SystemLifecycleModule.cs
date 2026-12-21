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
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace IntoChat.SystemLifecycle;

[JsonSerializable(typeof(SignedOsReleaseManifest))]
[JsonSerializable(typeof(SystemUpdateSnapshot))]
[JsonSerializable(typeof(SiliconValidationReport))]
internal sealed partial class SystemLifecycleJsonContext : JsonSerializerContext;

public sealed class SystemLifecycleOptions : IModuleOptions
{
    [Setting("HTTPS URL of the signed release manifest feed.")]
    public string ReleaseManifestUrl { get; set; } = VelopackDesktopUpdateApplier.DefaultPublicFeedUrl;

    [Setting("Optional GitHub Releases HTTPS fallback feed URL used when the primary feed is unreachable.")]
    public string GitHubFallbackFeedUrl { get; set; } = VelopackDesktopUpdateApplier.DefaultGitHubFallbackFeedUrl;

    [Setting("Release update channel (stable or beta).")]
    public string UpdateChannel { get; set; } = "stable";

    [Setting("Automatically restart to apply staged updates when no voice call, recording, or tool run is active.")]
    public bool AutoRestartWhenIdle { get; set; }

    [Setting("Enable silent background update checks and delta staging (5 min post-boot, then every 4 hours).")]
    public bool BackgroundUpdatesEnabled { get; set; } = true;

    [Setting("Disable background network update checks when running offline or in isolated test environments.")]
    public bool OfflineMode { get; set; }

    [Setting("Mount path of the UEFI System Partition (ESP), kept read-only except during atomic +3-0.efi staging.")]
    public string EspMountPath { get; set; } = "/boot";

    public void Validate()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ReleaseManifestUrl);
        if (!Uri.TryCreate(ReleaseManifestUrl, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps)
        {
            throw new ArgumentException($"SystemLifecycleOptions.ReleaseManifestUrl must be an https:// URI, got '{ReleaseManifestUrl}'.");
        }

        if (!string.IsNullOrWhiteSpace(GitHubFallbackFeedUrl)
            && (!Uri.TryCreate(GitHubFallbackFeedUrl, UriKind.Absolute, out var fb) || fb.Scheme != Uri.UriSchemeHttps))
        {
            throw new ArgumentException($"SystemLifecycleOptions.GitHubFallbackFeedUrl must be an https:// URI, got '{GitHubFallbackFeedUrl}'.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(UpdateChannel);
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
        _ = services.AddOptions<SystemLifecycleOptions>().BindConfiguration(section);
        services.TryAddSingleton(sp => sp.GetRequiredService<IOptions<SystemLifecycleOptions>>().Value);
        _ = services.AddEgressClient(SystemUpdateDownloader.PublicUpdateEgressClient, EgressPolicy.Public);
        RegisterCoreDomainServices(services);
        RegisterHostedUpdateServices(services, configuration);
        if (!services.Any(static d => d.ServiceType == typeof(IntoChat.OS.Modules.Apps.CompiledAppsRegistration)
            && d.ImplementationInstance is IntoChat.OS.Modules.Apps.CompiledAppsRegistration reg && reg.Assembly == typeof(SystemLifecycleModule).Assembly))
        {
            _ = services.AddSingleton(new IntoChat.OS.Modules.Apps.CompiledAppsRegistration(typeof(SystemLifecycleModule).Assembly));
        }
    }

#pragma warning disable CA2255
    [System.Runtime.CompilerServices.ModuleInitializer]
    internal static void RegisterBundles()
        => IntoChat.OS.Modules.Apps.CompiledAppBundles.Register(typeof(IntoChat.SystemLifecycle.Screens.OsInstallerApp), static () => IntoChat.SystemLifecycle.Screens.OsInstallerApp.Bundle);
#pragma warning restore CA2255

    private static void RegisterCoreDomainServices(IServiceCollection services)
    {
        services.TryAddSingleton(static _ => new Ed25519ReleaseVerifier());
        services.TryAddSingleton(sp => new SystemUpdateDownloader(sp.GetRequiredService<IEgress>()));
        services.TryAddSingleton<UefiSecureBootKeyEnroller>();
        services.TryAddSingleton<PortablePartitionExpander>();
        services.TryAddSingleton<IBareMetalBlockTarget, LinuxBareMetalBlockTarget>();
        services.TryAddSingleton<BareMetalNvmeInstaller>();
        services.TryAddSingleton<SovereignSiliconDiagnosticRunner>();
        services.TryAddSingleton<SovereignImageContainerBuilder>();
        services.TryAddSingleton<LoaderEntryOneShotPlanner>();
        services.TryAddSingleton<IEfiVariableStore, LinuxEfivarfsStore>();
        services.TryAddSingleton<IPartitionLayoutProbe, LinuxDiskPartitionLayoutProbe>();
        services.TryAddSingleton(static _ => new Tpm2PolicyAuthorizePlan());
        services.TryAddSingleton(static _ => new Pid1Supervisor(
            Pid1Supervisor.CreateDefaultSovereignServices(),
            spawner: OperatingSystem.IsLinux() ? Pid1Supervisor.CreateLinuxDaemonSpawner() : null));
    }

    private static void RegisterHostedUpdateServices(IServiceCollection services, IConfiguration configuration)
    {
        var isSovereign = IntoChatOSNames.IsSovereignTopology(configuration[IntoChatOSNames.TopologyKey]);
        var isBareMetalLinux = OperatingSystem.IsLinux() && HostBootAttestationProbe.ProbeCurrentHost().BootMode != IntoChat.OS.Host.Boot.SovereignBootMode.DesktopHost;
        if (isSovereign || isBareMetalLinux)
        {
            services.TryAddSingleton<ISystemUpdatePayloadSource>(sp => new HttpSovereignUpdatePayloadSource(
                sp.GetRequiredService<SystemUpdateDownloader>(),
                sp.GetRequiredService<Ed25519ReleaseVerifier>(),
                sp.GetService<SovereignHome>() ?? SovereignHome.Resolve(configuration),
                sp.GetService<SystemLifecycleOptions>()));
            services.TryAddSingleton(sp => new InactiveSlotBlockWriter(
                sp.GetRequiredService<Ed25519ReleaseVerifier>(),
                sp.GetRequiredService<IPartitionLayoutProbe>(),
                espBootRoot: sp.GetRequiredService<SystemLifecycleOptions>().EspMountPath,
                oneShotPlanner: sp.GetRequiredService<LoaderEntryOneShotPlanner>(),
                efiVariables: sp.GetRequiredService<IEfiVariableStore>()));
        }

        services.TryAddSingleton<ISystemUpdateApplier>(sp => CreateApplier(sp, configuration, isSovereign || isBareMetalLinux));
        services.TryAddSingleton<IUpdateIdleActivityGuard, DelegateUpdateIdleActivityGuard>();
        services.TryAddSingleton<BackgroundUpdateScheduler>();
        services.TryAddSingleton<TrialBootCommitHostedService>();
        _ = services.AddHostedService(sp => sp.GetRequiredService<BackgroundUpdateScheduler>());
        _ = services.AddHostedService(sp => sp.GetRequiredService<TrialBootCommitHostedService>());
    }

    private static ISystemUpdateApplier CreateApplier(IServiceProvider sp, IConfiguration configuration, bool isSovereign)
    {
        var verifier = sp.GetRequiredService<Ed25519ReleaseVerifier>();
        var slotWriter = sp.GetService<InactiveSlotBlockWriter>();
        var payloadSource = sp.GetService<ISystemUpdatePayloadSource>();
        var lifetime = sp.GetService<IHostApplicationLifetime>();
        if (isSovereign || payloadSource is not null || (OperatingSystem.IsLinux() && HostBootAttestationProbe.ProbeCurrentHost().BootMode != IntoChat.OS.Host.Boot.SovereignBootMode.DesktopHost))
        {
            return new BareMetalAbSlotUpdateApplier(
                verifier,
                payloadSource,
                slotWriter,
                rebootActuator: (_, _) =>
                {
                    Environment.SetEnvironmentVariable("INTOCHAT_PENDING_POWER_INTENT", "RebootIntoUpdatedSlot");
                    lifetime?.StopApplication();
                    return Task.CompletedTask;
                });
        }

        var home = sp.GetService<SovereignHome>() ?? SovereignHome.Resolve(configuration);
        return new VelopackDesktopUpdateApplier(
            sp.GetRequiredService<IEgress>(),
            home,
            sp.GetService<SystemLifecycleOptions>(),
            verifier,
            requestKernelShutdown: lifetime is null ? null : lifetime.StopApplication);
    }
}
