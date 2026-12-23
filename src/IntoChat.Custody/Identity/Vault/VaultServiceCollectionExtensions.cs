using IntoChat.Access;
using IntoChat.Brains;
using IntoChat.Capabilities;
using IntoChat.Capabilities.Connections.Sealing;
using IntoChat.Capabilities.Secrets;
using IntoChat.Contracts;
using IntoChat.Host.Custody;
using IntoChat.Host.Custody.PinVault;
using IntoChat.Host.Orleans;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Host.Vault;

public static class VaultServiceCollectionExtensions
{
    public static IServiceCollection AddSecretVault(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton(static sp => new LocalSecretSealer(
            sp.GetRequiredService<IMasterKeyCustody>(),
            sp.GetRequiredService<MasterKeyWrapper>(),
            sp.GetService<ILegacyBrainKeyReader>()));
        services.TryAddSingleton<ISecretSealer>(static sp => sp.GetRequiredService<LocalSecretSealer>());
        services.TryAddSingleton<IBrainSecretSealer>(static sp => sp.GetRequiredService<LocalSecretSealer>());

        services.TryAddSingleton(static sp => new LocalVaultPort(
            (contract, key) => SiloNeurons.Get(sp, contract, PlainNeuronContracts.IdOf(contract, key)),
            sp.GetRequiredService<IMasterKeyCustody>(),
            sp.GetService<IConfiguration>(),
            sp.GetService<CallerAuthority>(),
            sp.GetService<ICallerAmbient>(),
            sp.GetService<IBrainSecretSealer>(),
            sp.GetService<IBrainCapabilityPolicy>(),
            sp.GetService<CachingSecretValueSource>(),
            sp.GetServices<ExternalSecretResolver>()));
        services.TryAddSingleton<ISecretVaultPort>(static sp => sp.GetRequiredService<LocalVaultPort>());

        services.TryAddSingleton(static sp => new CachingSecretValueSource(
            (owner, ct) => sp.GetRequiredService<LocalVaultPort>().LoadValuesForRedactionAsync(owner, ct),
            sp.GetRequiredService<ICallerAmbient>(),
            sp.GetService<TimeProvider>(),
            extraAppCheck: static caller => caller.Actor is Actor.App
                || (caller.Actor is Actor.Person person && AppPrincipal.IsApp(person.Principal))));
        services.TryAddSingleton<ISecretValueSource>(static sp => sp.GetRequiredService<CachingSecretValueSource>());

        services.AddPinVaultCredentialVault();
        return services;
    }
}
