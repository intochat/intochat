using IntoChat.Access;
using IntoChat.Capabilities.Connections;
using IntoChat.Host.Http.Surface;
using IntoChat.Contracts;
using IntoChat.Modules.Tools;
using Microsoft.Extensions.Logging;

namespace IntoChat.Modules.AI.Agents.Tools;

internal static partial class ToolSourceDiscovery
{
    public static bool IsToolSource(Type contract) => typeof(IToolSource).IsAssignableFrom(contract);

    public static async Task<(List<Type> Types, Dictionary<string, string> Aliases)> DiscoverToolSourcesAsync(
        NeuronSurface surface,
        CancellationToken ct,
        ILogger log)
    {
        var toolSourceTypes = new List<Type>();
        var byConnectorAlias = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var name in await surface.Contracts(ct).ConfigureAwait(false))
        {
            Type type;
            try { type = surface.FindContract(name); }
            catch (Exception error) when (error is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                LogResolveContractFailed(log, error, name);
                continue;
            }

            if (!IsToolSource(type) || string.IsNullOrWhiteSpace(type.FullName)) { continue; }
            toolSourceTypes.Add(type);
            var described = ContractCatalog.Describe(type);
            if (!string.IsNullOrWhiteSpace(described.DefaultNeuronType)) { byConnectorAlias.TryAdd(described.DefaultNeuronType, type.FullName); }
            if (!string.IsNullOrWhiteSpace(described.Alias)) { byConnectorAlias.TryAdd(described.Alias, type.FullName); }
        }

        return (toolSourceTypes, byConnectorAlias);
    }

    public static async Task<List<(string ContractName, string Key)>> ResolveSourceKeysAsync(
        NeuronSurface surface,
        IReadOnlyList<string> sourceKeys,
        List<Type> toolSourceTypes,
        Dictionary<string, string> byConnectorAlias,
        string ownerBrain,
        string conversation,
        CancellationToken ct,
        ILogger log)
    {
        var resolved = new List<(string ContractName, string Key)>(sourceKeys.Count);
        Dictionary<string, string>? fallbackMap = null;
        foreach (var rawKey in sourceKeys)
        {
            if (string.IsNullOrWhiteSpace(rawKey)) { continue; }
            var key = rawKey.Trim();
            if (!ToolSourceTools.IsSameBrainSource(key, ownerBrain)) { LogDeniedCrossBrainToolSource(log, key, conversation, ownerBrain); continue; }
            if (ConnectionKeys.TryParse(key, out var parsed) && byConnectorAlias.TryGetValue(parsed.ConnectorId, out var contractName))
            {
                resolved.Add((contractName, key));
                continue;
            }

            fallbackMap ??= await IndexToolSourceKeysAsync(surface, toolSourceTypes, ct, log).ConfigureAwait(false);
            if (fallbackMap.TryGetValue(key, out var matchedContract)) { resolved.Add((matchedContract, key)); }
            else if (toolSourceTypes.Count == 1 && toolSourceTypes[0].FullName is { Length: > 0 } onlyContract) { resolved.Add((onlyContract, key)); }
        }

        return resolved;
    }

    public static string ResolveOwnerBrain(CallerAuthority? edge, string? conversation)
    {
        if (!string.IsNullOrWhiteSpace(conversation) && conversation.Contains('/', StringComparison.Ordinal))
        {
            var fromConversation = BrainExtensions.BrainOf(conversation);
            if (!string.IsNullOrWhiteSpace(fromConversation)) { return fromConversation; }
        }

        if (edge?.Current?.Brain.Value is { Length: > 0 } callerBrain) { return callerBrain; }
        if (!string.IsNullOrWhiteSpace(conversation) && conversation.IndexOf(':', StringComparison.Ordinal) is > 0 and var sep && BrainId.TryParse(conversation[..sep], out var parsedBrain))
        {
            return parsedBrain.Value;
        }

        return string.Empty;
    }

    private static async Task<Dictionary<string, string>> IndexToolSourceKeysAsync(NeuronSurface surface, List<Type> toolSourceTypes, CancellationToken ct, ILogger log)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var type in toolSourceTypes)
        {
            if (string.IsNullOrWhiteSpace(type.FullName)) { continue; }
            try
            {
                foreach (var instance in await surface.List(type.FullName, ct).ConfigureAwait(false)) { map.TryAdd(instance.Key, type.FullName); }
            }
            catch (Exception error) when (error is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                LogIndexToolSourceKeysFailed(log, error, type.FullName);
            }
        }

        return map;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Swallowed failure: resolving hosted contract {ContractName}")]
    private static partial void LogResolveContractFailed(ILogger logger, Exception error, string contractName);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Denied cross-brain tool source '{SourceKey}' for conversation '{Conversation}' (owner brain '{OwnerBrain}').")]
    private static partial void LogDeniedCrossBrainToolSource(ILogger logger, string sourceKey, string conversation, string ownerBrain);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Swallowed failure: indexing tool source keys for {TypeName}")]
    private static partial void LogIndexToolSourceKeysFailed(ILogger logger, Exception error, string typeName);
}
