using System.Globalization;
using System.Reflection;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Graph;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.Units;
using Grpc.Core;
using IntoChat.OS.Apps.Creator;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Custody.PinVault;
using IntoChat.OS.Kernel.Platform.Proto;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.RelateDb;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Kernel.Platform.BrainTelemetry;

public sealed partial class WholeBrainGraphService
{
    private static readonly (string Id, string Label, string Contract)[] CoreLobes =
    [
        ("lobe:chat", "Chat & Conversations", "lobe.chat"),
        ("lobe:memory", "Memory", "lobe.memory"),
        ("lobe:identity", "Identity & Vault", "lobe.identity"),
        ("lobe:devbox", "DevBox & Engineering", "lobe.devbox"),
        ("lobe:relatedb", "RelateDB", "lobe.relatedb"),
        ("lobe:integrations", "Integrations & Twins", "lobe.integrations"),
        ("lobe:ui", "UI & Shell", "lobe.ui"),
    ];

    private static readonly string[] RelateLabelKeys = ["name", "title", "identifier", "id", "slug"];

    private static readonly (string LobeId, string[] Keywords)[] LobeKeywordRules =
    [
        ("lobe:memory", ["memory", "knowledge", "journal"]),
        ("lobe:chat", ["conversation", "ai.", "chat", "llm"]),
        ("lobe:identity", ["identity", "secret", "vault", "grant", "friend"]),
        ("lobe:devbox", ["devbox", "roslyn", "sandbox", "creator", "behavior", "script"]),
        ("lobe:relatedb", ["relate"]),
        ("lobe:integrations", ["github", "linear", "gmail", "drive", "salesforce", "azure", "postgres", "clickhouse", "windows", "mcp", "connection", "integration"]),
    ];

    private static readonly (string LobeId, string[] Prefixes)[] SignalPrefixRules =
    [
        ("lobe:chat", ["conversation.", "ino."]),
        ("lobe:memory", ["ai.memory"]),
        ("lobe:identity", ["identity.", "secrets.", "friends."]),
        ("lobe:relatedb", ["relate."]),
        ("lobe:devbox", ["devbox.", "behavior.", "synapse."]),
        ("lobe:integrations", ["github.", "linear.", "connection.", "mcp."]),
    ];


    private static void AddBehaviorEdges(
        BrainTopologyGraph graph,
        string behaviorNodeId,
        IReadOnlyList<string> subscribedSignals,
        IReadOnlyList<string> scopedContracts,
        IReadOnlyDictionary<string, string> contractByAlias,
        IReadOnlySet<string> experienceIds)
    {
        foreach (var signal in subscribedSignals)
        {
            if (!string.IsNullOrWhiteSpace(signal))
            {
                var sourceLobe = ResolveSignalLobe(signal);
                graph.UpsertEdge($"sub:{sourceLobe}->{behaviorNodeId}:{signal}", sourceLobe, behaviorNodeId, "subscription", signal);
            }
        }

        foreach (var contract in scopedContracts)
        {
            if (!string.IsNullOrWhiteSpace(contract))
            {
                var targetId = ResolveContractTargetNode(graph, contract, contractByAlias, experienceIds);
                var label = BrainActivityHub.ShortContractName(contract);
                graph.UpsertEdge($"scope:{behaviorNodeId}->{targetId}:{label}", behaviorNodeId, targetId, "scoped_call", label);
            }
        }
    }

    private static string ResolveContractTargetNode(
        BrainTopologyGraph graph,
        string contract,
        IReadOnlyDictionary<string, string> contractByAlias,
        IReadOnlySet<string> experienceIds)
    {
        var shortName = BrainActivityHub.ShortContractName(contract);
        if (graph.FindNodeByContract(contract, shortName) is { } match)
        {
            return match;
        }

        if (contractByAlias.TryGetValue(contract, out var mapped)
            && graph.FindNodeByContract(mapped, shortName) is { } mappedMatch)
        {
            return mappedMatch;
        }

        return ResolveLobeId(contract, contract, experienceIds);
    }

