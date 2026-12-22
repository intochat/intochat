using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Modules.Infrastructure.Secrets.Contracts;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Host.Custody.PinVault;

public static class PinVaultHostingRegistration
{
    public static void RegisterServices(IServiceCollection services, IConfiguration? configuration = null)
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
        services.TryAddSingleton<IPinVaultStatusReader>(static sp => sp.GetRequiredService<PinVaultStatusReader>());
        services.TryAddSingleton(sp => new PinVaultProvisioner(
            sp.GetService<IConfiguration>() ?? configuration,
            sp.GetService<IPinVaultOuterEnvStrategy>(),
            sp.GetService<IPinVaultStatusReader>()));
        services.TryAddSingleton<IPinVaultProvisioner>(static sp => sp.GetRequiredService<PinVaultProvisioner>());
        services.TryAddSingleton(sp => PinVaultReceiverEndpoint.Resolve(
            sp.GetService<IConfiguration>() ?? configuration,
            sp.GetService<SovereignHome>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, PinVaultReceiverServer>(sp => new PinVaultReceiverServer(
            sp.GetRequiredService<PinnedSecretReceiverVault>(),
            sp.GetRequiredService<PinVaultReceiverEndpointSpec>(),
            sp.GetService<ILogger<PinVaultReceiverServer>>(),
            timeProvider: sp.GetService<TimeProvider>())));
    }

    public static IServiceCollection AddPinVaultCredentialVault(
        this IServiceCollection services,
        IConfiguration? configuration = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        RegisterServices(services, configuration);
        services.TryAddSingleton<IntoChat.OS.Capabilities.Secrets.ExternalSecretResolver>(ResolveFromCredentialVaults);
        return services;
    }

    private static IntoChat.OS.Capabilities.Secrets.ExternalSecretResolver ResolveFromCredentialVaults(IServiceProvider sp)
        => async (referenceUri, ct) =>
        {
            var vaultRef = new VaultSecretRef(referenceUri);
            var targetProvider = TargetProviderForScheme(vaultRef.Scheme);
            foreach (var vault in sp.GetServices<ICredentialVault>())
            {
                if (targetProvider is not null && vault.Provider != targetProvider.Value)
                {
                    continue;
                }

                if (await vault.ResolveAsync(vaultRef, ct).ConfigureAwait(false) is { Length: > 0 } resolved)
                {
                    return resolved;
                }
            }

            return null;
        };

    private static CredentialVaultProvider? TargetProviderForScheme(string scheme)
    {
        if (string.Equals(scheme, "op", StringComparison.OrdinalIgnoreCase)) { return CredentialVaultProvider.OnePasswordConnect; }
        if (string.Equals(scheme, "bw", StringComparison.OrdinalIgnoreCase)) { return CredentialVaultProvider.Vaultwarden; }
        if (string.Equals(scheme, "pinvault", StringComparison.OrdinalIgnoreCase)) { return CredentialVaultProvider.PinVault; }
        return null;
    }
}
