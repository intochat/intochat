using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Reflection;
using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Catalog;
using DigitalBrain.Capabilities.Connections.Requests;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Http.Surface;
using IntoChat.OS.Kernel.Composition.Kernel;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Modules.Identity.Contracts.Grants;
using IntoChat.OS.Modules.Identity.Contracts.Integrations;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Kernel.Platform;

internal static partial class BrainCall
{
    private static readonly ConcurrentDictionary<Type, BrainCapability?> CapabilityCache = new();
    private static readonly ConcurrentDictionary<Type, bool> GuestDeniedCache = new();
    private static readonly FrozenDictionary<string, Type> StaticContractCatalog = BuildStaticContractCatalog();

    private static readonly FrozenDictionary<string, BrainCapability> FallbackShortNameCapabilities =
        new Dictionary<string, BrainCapability>(StringComparer.Ordinal)
        {
            ["IOsVault"] = BrainCapability.DurableSecrets,
            ["IVault"] = BrainCapability.DurableSecrets,
            ["ISecretVault"] = BrainCapability.DurableSecrets,
            ["IReminder"] = BrainCapability.BackgroundAutomation,
            ["ITimer"] = BrainCapability.BackgroundAutomation,
            ["IDeviceEnrollment"] = BrainCapability.DeviceEnrollment,
            ["IDeviceLink"] = BrainCapability.DeviceEnrollment,
            ["IConnection"] = BrainCapability.ExternalConnector,
            ["IRepository"] = BrainCapability.ExternalConnector,
            ["ILinearIssue"] = BrainCapability.ExternalConnector,
            ["IIntegration"] = BrainCapability.ExternalConnector,
        }.ToFrozenDictionary(StringComparer.Ordinal);

    internal static async Task EnforceCapabilityAsync(
        IServiceProvider services,
        Caller caller,
        string brainId,
        string? contract,
        string? key,
        NeuronSurface? surface,
        CancellationToken ct)
    {
        var isGuest = GuestSurface.Is(caller);
        var isEphemeral = services.GetService<IBrainResidencyRegistry>()?.TryGetEphemeral(brainId, out _) == true;
        if (!isGuest && !isEphemeral) { return; }
        var resolved = surface is not null
            ? await surface.TryResolveContract(contract ?? string.Empty, ct).ConfigureAwait(false)
            : TryResolveStaticContract(contract);
        if (isGuest && IsAdminContract(resolved, contract))
        {
            throw new UnauthorizedAccessException("An ephemeral guest session cannot access administrative identity neurons.");
        }

        if (ClassifyCapability(key, resolved, contract) is { } match)
        {
            await EvaluatePolicyAsync(services, brainId, match.Capability, match.Resource, ct).ConfigureAwait(false);
        }
    }

    private static async Task EvaluatePolicyAsync(
        IServiceProvider services,
        string brainId,
        BrainCapability capability,
        string? resource,
        CancellationToken ct)
    {
        if (services.GetService<IBrainCapabilityPolicy>() is { } policy)
        {
            var decision = await policy.EvaluateAsync(brainId, capability, resource, ct).ConfigureAwait(false);
            if (!decision.Allowed) { throw new ClaimRequiredException(decision); }
            return;
        }

        throw new ClaimRequiredException(CapabilityDecision.RequireClaim(
            capability,
            "Sign in to claim your workspace to unlock this capability.",
            resource));
    }

    internal static (BrainCapability Capability, string? Resource)? ClassifyCapability(
        string? key,
        Type? resolvedContract,
        string? contractName = null)
    {
        var keyText = key?.Trim() ?? string.Empty;
        if (ConnectionKeys.TryParse(keyText, out var parsedConn))
        {
            return (BrainCapability.ExternalConnector, parsedConn.ConnectorId);
        }

        if (resolvedContract is null) { return ClassifyByNameFallback(contractName, keyText); }
        var capability = CapabilityCache.GetOrAdd(resolvedContract, ResolveContractCapability);
        return capability is { } cap ? (cap, resolvedContract.Name) : ClassifyByNameFallback(contractName ?? resolvedContract.FullName, keyText);
    }

    private static BrainCapability? ResolveContractCapability(Type t)
        => t.GetCustomAttribute<RequiresCapabilityAttribute>(inherit: true)?.Capability
            ?? t.Assembly.GetCustomAttribute<RequiresCapabilityAttribute>()?.Capability
            ?? (typeof(IConnection).IsAssignableFrom(t)
                || typeof(IConnectionInbound).IsAssignableFrom(t)
                || typeof(IConnectionCatalog).IsAssignableFrom(t)
                || typeof(IConnectionRequests).IsAssignableFrom(t)
                || typeof(IIntegration).IsAssignableFrom(t)
                ? BrainCapability.ExternalConnector
                : null);

    private static (BrainCapability Capability, string? Resource)? ClassifyByNameFallback(string? contractName, string keyText)
    {
        var text = contractName?.Trim() ?? string.Empty;
        if (text.Length == 0 && keyText.Length == 0) { return null; }
        var shortName = text.Contains('.', StringComparison.Ordinal) ? text[(text.LastIndexOf('.') + 1)..] : text;
        if (FallbackShortNameCapabilities.TryGetValue(shortName, out var cap)) { return (cap, shortName); }
        if (text.Contains(".Secrets.", StringComparison.OrdinalIgnoreCase) || keyText.EndsWith("/vault", StringComparison.OrdinalIgnoreCase))
        {
            return (BrainCapability.DurableSecrets, shortName.Length > 0 ? shortName : "vault");
        }
        if (text.Contains(".Time.", StringComparison.OrdinalIgnoreCase)) { return (BrainCapability.BackgroundAutomation, shortName); }
        if (text.Contains(".Devices.", StringComparison.OrdinalIgnoreCase)) { return (BrainCapability.DeviceEnrollment, shortName); }
        return null;
    }

    internal static bool IsAdminContract(Type? resolvedContract, string? contractName = null)
        => (resolvedContract is not null
            && GuestDeniedCache.GetOrAdd(resolvedContract, static t =>
                t.IsDefined(typeof(InternalAttribute), inherit: false)
                || t.IsDefined(typeof(GuestDeniedAttribute), inherit: true)))
            || (contractName?.Trim() is { Length: > 0 } name
                && (string.Equals(name, "IDirectory", StringComparison.Ordinal)
                    || name.EndsWith(".IDirectory", StringComparison.Ordinal)));

    private static Type? TryResolveStaticContract(string? contract)
    {
        if (string.IsNullOrWhiteSpace(contract)) { return null; }
        var trimmed = contract.Trim();
        return KernelInvocationSink.ContractOf(trimmed)
            ?? (StaticContractCatalog.TryGetValue(trimmed, out var hit) ? hit : null);
    }

    private static FrozenDictionary<string, Type> BuildStaticContractCatalog()
    {
        Type[] types =
        [
            typeof(IConnection), typeof(IConnectionInbound), typeof(IConnectionCatalog), typeof(IConnectionRequests),
            typeof(IIntegration), typeof(ISecretVaultPort), typeof(DigitalBrain.Identity.Local.Directory.IDirectory),
        ];
        var map = new Dictionary<string, Type>(StringComparer.Ordinal);
        foreach (var type in types)
        {
            if (type.FullName is not null) { map[type.FullName] = type; }
            _ = map.TryAdd(type.Name, type);
        }

        return map.ToFrozenDictionary(StringComparer.Ordinal);
    }
}