    private static string EnsureNodeIdFromString(
        BrainTopologyGraph graph,
        string rawId,
        IReadOnlyDictionary<string, string> contractByAlias,
        IReadOnlySet<string> experienceIds)
    {
        if (NeuronId.TryParse(rawId, out var parsed))
        {
            return EnsureNeuronNode(graph, parsed, contractByAlias, experienceIds);
        }

        if (!graph.HasNode(rawId))
        {
            var label = rawId.Split('/') is { Length: > 2 } parts ? string.Join('/', parts[2..]) : rawId;
            graph.UpsertNode(
                rawId,
                label,
                ClassifyNeuronKind(rawId),
                tier: 1,
                ResolveLobeId(rawId, null, experienceIds),
                rawId,
                weight: 0.9,
                graph.IsRecentlyActive(rawId));
        }

        return rawId;
    }

    private static string EnsureNeuronNode(
        BrainTopologyGraph graph,
        NeuronId neuronId,
        IReadOnlyDictionary<string, string> contractByAlias,
        IReadOnlySet<string> experienceIds)
    {
        var nodeId = neuronId.ToString();
        if (!graph.HasNode(nodeId))
        {
            var contract = contractByAlias.TryGetValue(neuronId.Type, out var c) ? c : neuronId.Type;
            graph.UpsertNode(
                nodeId,
                FormatNeuronLabel(neuronId),
                ClassifyNeuronKind(neuronId.Type),
                tier: 1,
                ResolveLobeId(neuronId.Type, contract, experienceIds),
                contract,
                weight: 0.9,
                graph.IsRecentlyActive(nodeId));
        }

        return nodeId;
    }

    private static NeuronId NormalizeInstanceNeuronId(BrainId brain, string type, string key)
    {
        if (NeuronId.TryParse(key, out var parsed))
        {
            return parsed;
        }

        var prefix = brain.Value + "/";
        var normalizedKey = key.StartsWith(prefix, StringComparison.Ordinal) ? key[prefix.Length..] : key;
        return new NeuronId(brain, type, normalizedKey);
    }

    private static string FormatNeuronLabel(NeuronId id)
        => id.Key is "default" or "main" ? id.Type : $"{id.Type}/{id.Key}";

    private static string ShortScriptLabel(string scriptId)
    {
        var slash = scriptId.LastIndexOf('/');
        return slash >= 0 && slash < scriptId.Length - 1 ? scriptId[(slash + 1)..] : scriptId;
    }

    private static string ClassifyNeuronKind(string type)
    {
        if (type.StartsWith("ino.", StringComparison.Ordinal))
        {
            return "builtin_behavior";
        }

        if (type.StartsWith("control.", StringComparison.Ordinal))
        {
            return "control";
        }

        if (type.StartsWith("app.", StringComparison.Ordinal))
        {
            return "app";
        }

        return string.Equals(type, "script", StringComparison.Ordinal) ? "behavior_script" : "twin";
    }

    private static string? ResolveBuiltinNeuronType(string scriptId) => scriptId switch
    {
        CreatorBehaviorCatalog.DefaultRouterId => "ino.router",
        CreatorBehaviorCatalog.DefaultReplyId => "ino.reply",
        CreatorBehaviorCatalog.DefaultMemoryConsolidatorId => "ino.memory-consolidator",
        _ => null,
    };

    private static string? ResolveBuiltinScriptId(string neuronType) => neuronType switch
    {
        "ino.router" => CreatorBehaviorCatalog.DefaultRouterId,
        "ino.reply" => CreatorBehaviorCatalog.DefaultReplyId,
        "ino.memory-consolidator" => CreatorBehaviorCatalog.DefaultMemoryConsolidatorId,
        _ => null,
    };

    internal static string ResolveLobeId(string typeOrAlias, string? experienceOrContract, IReadOnlySet<string> experienceIds)
    {
        if (!string.IsNullOrWhiteSpace(experienceOrContract) && experienceIds.Contains(experienceOrContract))
        {
            return $"lobe:exp:{experienceOrContract}";
        }

        if (typeOrAlias.StartsWith("app.screen.", StringComparison.OrdinalIgnoreCase))
        {
            var appId = ExtractFirstDotSegment(typeOrAlias.AsSpan("app.screen.".Length));
            if (experienceIds.Contains(appId))
            {
                return $"lobe:exp:{appId}";
            }
        }
        else if (typeOrAlias.StartsWith("app.", StringComparison.OrdinalIgnoreCase))
        {
            var appId = ExtractFirstDotSegment(typeOrAlias.AsSpan("app.".Length));
            if (experienceIds.Contains(appId))
            {
                return $"lobe:exp:{appId}";
            }
        }
        else if (experienceIds.Contains(typeOrAlias))
        {
            return $"lobe:exp:{typeOrAlias}";
        }

        if (typeOrAlias.StartsWith("ino.", StringComparison.OrdinalIgnoreCase))
        {
            return "lobe:chat";
        }

        foreach (var (lobeId, keywords) in LobeKeywordRules)
        {
            foreach (var keyword in keywords)
            {
                if (typeOrAlias.Contains(keyword, StringComparison.OrdinalIgnoreCase))
                {
                    return lobeId;
                }
            }
        }

        return "lobe:ui";
    }

