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
    /// <summary>Inspects any node, edge, behavior script, memory item, or trace causal chain with vault secret redaction.</summary>
    public async Task<InspectBrainElementReply> InspectElementAsync(
        InspectBrainElementRequest request,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var brain = new BrainId(request.BrainId);
        using var callerScope = EnterKernelReadScope(brain);
        var elementId = request.ElementId;
        var kind = request.ElementKind ?? string.Empty;

        string title = elementId;
        string resolvedKind = kind;
        string stateJson = string.Empty;
        string payloadJson = string.Empty;
        string csharpSource = string.Empty;
        string featureSource = string.Empty;

        if (NeuronId.TryParse(elementId, out var neuronId))
        {
            title = FormatNeuronLabel(neuronId);
            resolvedKind = string.IsNullOrWhiteSpace(kind) ? ClassifyNeuronKind(neuronId.Type) : kind;
            var state = await _observer.State(neuronId, ct).ConfigureAwait(false);
            stateJson = state is { } json ? json.GetRawText() : "{}";

            if (ResolveBuiltinScriptId(neuronId.Type) is { } builtinId
                && CreatorBehaviorCatalog.BuiltInBehaviors().FirstOrDefault(b => b.ScriptId == builtinId) is { } builtin)
            {
                csharpSource = builtin.CSharpSource;
                featureSource = builtin.FeatureText;
            }
        }
        else if (elementId.StartsWith("behavior:", StringComparison.Ordinal))
        {
            var scriptId = elementId["behavior:".Length..];
            title = ShortScriptLabel(scriptId);
            resolvedKind = string.IsNullOrWhiteSpace(kind) ? "behavior_script" : kind;
            (stateJson, csharpSource, featureSource) = await InspectBehaviorScriptAsync(brain, scriptId, ct).ConfigureAwait(false);
        }
        else if (elementId.StartsWith("mem:", StringComparison.Ordinal))
        {
            resolvedKind = string.IsNullOrWhiteSpace(kind) ? "memory_node" : kind;
            (title, stateJson, payloadJson) = await InspectMemoryElementAsync(brain, elementId, ct).ConfigureAwait(false);
        }
        else if (elementId.StartsWith("relate:", StringComparison.Ordinal))
        {
            resolvedKind = string.IsNullOrWhiteSpace(kind) ? "relate_node" : kind;
            (title, stateJson) = await InspectRelateElementAsync(brain, elementId, ct).ConfigureAwait(false);
        }
        else if (elementId.StartsWith("res:", StringComparison.Ordinal))
        {
            (title, resolvedKind, stateJson, csharpSource) = await InspectResonanceElementAsync(brain, elementId, kind).ConfigureAwait(false);
        }
        else if (elementId.StartsWith("lobe:", StringComparison.Ordinal))
        {
            resolvedKind = string.IsNullOrWhiteSpace(kind) ? "lobe" : kind;
            var snapshot = await BuildSnapshotAsync(request.BrainId, includeTier2Constellations: false, ct).ConfigureAwait(false);
            var lobe = snapshot.Nodes.FirstOrDefault(n => n.Id == elementId);
            title = lobe?.Label ?? elementId;
            var childCount = snapshot.Nodes.Count(n => n.LobeId == elementId && n.Tier > 0);
            stateJson = JsonSerializer.Serialize(
                new LobeInspectionDto(elementId, title, childCount),
                BrainTelemetryJsonContext.Default.LobeInspectionDto);
        }

        var hops = _hub?.GetTraceChain(request.BrainId, request.TraceId, elementId) ?? [];
        var causalChain = new List<CausalHopProto>(hops.Count);
        foreach (var hop in hops)
        {
            causalChain.Add(new CausalHopProto
            {
                SourceId = hop.SourceNeuron?.ToString() ?? string.Empty,
                TargetId = hop.TargetNeuron.ToString(),
                Kind = BrainActivityHub.FormatKind(hop.Kind),
                Label = BrainActivityHub.FormatLabel(hop.ContractOrSignal, hop.Method),
                DurationUs = hop.DurationUs,
                IsError = hop.IsError,
                TimestampMs = hop.Timestamp.ToUnixTimeMilliseconds(),
            });
        }

        if (string.IsNullOrEmpty(payloadJson) && !string.IsNullOrWhiteSpace(request.TraceId))
        {
            payloadJson = await TryReadTracePayloadAsync(brain, request.TraceId, ct).ConfigureAwait(false);
        }

        if (_services.GetService<ISecretRedactor>() is not { } redactor)
        {
            redactor = new SecretRedactor(_services);
        }
        var reply = new InspectBrainElementReply
        {
            ElementId = elementId,
            Title = title,
            Kind = resolvedKind,
            StateJson = await RedactAsync(redactor, stateJson, ct).ConfigureAwait(false),
            PayloadJson = await RedactAsync(redactor, payloadJson, ct).ConfigureAwait(false),
            CsharpSource = await RedactAsync(redactor, csharpSource, ct).ConfigureAwait(false),
            FeatureSource = await RedactAsync(redactor, featureSource, ct).ConfigureAwait(false),
        };
        reply.CausalChain.AddRange(causalChain);
        return reply;
    }


    private async Task<(string StateJson, string CSharpSource, string FeatureSource)> InspectBehaviorScriptAsync(
        BrainId brain,
        string scriptId,
        CancellationToken ct)
    {
        var builtin = CreatorBehaviorCatalog.BuiltInBehaviors()
            .FirstOrDefault(b => string.Equals(b.ScriptId, scriptId, StringComparison.Ordinal));
        var csharp = builtin?.CSharpSource ?? string.Empty;
        var feature = builtin?.FeatureText ?? string.Empty;

        BehaviorScriptManifest? mounted = null;
        if (TryGetNeuronProxy<IBehaviorHost>(new NeuronId(brain, "behavior.host", IBehaviorHost.DefaultKey)) is { } host)
        {
            var list = await TryReadAsync(
                () => host.ListMounted(ct),
                [],
                "InspectBehaviorScript failed querying IBehaviorHost.").ConfigureAwait(false);
            mounted = list.FirstOrDefault(m => string.Equals(m.ScriptId, scriptId, StringComparison.Ordinal));
        }

        if (string.IsNullOrEmpty(csharp) && !string.IsNullOrEmpty(mounted?.CSharpSource))
        {
            csharp = mounted.CSharpSource;
        }

        var dto = mounted is not null
            ? new BehaviorInspectionDto(
                scriptId,
                mounted.Status.ToString(),
                mounted.Sha256,
                mounted.ProcessedCount,
                string.IsNullOrWhiteSpace(mounted.LastError) ? null : mounted.LastError,
                mounted.ScopedContracts,
                mounted.SubscribedSignals)
            : builtin is not null
                ? new BehaviorInspectionDto(scriptId, "builtin", builtin.Sha256, null, null, builtin.ScopedContracts, builtin.SubscribedSignals)
                : new BehaviorInspectionDto(scriptId, null, null, null, null, null, null);

        var stateJson = JsonSerializer.Serialize(dto, BrainTelemetryJsonContext.Default.BehaviorInspectionDto);
        return (stateJson, csharp, feature);
    }

    private IDisposable? EnterKernelReadScope(BrainId brain)
    {
        if (_services.GetService<DigitalBrain.Access.ICallerAmbient>() is { Current: { } current } && current.Brain == brain)
        {
            return null;
        }

        var edge = _services.GetService<DigitalBrain.Access.EdgeAuthority>();
        return edge?.Enter(edge.Module("kernel.brain-telemetry", brain));
    }

    private async Task<(string Title, string StateJson, string PayloadJson)> InspectMemoryElementAsync(
        BrainId brain,
        string elementId,
        CancellationToken ct)
    {
        if (TryGetNeuronProxy<IMemory>(new NeuronId(brain, "ai.memory", IMemory.DefaultKey)) is not { } memory)
        {
            return (elementId, "{}", string.Empty);
        }

        var snap = await TryReadAsync<MemorySnapshot?>(
            async () => await memory.Read().WaitAsync(ct).ConfigureAwait(false),
            null,
            "InspectMemoryElement failed reading IMemory.").ConfigureAwait(false);

        if (snap is null)
        {
            return (elementId, "{}", string.Empty);
        }

        if (elementId.StartsWith("mem:note:", StringComparison.Ordinal))
        {
            var id = elementId["mem:note:".Length..];
            if (snap.Notes.FirstOrDefault(n => n.Id == id) is { } note)
            {
                var json = JsonSerializer.Serialize(
                    new MemoryNoteInspectionDto(
                        note.Id,
                        note.Kind,
                        note.Scope,
                        note.Trust.ToString(),
                        note.Subject,
                        note.Body,
                        note.Importance,
                        note.RecordedAt.ToString("O", CultureInfo.InvariantCulture)),
                    BrainTelemetryJsonContext.Default.MemoryNoteInspectionDto);
                return (note.Subject, json, note.Body);
            }
        }
        else if (elementId.StartsWith("mem:fact:", StringComparison.Ordinal))
        {
            var id = elementId["mem:fact:".Length..];
            if (snap.Facts.FirstOrDefault(f => f.Id == id) is { } fact)
            {
                var json = JsonSerializer.Serialize(
                    new MemoryFactInspectionDto(
                        fact.Id,
                        fact.Subject,
                        fact.Text,
                        fact.Importance,
                        fact.RecordedAt.ToString("O", CultureInfo.InvariantCulture)),
                    BrainTelemetryJsonContext.Default.MemoryFactInspectionDto);
                return (fact.Subject, json, fact.Text);
            }
        }
        else if (elementId.StartsWith("mem:ep:", StringComparison.Ordinal))
        {
            var id = elementId["mem:ep:".Length..];
            if (snap.Episodes.FirstOrDefault(e => e.Id == id) is { } ep)
            {
                var json = JsonSerializer.Serialize(
                    new MemoryEpisodeInspectionDto(
                        ep.Id,
                        ep.Agent,
                        ep.Summary,
                        ep.Importance,
                        ep.RecordedAt.ToString("O", CultureInfo.InvariantCulture)),
                    BrainTelemetryJsonContext.Default.MemoryEpisodeInspectionDto);
                return ($"{ep.Agent} episode", json, ep.Summary);
            }
        }

        return (elementId, "{}", string.Empty);
    }

    private async Task<(string Title, string StateJson)> InspectRelateElementAsync(
        BrainId brain,
        string elementId,
        CancellationToken ct)
    {
        if (_services.GetService<IRelateGraphs>()?.For(brain) is not { IsAvailable: true } store)
        {
            return (elementId, "{}");
        }

        var targetElementId = elementId["relate:".Length..];
        var snap = await TryReadAsync<RelateGraphSnapshot?>(
            async () => await store.SnapshotAsync(200, 400, ct).ConfigureAwait(false),
            null,
            "InspectRelateElement failed reading RelateDB snapshot.").ConfigureAwait(false);

        var node = snap?.Nodes.FirstOrDefault(n => string.Equals(n.ElementId, targetElementId, StringComparison.Ordinal));
        if (node is null)
        {
            return (elementId, "{}");
        }

        var primaryLabel = node.Labels.Count > 0 ? node.Labels[0] : "Node";
        var title = ExtractRelateNodeLabel(node, primaryLabel);
        var json = JsonSerializer.Serialize(
            new RelateNodeInspectionDto(node.ElementId, node.Labels, BrainTelemetryJsonContext.ToJsonObject(node.Properties)),
            BrainTelemetryJsonContext.Default.RelateNodeInspectionDto);
        return (title, json);
    }

    private async Task<(string Title, string ResolvedKind, string StateJson, string CSharpSource)> InspectResonanceElementAsync(
        BrainId brain,
        string elementId,
        string requestedKind)
    {
        if (_services.GetService<IntoChat.OS.Modules.AI.Resonance.BrainResonanceCoordinator>() is not { } coordinator)
        {
            return (elementId, string.IsNullOrWhiteSpace(requestedKind) ? "resonance_concept" : requestedKind, "{}", string.Empty);
        }

        var mind = coordinator.HostFor(brain);
        var scorecard = await mind.GetReadinessScorecard(brain).ConfigureAwait(false);
        var rawNodeId = elementId["res:".Length..];
        if (string.Equals(rawNodeId, "gi:scorecard", StringComparison.Ordinal))
        {
            var scoreJson = JsonSerializer.Serialize(
                new ResonanceNodeInspectionDto(
                    "gi:scorecard",
                    "gi_scorecard",
                    HierarchyLevel: 1,
                    Activation: 1.0f,
                    System1OffloadPercent: scorecard.System1OffloadPercent,
                    FractalDimension: scorecard.FractalDimension,
                    PromotedRuleCount: scorecard.PromotedRuleCount,
                    RuleId: scorecard.HeadMerkleCommitCid,
                    VerificationScore: null,
                    CompiledSha256: scorecard.HeadMerkleCommitCid),
                BrainTelemetryJsonContext.Default.ResonanceNodeInspectionDto);
            return ($"GI Readiness ({scorecard.System1OffloadPercent:F1}% S1 Offload)", "resonance_abstraction", scoreJson, string.Empty);
        }

        var arena = await mind.ArenaFor(brain).ConfigureAwait(false);
        lock (arena)
        {
            _ = arena.TryGetNodeSlot(rawNodeId, out var slot);
            if (arena.Rules.TryGetValue(rawNodeId, out var rule))
            {
                var ruleJson = JsonSerializer.Serialize(
                    new ResonanceNodeInspectionDto(
                        rawNodeId,
                        "resonance_rule",
                        rule.HierarchyLevel,
                        slot.Activation,
                        scorecard.System1OffloadPercent,
                        scorecard.FractalDimension,
                        scorecard.PromotedRuleCount,
                        rule.RuleId,
                        rule.VerificationScore,
                        rule.CompiledSha256),
                    BrainTelemetryJsonContext.Default.ResonanceNodeInspectionDto);
                return (rule.RuleId, "resonance_rule", ruleJson, rule.CSharpExpressionSource);
            }

            var kind = string.IsNullOrWhiteSpace(requestedKind)
                ? (slot.HierarchyLevel > 0 ? "resonance_abstraction" : "resonance_concept")
                : requestedKind;
            var nodeJson = JsonSerializer.Serialize(
                new ResonanceNodeInspectionDto(
                    rawNodeId,
                    kind,
                    slot.HierarchyLevel,
                    slot.Activation,
                    scorecard.System1OffloadPercent,
                    scorecard.FractalDimension,
                    scorecard.PromotedRuleCount,
                    RuleId: null,
                    VerificationScore: null,
                    CompiledSha256: null),
                BrainTelemetryJsonContext.Default.ResonanceNodeInspectionDto);
            return (rawNodeId, kind, nodeJson, string.Empty);
        }
    }

    private async Task<string> TryReadTracePayloadAsync(BrainId brain, string traceId, CancellationToken ct)
    {
        if (_services.GetService<Func<BrainId, ISignalHistory>>() is not { } historyFactory)
        {
            return string.Empty;
        }

        var page = await TryReadAsync<SignalPage?>(
            async () => await historyFactory(brain).ReadTrace(traceId, 0, 20, ct).ConfigureAwait(false),
            null,
            "TryReadTracePayload failed reading ISignalHistory.").ConfigureAwait(false);

        if (page is null || page.Signals.Count == 0)
        {
            return string.Empty;
        }

        var items = new TraceSignalInspectionDto[page.Signals.Count];
        for (var i = 0; i < page.Signals.Count; i++)
        {
            var item = page.Signals[i];
            var alias = item.Signal?.GetType().GetCustomAttribute<SignalAttribute>()?.Alias
                ?? item.Signal?.GetType().Name
                ?? string.Empty;
            items[i] = new TraceSignalInspectionDto(
                item.Sequence,
                item.Publisher.ToString(),
                alias,
                item.At.ToString("O", CultureInfo.InvariantCulture));
        }

        return JsonSerializer.Serialize(items, BrainTelemetryJsonContext.Default.TraceSignalInspectionDtoArray);
    }

    private async Task<T> TryReadAsync<T>(Func<Task<T>> read, T fallback, string message)
    {
        try
        {
            return await read().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Warn_message(_logger, ex, message);
            return fallback;
        }
    }

    private T? TryGetNeuronProxy<T>(NeuronId id) where T : class
    {
        if (_services.GetService<INeuronProxies>() is { } proxies)
        {
            try
            {
                return proxies.Get<T>(id);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Warn_Could_not_create_INeuronProxies_prox(_logger, ex, FormatNeuronLabel(id));
                return null;
            }
        }

        try
        {
            return SiloNeurons.Get<T>(_services, id);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Warn_Could_not_create_SiloNeurons_proxy_f(_logger, ex, FormatNeuronLabel(id));
            return null;
        }
    }

}
