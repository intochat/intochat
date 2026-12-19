using System.Globalization;
using System.Reflection;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Graph;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Signals;
using IntoChat.OS.Apps.Creator;
using IntoChat.OS.Kernel.Platform.Proto;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.RelateDb;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Kernel.Platform.BrainTelemetry;

public sealed partial class WholeBrainGraphService
{
    private sealed record InspectedElementDetails(
        string Title,
        string Kind,
        string StateJson,
        string PayloadJson,
        string CSharpSource,
        string FeatureSource);

    public async Task<InspectBrainElementReply> InspectElementAsync(InspectBrainElementRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var brain = new BrainId(request.BrainId);
        using var callerScope = EnterKernelReadScope(brain);
        var details = await ResolveElementDetailsAsync(request, brain, ct).ConfigureAwait(false);
        var payloadJson = string.IsNullOrEmpty(details.PayloadJson) && !string.IsNullOrWhiteSpace(request.TraceId)
            ? await TryReadTracePayloadAsync(brain, request.TraceId, ct).ConfigureAwait(false)
            : details.PayloadJson;
        var redactor = _services.GetService<ISecretRedactor>() ?? new SecretRedactor(_services);
        var reply = new InspectBrainElementReply
        {
            ElementId = request.ElementId,
            Title = details.Title,
            Kind = details.Kind,
            StateJson = await RedactAsync(redactor, details.StateJson, ct).ConfigureAwait(false),
            PayloadJson = await RedactAsync(redactor, payloadJson, ct).ConfigureAwait(false),
            CsharpSource = await RedactAsync(redactor, details.CSharpSource, ct).ConfigureAwait(false),
            FeatureSource = await RedactAsync(redactor, details.FeatureSource, ct).ConfigureAwait(false),
        };
        reply.CausalChain.AddRange(BuildCausalChain(request.BrainId, request.TraceId, request.ElementId));
        return reply;
    }

    private async Task<InspectedElementDetails> ResolveElementDetailsAsync(InspectBrainElementRequest request, BrainId brain, CancellationToken ct)
    {
        var elementId = request.ElementId;
        var kind = request.ElementKind ?? string.Empty;
        if (NeuronId.TryParse(elementId, out var neuronId)) { return await InspectNeuronAsync(neuronId, kind, ct).ConfigureAwait(false); }
        if (elementId.StartsWith("behavior:", StringComparison.Ordinal))
        {
            var scriptId = elementId["behavior:".Length..];
            var (state, cs, feat) = await InspectBehaviorScriptAsync(brain, scriptId, ct).ConfigureAwait(false);
            return new(ShortScriptLabel(scriptId), string.IsNullOrWhiteSpace(kind) ? "behavior_script" : kind, state, string.Empty, cs, feat);
        }
        if (elementId.StartsWith("mem:", StringComparison.Ordinal))
        {
            var (title, state, payload) = await InspectMemoryElementAsync(brain, elementId, ct).ConfigureAwait(false);
            return new(title, string.IsNullOrWhiteSpace(kind) ? "memory_node" : kind, state, payload, string.Empty, string.Empty);
        }
        if (elementId.StartsWith("relate:", StringComparison.Ordinal))
        {
            var (title, state) = await InspectRelateElementAsync(brain, elementId, ct).ConfigureAwait(false);
            return new(title, string.IsNullOrWhiteSpace(kind) ? "relate_node" : kind, state, string.Empty, string.Empty, string.Empty);
        }
        if (elementId.StartsWith("res:", StringComparison.Ordinal))
        {
            var (title, rKind, state, cs) = await InspectResonanceElementAsync(brain, elementId, kind).ConfigureAwait(false);
            return new(title, rKind, state, string.Empty, cs, string.Empty);
        }
        return elementId.StartsWith("lobe:", StringComparison.Ordinal)
            ? await InspectLobeAsync(request.BrainId, elementId, kind, ct).ConfigureAwait(false)
            : new(elementId, kind, string.Empty, string.Empty, string.Empty, string.Empty);
    }

