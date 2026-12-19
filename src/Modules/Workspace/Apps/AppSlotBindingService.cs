using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Requests;
using DigitalBrain.Confirmation;
using DigitalBrain.Invocation;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps;

internal sealed class AppSlotBindingService(
    IEnumerable<IAppStorageHook> storageHooks,
    ILogger<AppNeuron> logger,
    Func<AppState> readState,
    Func<string> brainId,
    Func<string> fullKey,
    Func<IConnectionRequests?> connectionCatalog,
    Func<CancellationToken, Task<Dictionary<string, string>>> readConnections,
    Func<IReadOnlyDictionary<string, string>, CancellationToken, Task> bindConnections)
{
    public async Task<(Dictionary<string, string>? Canonical, string? Refusal)> ResolveAsync(
        AppManifest manifest, IReadOnlyDictionary<string, string> requested, CancellationToken ct)
    {
        var canonical = new Dictionary<string, string>(requested.Count, StringComparer.Ordinal);
        ConnectionSummary[]? cached = null;
        var loaded = false;

        foreach (var (slotName, rawTarget) in requested)
        {
            if (string.IsNullOrWhiteSpace(slotName) || string.IsNullOrWhiteSpace(rawTarget))
            {
                return (null, "Every slot binding requires a slot name and connection key.");
            }
            var slot = manifest.Slots.FirstOrDefault(s => string.Equals(s.Name, slotName, StringComparison.Ordinal));
            if (slot is null) { return (null, $"This app has no connection named {slotName}."); }

            var (resolvedKey, refusal, connections, didLoad) = await ResolveSingleSlotAsync(slot, rawTarget.Trim(), cached, loaded, ct).ConfigureAwait(true);
            cached = connections;
            loaded = didLoad;
            if (refusal is not null) { return (null, refusal); }
            canonical[slot.Name] = resolvedKey!;
        }
        return (canonical, null);
    }

    private async Task<(string? Key, string? Refusal, ConnectionSummary[]? Cached, bool Loaded)> ResolveSingleSlotAsync(
        AppSlot slot, string target, ConnectionSummary[]? cached, bool loaded, CancellationToken ct)
    {
        if (!loaded) { cached = await TryLoadCatalogAsync(ct).ConfigureAwait(true); loaded = true; }
        if (ConnectionKeys.TryParse(target, out var parsed))
        {
            if (!string.Equals(parsed.BrainId, brainId(), StringComparison.Ordinal))
            {
                return (null, $"Connection '{target}' does not belong to this brain.", cached, loaded);
            }
            return (target, ValidateCanonicalTarget(slot, target, parsed, cached), cached, loaded);
        }
        if (cached is not null)
        {
            var matched = cached
                .Where(c => string.Equals(c.Id, target, StringComparison.Ordinal) && SatisfiesSlot(slot, c))
                .OrderByDescending(static c => string.Equals(c.Status, "connected", StringComparison.Ordinal))
                .FirstOrDefault();
            if (matched is not null) { return (matched.Neuron, null, cached, loaded); }
        }
        if (!string.IsNullOrWhiteSpace(slot.Connector))
        {
            return (ConnectionKeys.For(brainId(), slot.Connector, target), null, cached, loaded);
        }
        return (null, $"Choose a {slot.Binds} connection for {slot.Name} using its canonical connection key.", cached, loaded);
    }

    private static string? ValidateCanonicalTarget(
        AppSlot slot, string target, (string BrainId, string ConnectorId, string ConnectionId) parsed, ConnectionSummary[]? connections)
    {
        var matched = connections?.FirstOrDefault(c => string.Equals(c.Neuron, target, StringComparison.Ordinal));
        if (matched is not null)
        {
            return SatisfiesSlot(slot, matched)
                ? null
                : $"Connection '{target}' does not satisfy {slot.Binds} for slot '{slot.Name}'.";
        }
        return slot.Capability is null && !string.Equals(parsed.ConnectorId, slot.Connector, StringComparison.Ordinal)
            ? $"Connection '{target}' does not match connector '{slot.Connector}' for slot '{slot.Name}'."
            : null;
    }

    private static bool SatisfiesSlot(AppSlot slot, ConnectionSummary connection)
        => slot.Capability is { Length: > 0 } cap
            ? AppCapabilities.Satisfies(connection.Provides, cap)
            : string.Equals(connection.Kind, slot.Connector, StringComparison.Ordinal);

    private async Task<ConnectionSummary[]?> TryLoadCatalogAsync(CancellationToken ct)
    {
        if (connectionCatalog() is not { } catalog) { return null; }
        try { return await catalog.ListConnections().WaitAsync(ct).ConfigureAwait(true); }
        catch (Exception error) when (error is InvalidOperationException or BindingException)
        {
            logger.LogDebug(error, "Connection catalog unavailable while validating slot bindings for app {App}.", fullKey());
            return null;
        }
    }

    public async Task RequireRebindableAsync(IReadOnlyDictionary<string, string> requested, CancellationToken ct)
    {
        var bound = await readConnections(ct).ConfigureAwait(true);
        foreach (var (slot, id) in requested)
        {
            if (bound.TryGetValue(slot, out var current) && string.Equals(current, id, StringComparison.Ordinal)) { continue; }
            foreach (var hook in storageHooks)
            {
                await hook.RequireRebindable(readState().BrainScopeId ?? string.Empty, fullKey(), slot, ct).ConfigureAwait(true);
            }
        }
    }

    public static async Task<string?> EnsureUniqueAgentHandleAsync(
        IServiceProvider? services, string brainId, string selfName, string? handle)
    {
        if (string.IsNullOrWhiteSpace(handle)) { return null; }
        var proxies = services?.GetService(typeof(DigitalBrain.Neurons.INeuronProxies)) as DigitalBrain.Neurons.INeuronProxies;
        var observer = services?.GetService(typeof(DigitalBrain.Kernel.IBrainObserver)) as DigitalBrain.Kernel.IBrainObserver;
        if (proxies is null || observer is null) { return null; }
        var normalized = AppAgentHandle.Normalize(handle);
        var others = await InstalledApps.Read(proxies, observer, brainId, CancellationToken.None, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { selfName }).ConfigureAwait(true);
        foreach (var (otherName, snapshot) in others)
        {
            if (snapshot.Manifest?.Agent?.Handle is { Length: > 0 } existing && AppAgentHandle.TryNormalize(existing, out var otherNorm, out _)
                && string.Equals(otherNorm, normalized, StringComparison.Ordinal))
            {
                return $"Handle '{normalized}' is already assigned to specialist '{otherName}'. Choose a unique handle.";
            }
        }
        return null;
    }
}
