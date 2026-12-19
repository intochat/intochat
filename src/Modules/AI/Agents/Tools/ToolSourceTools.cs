using System.Text.Json;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Runtime.Http.Surface;
using IntoChat.OS.Modules.ArtCraft;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI.Agents.Tools;

internal static partial class ToolSourceTools
{
    public const string ToolSourceContract = "IntoChat.OS.Modules.Tools.IToolSource";

    public static Task<IReadOnlyList<AIFunction>> For(
        NeuronSurface surface, IReadOnlyList<Type> contracts, EdgeAuthority? edge, string conversation, CancellationToken ct, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(surface);
        ArgumentNullException.ThrowIfNull(contracts);
        return For(surface.List, surface.Call, contracts, edge, conversation, ct, logger ?? NullLogger.Instance);
    }

    public static async Task<IReadOnlyList<AIFunction>> ForKeys(
        NeuronSurface surface, IReadOnlyList<string> sourceKeys, EdgeAuthority? edge, string conversation, CancellationToken ct, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(surface);
        ArgumentNullException.ThrowIfNull(sourceKeys);
        if (sourceKeys.Count == 0) { return []; }
        var log = logger ?? NullLogger.Instance;
        var (toolSourceTypes, byConnectorAlias) = await ToolSourceDiscovery.DiscoverToolSourcesAsync(surface, ct, log).ConfigureAwait(false);
        if (toolSourceTypes.Count == 0) { return []; }
        var ownerBrain = ToolSourceDiscovery.ResolveOwnerBrain(edge, conversation);
        var resolvedSources = await ToolSourceDiscovery.ResolveSourceKeysAsync(surface, sourceKeys, toolSourceTypes, byConnectorAlias, ownerBrain, conversation, ct, log).ConfigureAwait(false);
        return resolvedSources.Count == 0 ? [] : await ForKeys(surface.Call, resolvedSources, edge, conversation, ct, log).ConfigureAwait(false);
    }

    internal static async Task<IReadOnlyList<AIFunction>> ForKeys(
        Func<string, string, string, string, CancellationToken, Task<JsonElement?>> call,
        IReadOnlyList<(string ContractName, string Key)> sources, EdgeAuthority? edge, string conversation, CancellationToken ct, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(call);
        ArgumentNullException.ThrowIfNull(sources);
        var log = logger ?? NullLogger.Instance;
        var ownerBrain = ToolSourceDiscovery.ResolveOwnerBrain(edge, conversation);
        var tools = new List<AIFunction>();
        var seenNames = new HashSet<string>(StringComparer.Ordinal);
        var seenKeys = new HashSet<string>(StringComparer.Ordinal);

        foreach (var (contractName, rawKey) in sources)
        {
            if (string.IsNullOrWhiteSpace(contractName) || string.IsNullOrWhiteSpace(rawKey)) { continue; }
            var key = rawKey.Trim();
            if (!IsSameBrainSource(key, ownerBrain)) { LogDeniedCrossBrainToolSource(log, key, conversation, ownerBrain); continue; }
            if (seenKeys.Add(key)) { await ToolSourceSchemaHelper.AppendToolsFromSourceAsync(call, contractName, key, edge, conversation, seenNames, tools, ct, log).ConfigureAwait(false); }
        }

        return tools;
    }

    internal static async Task<IReadOnlyList<AIFunction>> For(
        Func<string, CancellationToken, Task<IReadOnlyList<NeuronInstance>>> list,
        Func<string, string, string, string, CancellationToken, Task<JsonElement?>> call,
        IReadOnlyList<Type> contracts, EdgeAuthority? edge, string conversation, CancellationToken ct, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(call);
        ArgumentNullException.ThrowIfNull(contracts);

        var log = logger ?? NullLogger.Instance;
        var tools = new List<AIFunction>();
        var seenNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var contract in contracts)
        {
            if (contract is null || !ToolSourceDiscovery.IsToolSource(contract) || string.IsNullOrWhiteSpace(contract.FullName)) { continue; }
            await AppendContractInstancesAsync(list, call, contract.FullName, edge, conversation, seenNames, tools, ct, log).ConfigureAwait(false);
        }

        return tools;
    }

    internal static bool IsSameBrainSource(string key, string ownerBrain)
        => !string.IsNullOrWhiteSpace(key) && !string.IsNullOrWhiteSpace(ownerBrain) && key.StartsWith(ownerBrain + "/", StringComparison.Ordinal);

    internal static bool IsArtCraftStudioConnectionKey(string? key)
        => !string.IsNullOrWhiteSpace(key) && ConnectionKeys.TryParse(key.Trim(), out var parsed)
            && string.Equals(parsed.ConnectorId, "mcp", StringComparison.OrdinalIgnoreCase) && ArtCraftCatalog.IsArtCraftApp(parsed.ConnectionId);

    internal static string NameOf(string sourceKey, string tool) => ToolSourceSchemaHelper.NameOf(sourceKey, tool);
    internal static string LastSegment(string key) => ToolSourceSchemaHelper.LastSegment(key);
    internal static bool TryGetProperty(JsonElement obj, string camel, string pascal, out JsonElement value) => ToolSourceSchemaHelper.TryGetProperty(obj, camel, pascal, out value);
    internal static string? GetString(JsonElement obj, string camel, string pascal) => ToolSourceSchemaHelper.GetString(obj, camel, pascal);

    private static async Task AppendContractInstancesAsync(
        Func<string, CancellationToken, Task<IReadOnlyList<NeuronInstance>>> list,
        Func<string, string, string, string, CancellationToken, Task<JsonElement?>> call,
        string contractName, EdgeAuthority? edge, string conversation, HashSet<string> seenNames, List<AIFunction> tools, CancellationToken ct, ILogger log)
    {
        IReadOnlyList<NeuronInstance> instances;
        try { instances = await list(contractName, ct).ConfigureAwait(false); }
        catch (Exception error) when (error is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            LogListToolSourceInstancesFailed(log, error, contractName);
            return;
        }

        foreach (var instance in instances)
        {
            if (!IsArtCraftStudioConnectionKey(instance.Key))
            {
                await ToolSourceSchemaHelper.AppendToolsFromSourceAsync(call, contractName, instance.Key, edge, conversation, seenNames, tools, ct, log).ConfigureAwait(false);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Denied cross-brain tool source '{SourceKey}' for conversation '{Conversation}' (owner brain '{OwnerBrain}').")]
    private static partial void LogDeniedCrossBrainToolSource(ILogger logger, string sourceKey, string conversation, string ownerBrain);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Swallowed failure: listing tool source instances for {ContractName}")]
    private static partial void LogListToolSourceInstancesFailed(ILogger logger, Exception error, string contractName);
}
