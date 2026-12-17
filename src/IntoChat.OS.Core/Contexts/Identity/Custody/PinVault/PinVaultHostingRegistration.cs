using System.Runtime.CompilerServices;
using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Modules.Infrastructure.Secrets;
using IntoChat.OS.Modules.Infrastructure.Secrets.Contracts;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Host.Custody.PinVault;

internal static class PinVaultHostingRegistration
{
#pragma warning disable CA2255
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Register()
    {
        SecretsBackendHosting.RegisterPinVaultProvider(RegisterServices);
    }

    internal static void RegisterServices(IServiceCollection services, IConfiguration? configuration)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton<PinnedSecretReceiverVault>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ICredentialVault, PinnedSecretReceiverVault>(
            static sp => sp.GetRequiredService<PinnedSecretReceiverVault>()));
        services.TryAddSingleton<IPinVaultOuterEnvStrategy>(_ => PinVaultStatusReader.SelectDefaultOuterStrategy());
        services.TryAddSingleton(sp => new PinVaultStatusReader(
            sp.GetRequiredService<PinnedSecretReceiverVault>(),
            sp.GetService<IConfiguration>() ?? configuration,
            timeProvider: sp.GetService<TimeProvider>(),
            outerEnvStrategy: sp.GetService<IPinVaultOuterEnvStrategy>()));
        services.TryAddSingleton(sp => new PinVaultProvisioner(
            sp.GetService<IConfiguration>() ?? configuration,
            sp.GetService<IPinVaultOuterEnvStrategy>(),
            sp.GetService<PinVaultStatusReader>()));
        services.TryAddSingleton(sp =>
        {
            var cfg = sp.GetService<IConfiguration>() ?? configuration;
            var home = sp.GetService<SovereignHome>();
            return PinVaultReceiverEndpoint.Resolve(cfg, home);
        });
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, PinVaultReceiverServer>(sp => new PinVaultReceiverServer(
            sp.GetRequiredService<PinnedSecretReceiverVault>(),
            sp.GetRequiredService<PinVaultReceiverEndpointSpec>(),
            sp.GetService<ILogger<PinVaultReceiverServer>>())));
    }
}