    private async Task<InspectedElementDetails> InspectNeuronAsync(NeuronId neuronId, string kind, CancellationToken ct)
    {
        var state = await _observer.State(neuronId, ct).ConfigureAwait(false);
        var builtin = ResolveBuiltinScriptId(neuronId.Type) is { } id
            ? CreatorBehaviorCatalog.BuiltInBehaviors().FirstOrDefault(b => b.ScriptId == id)
            : null;
        return new(
            FormatNeuronLabel(neuronId),
            string.IsNullOrWhiteSpace(kind) ? ClassifyNeuronKind(neuronId.Type) : kind,
            state is { } json ? json.GetRawText() : "{}",
            string.Empty,
            builtin?.CSharpSource ?? string.Empty,
            builtin?.FeatureText ?? string.Empty);
    }

    private async Task<InspectedElementDetails> InspectLobeAsync(string brainId, string elementId, string kind, CancellationToken ct)
    {
        var snapshot = await BuildSnapshotAsync(brainId, includeTier2Constellations: false, ct).ConfigureAwait(false);
        var title = snapshot.Nodes.FirstOrDefault(n => n.Id == elementId)?.Label ?? elementId;
        var childCount = snapshot.Nodes.Count(n => n.LobeId == elementId && n.Tier > 0);
        var stateJson = JsonSerializer.Serialize(new LobeInspectionDto(elementId, title, childCount), BrainTelemetryJsonContext.Default.LobeInspectionDto);
        return new(title, string.IsNullOrWhiteSpace(kind) ? "lobe" : kind, stateJson, string.Empty, string.Empty, string.Empty);
    }

