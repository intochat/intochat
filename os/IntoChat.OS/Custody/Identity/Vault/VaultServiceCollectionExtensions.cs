using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.Secrets;
using IntoChat.Capabilities.Secrets;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Software;
using IntoChat.Sdk.Tools;
using IntoChat.Host.Custody;
using IntoChat.Sdk.Sandbox.Hosting;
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
        services.TryAddSingleton(static sp => new SecretEnvelope(sp.GetRequiredService<IMasterKeyCustody>()));
        services.TryAddSingleton<ISecretSealer>(static sp => sp.GetRequiredService<SecretEnvelope>());

        services.TryAddSingleton(static sp => new LocalVaultPort(
            (contract, key) => SiloNeurons.Get(sp, contract, PlainNeuronContracts.IdOf(contract, key)),
            sp.GetRequiredService<IMasterKeyCustody>(),
            sp.GetService<IConfiguration>(),
            sp.GetService<CallerAuthority>(),
            sp.GetService<ICallerAmbient>(),
            sp.GetService<ISecretSealer>(),
            sp.GetService<CachingSecretValueSource>()));
        services.TryAddSingleton<ISecretVaultPort>(static sp => sp.GetRequiredService<LocalVaultPort>());

        services.TryAddSingleton(static sp => new CachingSecretValueSource(
            (owner, ct) => sp.GetRequiredService<LocalVaultPort>().LoadValuesForRedactionAsync(owner, ct),
            sp.GetRequiredService<ICallerAmbient>(),
            sp.GetService<TimeProvider>()));
        services.TryAddSingleton<ISecretValueSource>(static sp => sp.GetRequiredService<CachingSecretValueSource>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<Microsoft.Extensions.Http.IHttpMessageHandlerBuilderFilter, IntoChat.Provisioning.Http.RingZeroSlotProxyHttpFilter>());

        return services;
    }
}
