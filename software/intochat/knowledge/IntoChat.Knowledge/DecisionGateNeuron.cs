using System.Runtime.CompilerServices;
using IntoChat.Invocation;
using IntoChat.Modules.AI.Decisions;
using IntoChat.Neurons;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Knowledge;

internal static class DecisionGateBridgeRegistration
{
#pragma warning disable CA2255
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Register()
    {
        ContractGrainBridge.RegisterStateless<IDecisionGate>(
            "ai.decision-gate",
            static (sp, id) => new DecisionGateNeuron(id, sp.GetRequiredService<DecisionGateHost>()));
    }
}

[Neuron("ai.decision-gate")]
public sealed partial class DecisionGateNeuron(NeuronId id, DecisionGateHost host) : IDecisionGate
{
    public NeuronId Id => id;

    public IAsyncEnumerable<Signal> ProcessAsync(ReadOnlyMemory<Signal> signals, CancellationToken ct = default)
        => EmptySignals();

    private static async IAsyncEnumerable<Signal> EmptySignals()
    {
        await Task.CompletedTask;
        yield break;
    }

    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave]
    public Task<DecisionGateResult> EvaluateAsync(DecisionStimulus stimulus, CancellationToken ct = default)
        => host.EvaluateAsync(Id.Brain, stimulus, ct);

    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave]
    public Task<DecisionBatchResult> EvaluateBatchAsync(
        string contextText,
        float[]? featureVector = null,
        string? vectorRepresentation = null,
        bool includeEngineeringDomains = true,
        bool allowEscalation = false,
        CancellationToken ct = default)
        => host.EvaluateBatchAsync(Id.Brain, contextText, featureVector, vectorRepresentation, includeEngineeringDomains, allowEscalation, ct);

    public Task RecordOutcomeAsync(DecisionOutcome outcome, CancellationToken ct = default)
        => host.RecordOutcomeAsync(Id.Brain, outcome, ct);

    public Task<DecisionOutcomeResult> RecordOutcomeWithReceiptAsync(DecisionOutcome outcome, CancellationToken ct = default)
        => host.RecordOutcomeWithReceiptAsync(Id.Brain, outcome, ct);

    public Task<CompiledDecisionHeadDto> CompileHeadAsync(string domain, CancellationToken ct = default)
        => host.CompileHeadAsync(Id.Brain, domain, ct);

    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave]
    public Task<CompiledDecisionHeadDto[]> ReadHeadsAsync(CancellationToken ct = default)
        => host.ReadHeadsAsync(Id.Brain, ct);

    public Task MountSkillHeadAsync(
        string skillId,
        CompiledDecisionHeadDto head,
        float[]? prototypeVectors = null,
        string[]? prototypeActions = null,
        CancellationToken ct = default)
        => host.MountSkillHeadAsync(Id.Brain, skillId, head, prototypeVectors, prototypeActions, ct);

    public Task RemoveSkillHeadAsync(string skillId, CancellationToken ct = default)
        => host.RemoveSkillHeadAsync(Id.Brain, skillId, ct);

    public Task InhibitSkillHeadAsync(string skillId, bool inhibited, CancellationToken ct = default)
        => host.InhibitSkillHeadAsync(Id.Brain, skillId, inhibited, ct);
}
