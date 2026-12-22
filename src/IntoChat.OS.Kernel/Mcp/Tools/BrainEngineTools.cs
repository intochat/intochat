using System.ComponentModel;
using System.Globalization;
using DigitalBrain;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.Runtime.Orleans.Neurons;
using DigitalBrain.Runtime.Orleans.Persistence;
using DigitalBrain.Runtime.Orleans.Serialization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace IntoChat.OS.Kernel.Mcp.Tools;

[McpServerToolType]
internal sealed class BrainEngineTools(
    IServiceProvider services,
    OrleansBrainFactory brainFactory,
    OrleansNeuronRegistry neuronRegistry,
    IBrainPersistenceStore persistenceStore,
    OrleansJsonCodec codec,
    McpCaller caller,
    ILogger<BrainEngineTools> logger,
    IHttpContextAccessor? httpContextAccessor = null) : KernelToolBase(caller, logger, httpContextAccessor)
{
    [McpServerTool(Name = "brain_mount_neuron"), Description("Mounts a registered neuron onto a target DigitalBrain.")]
    public Task<CallToolResult> MountNeuronAsync(
        [Description("Target BrainId.")] string brainId,
        [Description("Registered neuron type (e.g. training.relay, training.transform, training.sink, training.echo).")] string neuronType,
        [Description("Neuron key within the brain.")] string neuronKey,
        [Description("Optional firing threshold override.")] float? thresholdOverride = null,
        CancellationToken ct = default)
        => ExecuteAsync<BrainEngineTools>(async () =>
        {
            _ = StampNonGuest("brain_mount_neuron");
            _ = thresholdOverride;
            var bid = BrainEngineToolHelpers.ParseBrainId(brainId);
            var nid = new NeuronId(bid, neuronType, neuronKey);
            if (!neuronRegistry.TryResolve(nid, services, out var neuron))
            {
                throw new KeyNotFoundException($"No neuron factory registered for type '{neuronType}'.");
            }
            var brain = await brainFactory.OpenBrainAsync(bid, options: null, ct);
            await brain.MountAsync(neuron, ct);
            return McpToolResults.Json(new BrainMountResult(bid.Value, nid.ToString(), true), KernelMcpJsonContext.Default.BrainMountResult);
        });

    [McpServerTool(Name = "brain_unmount_neuron"), Description("Unmounts a neuron from a target DigitalBrain.")]
    public Task<CallToolResult> UnmountNeuronAsync(
        [Description("Target BrainId.")] string brainId,
        [Description("Full NeuronId string.")] string neuronId,
        CancellationToken ct = default)
        => ExecuteAsync<BrainEngineTools>(async () =>
        {
            _ = StampNonGuest("brain_unmount_neuron");
            var bid = BrainEngineToolHelpers.ParseBrainId(brainId);
            var nid = NeuronId.Parse(neuronId, CultureInfo.InvariantCulture);
            var brain = await brainFactory.OpenBrainAsync(bid, options: null, ct);
            await brain.UnmountAsync(nid, ct);
            return McpToolResults.Json(new BrainMountResult(bid.Value, nid.ToString(), false), KernelMcpJsonContext.Default.BrainMountResult);
        });

    [McpServerTool(Name = "brain_connect_synapse"), Description("Connects a WeightedSynapse in a DigitalBrain.")]
    public Task<CallToolResult> ConnectSynapseAsync(
        [Description("Target BrainId.")] string brainId,
        [Description("Unique SynapseId.")] string synapseId,
        [Description("Source neuron type (or '*' for any).")] string sourceType,
        [Description("Optional source neuron key.")] string? sourceKey = null,
        [Description("Target neuron type.")] string targetType = "",
        [Description("Optional target neuron key.")] string? targetKey = null,
        [Description("Mode: pin | plastic | inhibit | for.")] string mode = "for",
        [Description("Base weight in [-1, 1].")] float baseWeight = 0.7f,
        [Description("Personal delta in [-2, 2].")] float personalDelta = 0f,
        [Description("Whether the synapse adapts under learning.")] bool isPlastic = false,
        [Description("Optional signal type filter (training | transformed | reply | full name).")] string? signalType = null,
        [Description("Optional KnowledgeId.")] string? knowledgeId = null,
        CancellationToken ct = default)
        => ExecuteAsync<BrainEngineTools>(async () =>
        {
            _ = StampNonGuest("brain_connect_synapse");
            var bid = BrainEngineToolHelpers.ParseBrainId(brainId);
            var source = BrainEngineToolHelpers.BuildTarget(bid, sourceType, sourceKey);
            var target = BrainEngineToolHelpers.BuildTarget(bid, targetType, targetKey);
            var synapse = BrainEngineToolHelpers.BuildSynapse(synapseId, source, target, mode, baseWeight, personalDelta, isPlastic, signalType, knowledgeId);
            var brain = await brainFactory.OpenBrainAsync(bid, options: null, ct);
            await brain.ConnectAsync(synapse, ct);
            return McpToolResults.Json(BrainEngineToolHelpers.ToDto(synapse), KernelMcpJsonContext.Default.BrainSynapseDto);
        });

    [McpServerTool(Name = "brain_disconnect_synapse"), Description("Disconnects a synapse from a DigitalBrain.")]
    public Task<CallToolResult> DisconnectSynapseAsync(
        [Description("Target BrainId.")] string brainId,
        [Description("SynapseId to remove.")] string synapseId,
        CancellationToken ct = default)
        => ExecuteAsync<BrainEngineTools>(async () =>
        {
            _ = StampNonGuest("brain_disconnect_synapse");
            var bid = BrainEngineToolHelpers.ParseBrainId(brainId);
            var brain = await brainFactory.OpenBrainAsync(bid, options: null, ct);
            await brain.DisconnectAsync(new SynapseId(synapseId), ct);
            var remaining = BrainEngineToolHelpers.ToDtos(await brain.GetSynapsesAsync(ct));
            return McpToolResults.Json(remaining, KernelMcpJsonContext.Default.BrainSynapseDtoArray);
        });

    [McpServerTool(Name = "brain_get_synapses"), Description("Lists all synapses in a DigitalBrain, optionally filtered by KnowledgeId.")]
    public Task<CallToolResult> GetSynapsesAsync(
        [Description("Target BrainId.")] string brainId,
        [Description("Optional KnowledgeId filter.")] string? knowledgeId = null,
        CancellationToken ct = default)
        => ExecuteAsync<BrainEngineTools>(async () =>
        {
            _ = StampNonGuest("brain_get_synapses");
            var bid = BrainEngineToolHelpers.ParseBrainId(brainId);
            var brain = await brainFactory.OpenBrainAsync(bid, options: null, ct);
            var synapses = BrainEngineToolHelpers.ToDtos(await brain.GetSynapsesAsync(ct), knowledgeId);
            return McpToolResults.Json(synapses, KernelMcpJsonContext.Default.BrainSynapseDtoArray);
        });

    [McpServerTool(Name = "brain_send_signal"), Description("Sends a training signal into a DigitalBrain and returns its CauseId.")]
    public Task<CallToolResult> SendSignalAsync(
        [Description("Target BrainId.")] string brainId,
        [Description("Signal kind: training | transformed.")] string signalKind = "training",
        [Description("Signal channel.")] string channel = "default",
        [Description("Signal payload.")] string payload = "",
        [Description("Optional tag for transformed signals.")] string? tag = null,
        CancellationToken ct = default)
        => ExecuteAsync<BrainEngineTools>(async () =>
        {
            _ = StampNonGuest("brain_send_signal");
            var bid = BrainEngineToolHelpers.ParseBrainId(brainId);
            var brain = await brainFactory.OpenBrainAsync(bid, options: null, ct);
            var causeId = await brain.SendAsync(BrainEngineToolHelpers.BuildSignal(signalKind, channel, payload, tag), ct);
            return McpToolResults.Json(new BrainSendResult(bid.Value, causeId.ToString()), KernelMcpJsonContext.Default.BrainSendResult);
        });

    [McpServerTool(Name = "brain_propagate_signal"), Description("Propagates a training signal through a DigitalBrain and returns ordered impulses.")]
    public Task<CallToolResult> PropagateSignalAsync(
        [Description("Target BrainId.")] string brainId,
        [Description("Signal kind: training | transformed.")] string signalKind = "training",
        [Description("Signal channel.")] string channel = "default",
        [Description("Signal payload.")] string payload = "",
        [Description("Optional tag for transformed signals.")] string? tag = null,
        CancellationToken ct = default)
        => ExecuteAsync<BrainEngineTools>(async () =>
        {
            _ = StampNonGuest("brain_propagate_signal");
            var bid = BrainEngineToolHelpers.ParseBrainId(brainId);
            var brain = await brainFactory.OpenBrainAsync(bid, options: null, ct);
            var impulses = new List<BrainImpulseDto>();
            await foreach (var impulse in brain.PropagateAsync(BrainEngineToolHelpers.BuildSignal(signalKind, channel, payload, tag), ct))
            {
                impulses.Add(BrainEngineToolHelpers.ToImpulseDto(impulse));
            }
            return McpToolResults.Json(new BrainPropagateResult(bid.Value, [.. impulses]), KernelMcpJsonContext.Default.BrainPropagateResult);
        });

    [McpServerTool(Name = "brain_learn_outcome"), Description("Applies reinforcement outcome to a CauseId and returns updated synapses.")]
    public Task<CallToolResult> LearnOutcomeAsync(
        [Description("Target BrainId.")] string brainId,
        [Description("CauseId returned by brain_send_signal or brain_propagate_signal.")] string causeId,
        [Description("Outcome valence in [-1, 1].")] float valence,
        CancellationToken ct = default)
        => ExecuteAsync<BrainEngineTools>(async () =>
        {
            _ = StampNonGuest("brain_learn_outcome");
            var bid = BrainEngineToolHelpers.ParseBrainId(brainId);
            var cid = CauseId.Parse(causeId, CultureInfo.InvariantCulture);
            var brain = await brainFactory.OpenBrainAsync(bid, options: null, ct);
            await brain.LearnAsync(cid, Outcome.FromValence(valence), ct);
            var synapses = BrainEngineToolHelpers.ToDtos(await brain.GetSynapsesAsync(ct));
            return McpToolResults.Json(new BrainLearnResult(bid.Value, cid.ToString(), valence, synapses), KernelMcpJsonContext.Default.BrainLearnResult);
        });

    [McpServerTool(Name = "brain_merge_knowledge"), Description("Runs KnowledgeMerger (merge | extract_diff | uninstall) against a DigitalBrain.")]
    public Task<CallToolResult> MergeKnowledgeAsync(
        [Description("Target BrainId.")] string brainId,
        [Description("KnowledgeId.")] string knowledgeId,
        [Description("JSON array of BrainSynapseInputDto for merge.")] string? synapsesJson = null,
        [Description("Policy: PreferPersonalDelta | PreferIncomingBase | InhibitorySafetyWins.")] string policy = "PreferPersonalDelta",
        [Description("Operation: merge | extract_diff | uninstall.")] string operation = "merge",
        CancellationToken ct = default)
        => ExecuteAsync<BrainEngineTools>(async () =>
        {
            _ = StampNonGuest("brain_merge_knowledge");
            var bid = BrainEngineToolHelpers.ParseBrainId(brainId);
            var brain = await brainFactory.OpenBrainAsync(bid, options: null, ct);
            var current = await brain.GetSynapsesAsync(ct);
            var result = await BrainEngineToolHelpers.ExecuteMergeOperationAsync(brain, bid, knowledgeId, current, synapsesJson, policy, operation, ct);
            return McpToolResults.Json(result, KernelMcpJsonContext.Default.BrainMergeResult);
        });

    [McpServerTool(Name = "brain_reload_from_postgres"), Description("Verifies persisted neurons and synapses directly from IBrainPersistenceStore (Postgres).")]
    public Task<CallToolResult> ReloadFromPostgresAsync(
        [Description("Target BrainId.")] string brainId,
        CancellationToken ct = default)
        => ExecuteAsync<BrainEngineTools>(async () =>
        {
            _ = StampNonGuest("brain_reload_from_postgres");
            var bid = BrainEngineToolHelpers.ParseBrainId(brainId);
            var neurons = await persistenceStore.LoadNeuronsAsync(bid, ct);
            var records = await persistenceStore.LoadSynapsesAsync(bid, ct);
            var decoded = records.Select(r => codec.DecodeSynapse(new OrleansTypedPayload(r.TypeName, r.SynapseUtf8))).ToArray();
            var result = new BrainReloadResult(bid.Value, persistenceStore.GetType().Name, neurons.Count, records.Count, BrainEngineToolHelpers.ToDtos(decoded));
            return McpToolResults.Json(result, KernelMcpJsonContext.Default.BrainReloadResult);
        });
}
