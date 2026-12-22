using IntoChat.OS.Modules;
using IntoChat.OS.Modules.Configuration;
using IntoChat.OS.Modules.Options;
using IntoChat.ComputeFabric.Domain;
using IntoChat.OS.Host.Custody.PinVault;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Host.OciEngine;
using IntoChat.OS.Host.Strategies;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace IntoChat.CiRunners;

public sealed class CiRunnerOptions : IModuleOptions
{
    [Setting("Unix Domain Socket path exposed by the self-hosted-ci-runners control daemon.")]
    public string SocketPath { get; set; } = CiRunnerControlClient.DefaultSocketPath;

    [Setting("Loopback HTTP fallback endpoint of the self-hosted-ci-runners Control API v2.")]
    public string HttpEndpoint { get; set; } = CiRunnerControlClient.DefaultHttpBaseUrl;

    [Setting("Minimum free system memory (MiB) below which CI runner pickup auto-pauses.")]
    public long MemoryFloorMiB { get; set; } = CiRunnerSchedulePolicy.DefaultMemoryFloorMiB;

    [Setting("Whether active P0 owner voice calls automatically pause new CI runner job pickup.")]
    public bool PauseDuringVoiceCall { get; set; } = true;

    [Setting("Local IPv4 address of the ci-egress HTTP proxy enforced by nftables table inet intochat_ci.")]
    public string EgressProxyIp { get; set; } = SovereignCiNftablesFirewall.DefaultEgressProxyIp;

    [Setting("TCP port of the ci-egress HTTP proxy enforced by nftables table inet intochat_ci.")]
    public int EgressProxyPort { get; set; } = SovereignCiNftablesFirewall.DefaultEgressProxyPort;

    public void Validate()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(SocketPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(HttpEndpoint);
        if (!Uri.TryCreate(HttpEndpoint, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new ArgumentException($"CiRunnerOptions.HttpEndpoint must be an http/https URI, got '{HttpEndpoint}'.");
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(MemoryFloorMiB, 256);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(EgressProxyPort, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(EgressProxyPort, 65535);
    }
}

[Module(ManifestName)]
public sealed partial class CiRunnersModule : IModule
{
    public const string ManifestName = ICiRunnerPool.ModuleId;

    private static ModuleDescriptor ConfigureDescriptor(ModuleDescriptor descriptor)
        => descriptor with
        {
            ContractsAssembly = typeof(ICiRunnerPool).Assembly,
            Settings = [Setting.Of<CiRunnerOptions>(ModuleConfiguration.ModuleOptionsSection(ManifestName))],
        };

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var section = ModuleConfiguration.ModuleOptionsSection(ManifestName);
        _ = services.AddOptions<CiRunnerOptions>().BindConfiguration(section);
        _ = services.AddHttpClient(CiRunnerControlClient.HttpClientName, static client => client.Timeout = TimeSpan.FromSeconds(3));
        services.TryAddSingleton(sp => sp.GetRequiredService<IOptions<CiRunnerOptions>>().Value);
        services.TryAddSingleton<IOciEngineSupervisor>(sp => SharedMobyOciIsolationStrategy.CreatePlatformSupervisor(sp.GetService<IProcessRunner>()));
        services.TryAddSingleton(sp =>
        {
            var opts = sp.GetRequiredService<CiRunnerOptions>();
            return new SovereignCiNftablesFirewall(sp.GetService<IProcessRunner>(), opts.EgressProxyIp, opts.EgressProxyPort);
        });
        services.TryAddSingleton(sp =>
        {
            var opts = sp.GetRequiredService<CiRunnerOptions>();
            return new CiRunnerSchedulePolicy(sp.GetService<LocalPriorityScheduler>(), opts.MemoryFloorMiB, opts.PauseDuringVoiceCall);
        });
        services.TryAddSingleton(sp => CreateControlClient(sp, configuration));
        services.TryAddSingleton(sp => new PinVaultProvisioner(
            sp.GetService<IConfiguration>() ?? configuration,
            sp.GetService<IPinVaultOuterEnvStrategy>(),
            sp.GetService<IntoChat.OS.Modules.Infrastructure.Secrets.Contracts.IPinVaultStatusReader>() ?? sp.GetService<PinVaultStatusReader>()));
        services.TryAddSingleton<IntoChat.OS.Modules.Infrastructure.Secrets.Contracts.IPinVaultProvisioner>(static sp => sp.GetRequiredService<PinVaultProvisioner>());
    }

    private static CiRunnerControlClient CreateControlClient(IServiceProvider sp, IConfiguration fallbackConfig)
    {
        var opts = sp.GetRequiredService<CiRunnerOptions>();
        var cfg = sp.GetService<IConfiguration>() ?? fallbackConfig;
        return new CiRunnerControlClient(
            configuration: cfg,
            socketPath: opts.SocketPath,
            httpEndpoint: opts.HttpEndpoint,
            processes: sp.GetService<IProcessRunner>(),
            httpClientFactory: sp.GetService<IHttpClientFactory>());
    }
}