    private List<CausalHopProto> BuildCausalChain(string brainId, string? traceId, string elementId)
    {
        var hops = _hub?.GetTraceChain(brainId, traceId, elementId) ?? [];
        var chain = new List<CausalHopProto>(hops.Count);
        foreach (var hop in hops)
        {
            chain.Add(new CausalHopProto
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

        return chain;
    }

    private async Task<(string StateJson, string CSharpSource, string FeatureSource)> InspectBehaviorScriptAsync(BrainId brain, string scriptId, CancellationToken ct)
    {
        var builtin = CreatorBehaviorCatalog.BuiltInBehaviors().FirstOrDefault(b => string.Equals(b.ScriptId, scriptId, StringComparison.Ordinal));
        BehaviorScriptManifest? mounted = null;
        if (TryGetNeuronProxy<IBehaviorHost>(new NeuronId(brain, "behavior.host", IBehaviorHost.DefaultKey)) is { } host)
        {
            var list = await TryReadAsync(() => host.ListMounted(ct), [], "InspectBehaviorScript failed querying IBehaviorHost.").ConfigureAwait(false);
            mounted = list.FirstOrDefault(m => string.Equals(m.ScriptId, scriptId, StringComparison.Ordinal));
        }

        var csharp = !string.IsNullOrEmpty(builtin?.CSharpSource) ? builtin.CSharpSource : mounted?.CSharpSource ?? string.Empty;
        var dto = mounted is not null
            ? new BehaviorInspectionDto(scriptId, mounted.Status.ToString(), mounted.Sha256, mounted.ProcessedCount, string.IsNullOrWhiteSpace(mounted.LastError) ? null : mounted.LastError, mounted.ScopedContracts, mounted.SubscribedSignals)
            : builtin is not null
                ? new BehaviorInspectionDto(scriptId, "builtin", builtin.Sha256, null, null, builtin.ScopedContracts, builtin.SubscribedSignals)
                : new BehaviorInspectionDto(scriptId, null, null, null, null, null, null);
        return (JsonSerializer.Serialize(dto, BrainTelemetryJsonContext.Default.BehaviorInspectionDto), csharp, builtin?.FeatureText ?? string.Empty);
    }

    private async Task<(string Title, string StateJson, string PayloadJson)> InspectMemoryElementAsync(BrainId brain, string elementId, CancellationToken ct)
    {
        if (TryGetNeuronProxy<IMemory>(new NeuronId(brain, "ai.memory", IMemory.DefaultKey)) is not { } memory) { return (elementId, "{}", string.Empty); }
        var snap = await TryReadAsync<MemorySnapshot?>(async () => await memory.Read().WaitAsync(ct).ConfigureAwait(false), null, "InspectMemoryElement failed reading IMemory.").ConfigureAwait(false);
        if (snap is null) { return (elementId, "{}", string.Empty); }
        if (elementId.StartsWith("mem:note:", StringComparison.Ordinal) && snap.Notes.FirstOrDefault(n => n.Id == elementId["mem:note:".Length..]) is { } note)
        {
            var json = JsonSerializer.Serialize(new MemoryNoteInspectionDto(note.Id, note.Kind, note.Scope, note.Trust.ToString(), note.Subject, note.Body, note.Importance, note.RecordedAt.ToString("O", CultureInfo.InvariantCulture)), BrainTelemetryJsonContext.Default.MemoryNoteInspectionDto);
            return (note.Subject, json, note.Body);
        }
        if (elementId.StartsWith("mem:fact:", StringComparison.Ordinal) && snap.Facts.FirstOrDefault(f => f.Id == elementId["mem:fact:".Length..]) is { } fact)
        {
            var json = JsonSerializer.Serialize(new MemoryFactInspectionDto(fact.Id, fact.Subject, fact.Text, fact.Importance, fact.RecordedAt.ToString("O", CultureInfo.InvariantCulture)), BrainTelemetryJsonContext.Default.MemoryFactInspectionDto);
            return (fact.Subject, json, fact.Text);
        }
        if (elementId.StartsWith("mem:ep:", StringComparison.Ordinal) && snap.Episodes.FirstOrDefault(e => e.Id == elementId["mem:ep:".Length..]) is { } ep)
        {
            var json = JsonSerializer.Serialize(new MemoryEpisodeInspectionDto(ep.Id, ep.Agent, ep.Summary, ep.Importance, ep.RecordedAt.ToString("O", CultureInfo.InvariantCulture)), BrainTelemetryJsonContext.Default.MemoryEpisodeInspectionDto);
            return ($"{ep.Agent} episode", json, ep.Summary);
        }
        return (elementId, "{}", string.Empty);
    }

    private async Task<(string Title, string StateJson)> InspectRelateElementAsync(BrainId brain, string elementId, CancellationToken ct)
    {
        if (_services.GetService<IRelateGraphs>()?.For(brain) is not { IsAvailable: true } store) { return (elementId, "{}"); }
        var snap = await TryReadAsync<RelateGraphSnapshot?>(async () => await store.SnapshotAsync(200, 400, ct).ConfigureAwait(false), null, "InspectRelateElement failed reading RelateDB snapshot.").ConfigureAwait(false);
        var node = snap?.Nodes.FirstOrDefault(n => string.Equals(n.ElementId, elementId["relate:".Length..], StringComparison.Ordinal));
        if (node is null) { return (elementId, "{}"); }
        var primaryLabel = node.Labels.Count > 0 ? node.Labels[0] : "Node";
        var json = JsonSerializer.Serialize(new RelateNodeInspectionDto(node.ElementId, node.Labels, BrainTelemetryJsonContext.ToJsonObject(node.Properties)), BrainTelemetryJsonContext.Default.RelateNodeInspectionDto);
        return (ExtractRelateNodeLabel(node, primaryLabel), json);
    }

    private async Task<(string Title, string ResolvedKind, string StateJson, string CSharpSource)> InspectResonanceElementAsync(BrainId brain, string elementId, string requestedKind)
    {
        if (_services.GetService<BrainResonanceCoordinator>() is not { } coordinator)
        {
            return (elementId, string.IsNullOrWhiteSpace(requestedKind) ? "resonance_concept" : requestedKind, "{}", string.Empty);
        }

        var mind = coordinator.HostFor(brain);
        var scorecard = await mind.GetReadinessScorecard(brain).ConfigureAwait(false);
        var rawNodeId = elementId["res:".Length..];
        if (string.Equals(rawNodeId, "gi:scorecard", StringComparison.Ordinal))
        {
            var scoreJson = JsonSerializer.Serialize(new ResonanceNodeInspectionDto("gi:scorecard", "gi_scorecard", 1, 1.0f, scorecard.System1OffloadPercent, scorecard.FractalDimension, scorecard.PromotedRuleCount, scorecard.HeadMerkleCommitCid, null, scorecard.HeadMerkleCommitCid), BrainTelemetryJsonContext.Default.ResonanceNodeInspectionDto);
            return ($"GI Readiness ({scorecard.System1OffloadPercent:F1}% S1 Offload)", "resonance_abstraction", scoreJson, string.Empty);
        }

        var arena = await mind.ArenaFor(brain).ConfigureAwait(false);
        return InspectArenaResonanceNode(rawNodeId, requestedKind, scorecard, arena);
    }

    private static (string Title, string ResolvedKind, string StateJson, string CSharpSource) InspectArenaResonanceNode(
        string rawNodeId, string requestedKind, JarvisReadinessScorecard scorecard, ResonanceArena arena)
    {
        lock (arena)
        {
            _ = arena.TryGetNodeSlot(rawNodeId, out var slot);
            if (arena.Rules.TryGetValue(rawNodeId, out var rule))
            {
                var ruleJson = JsonSerializer.Serialize(new ResonanceNodeInspectionDto(rawNodeId, "resonance_rule", rule.HierarchyLevel, slot.Activation, scorecard.System1OffloadPercent, scorecard.FractalDimension, scorecard.PromotedRuleCount, rule.RuleId, rule.VerificationScore, rule.CompiledSha256), BrainTelemetryJsonContext.Default.ResonanceNodeInspectionDto);
                return (rule.RuleId, "resonance_rule", ruleJson, rule.CSharpExpressionSource);
            }

            var kind = string.IsNullOrWhiteSpace(requestedKind) ? (slot.HierarchyLevel > 0 ? "resonance_abstraction" : "resonance_concept") : requestedKind;
            var nodeJson = JsonSerializer.Serialize(new ResonanceNodeInspectionDto(rawNodeId, kind, slot.HierarchyLevel, slot.Activation, scorecard.System1OffloadPercent, scorecard.FractalDimension, scorecard.PromotedRuleCount, null, null, null), BrainTelemetryJsonContext.Default.ResonanceNodeInspectionDto);
            return (rawNodeId, kind, nodeJson, string.Empty);
        }
    }

    private async Task<string> TryReadTracePayloadAsync(BrainId brain, string traceId, CancellationToken ct)
    {
        if (_services.GetService<Func<BrainId, ISignalHistory>>() is not { } historyFactory) { return string.Empty; }
        var page = await TryReadAsync<SignalPage?>(async () => await historyFactory(brain).ReadTrace(traceId, 0, 20, ct).ConfigureAwait(false), null, "TryReadTracePayload failed reading ISignalHistory.").ConfigureAwait(false);
        if (page is null || page.Signals.Count == 0) { return string.Empty; }
        var items = page.Signals.Select(static item => new TraceSignalInspectionDto(
            item.Sequence,
            item.Publisher.ToString(),
            item.Signal?.GetType().GetCustomAttribute<SignalAttribute>()?.Alias ?? item.Signal?.GetType().Name ?? string.Empty,
            item.At.ToString("O", CultureInfo.InvariantCulture))).ToArray();
        return JsonSerializer.Serialize(items, BrainTelemetryJsonContext.Default.TraceSignalInspectionDtoArray);
    }
}
