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
        services.TryAddSingleton<ISecretStatus>(static sp => new RingZeroVaultSecretStatus(sp));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<Microsoft.Extensions.Http.IHttpMessageHandlerBuilderFilter, IntoChat.Provisioning.Http.RingZeroSlotProxyHttpFilter>());

        return services;
    }
}

internal sealed class RingZeroVaultSecretStatus(IServiceProvider services) : ISecretStatus
{
    public async ValueTask<bool> IsConfiguredAsync(BrainId brain, string secretKey, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(secretKey))
        {
            return false;
        }

        var scope = string.IsNullOrWhiteSpace(brain.Value) ? "local" : brain.Value;
        var resolved = await RingZeroSecretLookup.TryResolveAsync(services, scope, secretKey, ct).ConfigureAwait(false);
        return !string.IsNullOrWhiteSpace(resolved);
    }
}

internal static class RingZeroSecretLookup
{
    public static async ValueTask<string?> TryResolveAsync(
        IServiceProvider services,
        string scopeOrBrain,
        string secretName,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(services);
        if (string.IsNullOrWhiteSpace(secretName))
        {
            return null;
        }

        var cleanScope = string.IsNullOrWhiteSpace(scopeOrBrain) ? "local" : scopeOrBrain.Trim();
        var cleanName = secretName.Trim();
        var providerName = ExtractProviderName(cleanName);
        var fieldCandidates = BuildFieldCandidates(cleanName, providerName);
        var vaultKeys = BuildVaultKeys(cleanScope);

        if (services.GetService<CallerAuthority>() is { } edge)
        {
            foreach (var (vaultKey, principal) in vaultKeys)
            {
                foreach (var field in fieldCandidates)
                {
                    try
                    {
                        var secretRef = new SecretRef
                        {
                            Reference = $"secret://{principal}/{field}",
                            Label = field,
                            Status = SecretStatus.Set,
                        };
                        var resolved = await edge.AsKernel(
                            new BrainId("local"),
                            () => SiloNeurons.Get<IVault>(services, vaultKey).Resolve(secretRef).WaitAsync(ct))
                            .ConfigureAwait(false);
                        if (!string.IsNullOrWhiteSpace(resolved))
                        {
                            return resolved.Trim();
                        }
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        _ = ex;
                    }
                }
            }
        }

        if (services.GetService<IConfiguration>() is { } config)
        {
            var configCandidates = new List<string?>
            {
                config[$"IntoChatOS:Software:intochat:assistant:Providers:{providerName}:ApiKey"],
                config[$"IntoChatOS:Software:intochat:assistant:Secrets:{cleanName}"],
                config[$"IntoChatOS:Software:intochat:assistant:Secrets:{providerName}"],
                config[$"IntoChatOS:Software:intochat:browser:Secrets:{providerName}"],
                config[$"Integrations:{providerName}:apiKey"],
            };

            switch (providerName.ToLowerInvariant())
            {
                case "intochat":
                    configCandidates.Add(config["INTOCHAT_API_KEY"]);
                    configCandidates.Add(config["GEMINI_API_KEY"]);
                    configCandidates.Add(config["GOOGLE_API_KEY"]);
                    break;
                case "openrouter":
                    configCandidates.Add(config["OPENROUTER_API_KEY"]);
                    break;
                case "openai":
                    configCandidates.Add(config["OPENAI_API_KEY"]);
                    break;
                case "anthropic":
                    configCandidates.Add(config["ANTHROPIC_API_KEY"]);
                    break;
                case "google":
                case "gemini":
                    configCandidates.Add(config["GEMINI_API_KEY"]);
                    configCandidates.Add(config["GOOGLE_API_KEY"]);
                    break;
                case "huggingface":
                    configCandidates.Add(config["HF_TOKEN"]);
                    configCandidates.Add(config["HUGGING_FACE_HUB_TOKEN"]);
                    break;
            }

            foreach (var candidate in configCandidates)
            {
                if (!string.IsNullOrWhiteSpace(candidate))
                {
                    return candidate.Trim();
                }
            }
        }

        return null;
    }

    private static string ExtractProviderName(string name)
    {
        if (name.StartsWith("provider.", StringComparison.OrdinalIgnoreCase)
            && name.EndsWith(".api_key", StringComparison.OrdinalIgnoreCase)
            && name.Length > "provider..api_key".Length)
        {
            return name["provider.".Length..^".api_key".Length];
        }

        if (name.StartsWith("provider:", StringComparison.OrdinalIgnoreCase))
        {
            return name["provider:".Length..];
        }

        return name;
    }

    private static string[] BuildFieldCandidates(string cleanName, string providerName)
    {
        var list = new List<string>(4) { cleanName };
        var dotted = $"provider.{providerName}.api_key";
        var colon = IVault.ProviderSecret(providerName);
        if (!list.Contains(dotted, StringComparer.OrdinalIgnoreCase)) { list.Add(dotted); }
        if (!list.Contains(colon, StringComparer.OrdinalIgnoreCase)) { list.Add(colon); }
        if (!list.Contains(providerName, StringComparer.OrdinalIgnoreCase)) { list.Add(providerName); }
        return [.. list];
    }

    private static (string VaultKey, string Principal)[] BuildVaultKeys(string scope)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var keys = new List<(string VaultKey, string Principal)>(6);

        void Add(string vaultKey, string principal)
        {
            if (seen.Add(vaultKey))
            {
                keys.Add((vaultKey, principal));
            }
        }

        Add(IVault.ForBrain(scope), scope);
        Add(IVault.Key(scope), scope);
        Add(IVault.Key("owner"), "owner");
        Add(IVault.Key("local-owner"), "local-owner");
        Add(IVault.ForBrain("local"), "local");
        return [.. keys];
    }
}
