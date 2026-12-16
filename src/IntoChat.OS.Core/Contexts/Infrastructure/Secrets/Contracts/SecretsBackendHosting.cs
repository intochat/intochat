using Azure.Identity;
using Azure.Security.KeyVault.Secrets;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Identity.Local.Custody;
using DigitalBrain.Identity.Local.Vault;
using IntoChat.OS.Modules.Infrastructure.Secrets.Contracts;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.OS.Modules.Infrastructure.Secrets;

/// <summary>
/// Registers the configured pluggable <see cref="ISecretStoreBackend"/> with fail-closed startup validation.
/// Supported values for <c>IntoChatOS:Secrets:Backend</c>:
/// <list type="bullet">
/// <item><c>Default</c> / empty: built-in Orleans grain state (<c>mydata.state</c>).</item>
/// <item><c>AzureKeyVault</c>: <c>AzureKeyVaultSecretStoreBackend</c>.</item>
/// </list>
/// Any unknown backend name fails closed at startup.
/// </summary>
public static class SecretsBackendHosting
{
    public const string BackendConfigKey = "IntoChatOS:Secrets:Backend";
    private static Action<IServiceCollection, IConfiguration?>? _pinVaultRegistrar;

    internal static void RegisterPinVaultProvider(Action<IServiceCollection, IConfiguration?> registrar)
        => _pinVaultRegistrar = registrar ?? throw new ArgumentNullException(nameof(registrar));

    public static IServiceCollection AddSecretsBackend(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var backend = configuration[BackendConfigKey]?.Trim();
        if (string.IsNullOrEmpty(backend) || string.Equals(backend, "Default", StringComparison.OrdinalIgnoreCase))
        {
            return services;
        }

        if (string.Equals(backend, "AzureKeyVault", StringComparison.OrdinalIgnoreCase))
        {
            if (IntoChat.OS.Host.Configuration.IntoChatOSNames.IsSovereignTopology(
                configuration[IntoChat.OS.Host.Configuration.IntoChatOSNames.TopologyKey]))
            {
                throw new InvalidOperationException(
                    "Sovereign bare-metal OS requires hardware-sealed local vault custody, not cloud AzureKeyVault.");
            }

            var options = new AzureKeyVaultSecretStoreOptions();
            configuration.GetSection(AzureKeyVaultSecretStoreOptions.SectionName).Bind(options);
            options.Validate();

            services.TryAddSingleton(options);
            services.TryAddSingleton<IAzureKeyVaultSecretClient>(_ =>
                new AzureSdkKeyVaultSecretClient(new SecretClient(options.VaultUri!, new DefaultAzureCredential())));
            services.TryAddSingleton<ISecretStoreBackend>(sp => new AzureKeyVaultSecretStoreBackend(
                sp.GetRequiredService<IAzureKeyVaultSecretClient>(),
                sp.GetRequiredService<IMasterKeyCustody>(),
                sp.GetRequiredService<AzureKeyVaultSecretStoreOptions>()));
            return services;
        }

        throw new InvalidOperationException(
            $"Unknown secrets backend '{backend}' in {BackendConfigKey}. Supported values: Default, AzureKeyVault.");
    }

    /// <summary>
    /// Registers <see cref="ICredentialVault"/> backed by a self-hosted 1Password Connect Server
    /// when <c>IntoChatOS:Secrets:OnePassword:Host</c> is configured.
    /// </summary>
    public static IServiceCollection AddOnePasswordCredentialVault(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var section = configuration.GetSection(OnePasswordConnectOptions.SectionName);
        if (string.IsNullOrWhiteSpace(section[nameof(OnePasswordConnectOptions.Host)]))
        {
            return services;
        }

        var options = new OnePasswordConnectOptions();
        section.Bind(options);
        options.Validate();

        services.TryAddSingleton(options);
        services.AddEgressClient(OnePasswordCredentialVault.HttpClientName, EgressPolicy.LoopbackAllowed)
            .ConfigureHttpClient(client => client.Timeout = TimeSpan.FromSeconds(15));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ICredentialVault, OnePasswordCredentialVault>(sp => new OnePasswordCredentialVault(
            sp.GetRequiredService<IEgress>().Client(OnePasswordCredentialVault.HttpClientName),
            sp.GetRequiredService<OnePasswordConnectOptions>())));
        services.TryAddSingleton<ExternalSecretResolver>(ResolveFromCredentialVaults);
        return services;
    }

    /// <summary>
    /// Registers <see cref="ICredentialVault"/> backed by a 100% self-hosted Vaultwarden instance
    /// when <c>IntoChatOS:Secrets:Vaultwarden:Host</c> is configured.
    /// </summary>
    public static IServiceCollection AddVaultwardenCredentialVault(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var section = configuration.GetSection(VaultwardenOptions.SectionName);
        if (string.IsNullOrWhiteSpace(section[nameof(VaultwardenOptions.Host)]))
        {
            return services;
        }

        var options = new VaultwardenOptions();
        section.Bind(options);
        options.Validate();

        services.TryAddSingleton(options);
        services.AddEgressClient(VaultwardenCredentialVault.HttpClientName, EgressPolicy.LoopbackAllowed)
            .ConfigureHttpClient(client => client.Timeout = TimeSpan.FromSeconds(15));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ICredentialVault, VaultwardenCredentialVault>(sp => new VaultwardenCredentialVault(
            sp.GetRequiredService<IEgress>().Client(VaultwardenCredentialVault.HttpClientName),
            sp.GetRequiredService<VaultwardenOptions>())));
        services.TryAddSingleton<ExternalSecretResolver>(ResolveFromCredentialVaults);
        return services;
    }

    /// <summary>
    /// Registers <c>PinnedSecretReceiverVault</c> as <see cref="ICredentialVault"/>
    /// (<see cref="CredentialVaultProvider.PinVault"/>), <see cref="ExternalSecretResolver"/>,
    /// <c>PinVaultStatusReader</c>, and the confined local-owner receiver listener.
    /// </summary>
    public static IServiceCollection AddPinVaultCredentialVault(
        this IServiceCollection services,
        IConfiguration? configuration = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        _pinVaultRegistrar?.Invoke(services, configuration);
        services.TryAddSingleton<ExternalSecretResolver>(ResolveFromCredentialVaults);
        return services;
    }

    private static ExternalSecretResolver ResolveFromCredentialVaults(IServiceProvider sp) => async (referenceUri, ct) =>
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
        if (string.Equals(scheme, "op", StringComparison.OrdinalIgnoreCase))
        {
            return CredentialVaultProvider.OnePasswordConnect;
        }

        if (string.Equals(scheme, "bw", StringComparison.OrdinalIgnoreCase))
        {
            return CredentialVaultProvider.Vaultwarden;
        }

        if (string.Equals(scheme, "pinvault", StringComparison.OrdinalIgnoreCase))
        {
            return CredentialVaultProvider.PinVault;
        }

        return null;
    }
}