    private static string ExtractFirstDotSegment(ReadOnlySpan<char> span)
    {
        var dot = span.IndexOf('.');
        return (dot >= 0 ? span[..dot] : span).ToString();
    }

    private static string ResolveSignalLobe(string signalAlias)
    {
        foreach (var (lobeId, prefixes) in SignalPrefixRules)
        {
            foreach (var prefix in prefixes)
            {
                if (signalAlias.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    return lobeId;
                }
            }
        }

        return "lobe:ui";
    }

    private static string ExtractRelateNodeLabel(RelateGraphNode node, string fallback)
    {
        foreach (var key in RelateLabelKeys)
        {
            if (node.Properties.TryGetValue(key, out var val) && val?.ToString() is { } str && !string.IsNullOrWhiteSpace(str))
            {
                return str;
            }
        }

        return $"{fallback}:{node.ElementId}";
    }

    private static string Truncate(string text, int maxLength)
        => string.IsNullOrEmpty(text) || text.Length <= maxLength ? text : text[..(maxLength - 1)] + "â€¦";

    private static async ValueTask<string> RedactAsync(ISecretRedactor redactor, string value, CancellationToken ct)
        => string.IsNullOrEmpty(value) ? string.Empty : await redactor.Redact(value, ct).ConfigureAwait(false) ?? string.Empty;

    private static bool NodesEqual(BrainNodeProto a, BrainNodeProto b)
        => string.Equals(a.Label, b.Label, StringComparison.Ordinal)
            && string.Equals(a.Kind, b.Kind, StringComparison.Ordinal)
            && a.Tier == b.Tier
            && string.Equals(a.LobeId, b.LobeId, StringComparison.Ordinal)
            && string.Equals(a.ContractOrType, b.ContractOrType, StringComparison.Ordinal)
            && Math.Abs(a.Weight - b.Weight) < 0.0001
            && a.Active == b.Active
            && string.Equals(a.KnotModality, b.KnotModality, StringComparison.Ordinal)
            && a.IsStablePattern == b.IsStablePattern;

    private static bool EdgesEqual(BrainEdgeProto a, BrainEdgeProto b)
        => string.Equals(a.SourceId, b.SourceId, StringComparison.Ordinal)
            && string.Equals(a.TargetId, b.TargetId, StringComparison.Ordinal)
            && string.Equals(a.Kind, b.Kind, StringComparison.Ordinal)
            && string.Equals(a.Label, b.Label, StringComparison.Ordinal)
            && Math.Abs(a.Weight - b.Weight) < 0.0001;

    private static bool ObservatoryEqual(BrainVizObservatorySummaryProto? a, BrainVizObservatorySummaryProto? b)
    {
        if (ReferenceEquals(a, b))
        {
            return true;
        }

        if (a is null || b is null)
        {
            return false;
        }

        return Math.Abs(a.System1OffloadPercent - b.System1OffloadPercent) < 0.0001
            && Math.Abs(a.FractalDimension - b.FractalDimension) < 0.0001
            && a.PromotedRuleCount == b.PromotedRuleCount
            && a.KnotCount == b.KnotCount
            && Math.Abs(a.MeanGateLatencyMs - b.MeanGateLatencyMs) < 0.0001
            && string.Equals(a.PinVaultStatus, b.PinVaultStatus, StringComparison.Ordinal)
            && a.ActiveCompartments == b.ActiveCompartments
            && a.ParkedCompartments == b.ParkedCompartments
            && Math.Abs(a.PoolRamUsedMb - b.PoolRamUsedMb) < 0.0001
            && Math.Abs(a.PoolRamLimitMb - b.PoolRamLimitMb) < 0.0001
            && string.Equals(a.ReplicaStatus, b.ReplicaStatus, StringComparison.Ordinal)
            && string.Equals(a.ActiveReplica, b.ActiveReplica, StringComparison.Ordinal);
    }

}
