using System.Runtime.CompilerServices;
using IntoChat.Chat.Contracts;
using IntoChat.Graph;
using IntoChat.Invocation;
using IntoChat.Modules.AI.Memory;
using IntoChat.Modules.AI.Resonance;
using IntoChat.Modules.Apps.DevBox;
using IntoChat.Modules.Behaviors;
using IntoChat.Neurons;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Knowledge;

internal static class ResonanceFieldBridgeRegistration
{
#pragma warning disable CA2255
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Register()
    {
        ContractGrainBridge.RegisterStateless<IResonanceField>(
            "ai.resonance",
            static (sp, id) => new ResonanceFieldNeuron(id, sp.GetRequiredService<KnowledgeArenaHost>()));
    }
}

[Neuron("ai.resonance")]
public sealed partial class ResonanceFieldNeuron(NeuronId id, KnowledgeArenaHost arenaHost) : IResonanceField
{
    public NeuronId Id => id;

    public IAsyncEnumerable<Signal> ProcessAsync(ReadOnlyMemory<Signal> signals, CancellationToken ct = default)
        => EmptySignals();

    private static async IAsyncEnumerable<Signal> EmptySignals()
    {
        await Task.CompletedTask;
        yield break;
    }

    public Task OnChatMessageSentAsync(ChatMessageSent message, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        return arenaHost.ObserveAsync(
            Id.Brain,
            new KnotObservation(
                PrimaryKnotId: $"chat:msg:{message.ThreadId}:{message.Revision}",
                Modality: KnotModality.Text,
                ContentCasSha256: null,
                EnvironmentAnchor: $"conversations/{message.ThreadId}",
                TiedKnotIds: [$"thread:{message.ThreadId}"]),
            ct);
    }

    public Task OnChatReplyCompletedAsync(ChatReplyCompleted reply, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(reply);
        return arenaHost.ObserveAsync(
            Id.Brain,
            new KnotObservation(
                PrimaryKnotId: $"chat:reply:{reply.ThreadId}",
                Modality: KnotModality.Text,
                ContentCasSha256: null,
                EnvironmentAnchor: $"conversations/{reply.ThreadId}",
                TiedKnotIds: [$"thread:{reply.ThreadId}"]),
            ct);
    }

    public Task OnSkillEvolvedAsync(SkillEvolved evolved, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(evolved);
        return arenaHost.ObserveAsync(
            Id.Brain,
            new KnotObservation(
                PrimaryKnotId: $"skill:{evolved.SkillId}:v{evolved.Version}",
                Modality: KnotModality.ToolBinding,
                ContentCasSha256: evolved.Sha256,
                EnvironmentAnchor: "skills",
                TiedKnotIds: [$"skill:{evolved.SkillId}"]),
            ct);
    }

    public Task OnDevBoxWorkspaceMutatedAsync(DevBoxWorkspaceMutated mutated, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(mutated);
        return arenaHost.ObserveAsync(
            Id.Brain,
            new KnotObservation(
                PrimaryKnotId: $"devbox:mutation:{mutated.GetHashCode():x}",
                Modality: KnotModality.StructuralRef,
                ContentCasSha256: null,
                EnvironmentAnchor: "devbox",
                TiedKnotIds: ["devbox"]),
            ct);
    }

    public Task OnDevBoxGitChangedAsync(DevBoxGitChanged gitChanged, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(gitChanged);
        return arenaHost.ObserveAsync(
            Id.Brain,
            new KnotObservation(
                PrimaryKnotId: $"devbox:git:{gitChanged.Branch ?? "head"}",
                Modality: KnotModality.StructuralRef,
                ContentCasSha256: null,
                EnvironmentAnchor: "devbox",
                TiedKnotIds: [gitChanged.Branch ?? "head"]),
            ct);
    }

    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave]
    public Task<ResonanceFieldGateOutcome> EvaluateTurn(
        string utterance,
        string modality = "chat",
        string anchor = "conversations/main",
        CancellationToken ct = default)
        => arenaHost.EvaluateTurnAsync(Id.Brain, utterance, modality, anchor, ct);

    public Task<bool> LearnReflexOutcome(
        string utterance,
        string routeId,
        string groundedReply,
        float valence,
        string anchor = "conversations/main",
        CancellationToken ct = default)
        => arenaHost.LearnReflexOutcomeAsync(Id.Brain, utterance, routeId, groundedReply, valence, anchor, ct);

    public Task<GiReadinessSnapshot> Consolidate(int minClusterEpisodes = 2, CancellationToken ct = default)
        => arenaHost.ConsolidateAsync(Id.Brain, ct);

    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave]
    public Task<GiReadinessSnapshot> Snapshot(CancellationToken ct = default)
        => arenaHost.SnapshotAsync(Id.Brain, ct);

    public Task<string> Observe(KnotObservation observation, CancellationToken ct = default)
        => arenaHost.ObserveAsync(Id.Brain, observation, ct);

    public Task<int> Inhibit(KnotInhibition inhibition, CancellationToken ct = default)
        => arenaHost.InhibitAsync(Id.Brain, inhibition, ct);

    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave]
    public async Task<ExpertiseTurnPack> PrepareTurn(
        string utterance,
        string conversationKey = "conversations/main",
        string modality = "chat",
        string[]? extraCasSeeds = null,
        CancellationToken ct = default)
    {
        var outcome = await arenaHost.EvaluateTurnAsync(Id.Brain, utterance, modality, conversationKey, ct);
        return new ExpertiseTurnPack(
            HitSystemOne: outcome.HitFastPath,
            WinningRuleId: outcome.WinningRuleId,
            GroundedReplyText: outcome.GroundedReplyText,
            PlannedCalls: outcome.PlannedCalls,
            ExpertiseInstructionsBlock: outcome.ResonantTopologyBlock,
            PreferredTools: outcome.PreferredToolHints ?? [],
            ElapsedMilliseconds: outcome.ElapsedMilliseconds);
    }

    public Task RecordEpisode(
        string runId,
        string utterance,
        string replyText,
        ResonanceEpisodeToolCall[] toolCalls,
        string modality = "chat",
        string conversationKey = "conversations/main",
        CancellationToken ct = default)
        => arenaHost.ObserveAsync(
            Id.Brain,
            new KnotObservation(
                PrimaryKnotId: $"episode:{runId}",
                Modality: KnotModality.Text,
                ContentCasSha256: null,
                EnvironmentAnchor: conversationKey,
                TiedKnotIds: toolCalls.Select(static t => $"tool:{t.ToolName}").ToArray(),
                Summary: utterance),
            ct);
}
