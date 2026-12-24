using IntoChat.Access;
using IntoChat.Jobs;
using IntoChat.Modules.AI.Agents.Signals;
using IntoChat.Modules.AI.Attachments;
using IntoChat.Modules.AI.Conversations;
using IntoChat.Modules.AI.Memory;
using IntoChat.Modules.AI.Resonance.Domain;
using IntoChat.Modules.Apps.DevBox;
using IntoChat.Modules.Behaviors;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.Modules.AI.Resonance.Application;

[Neuron("ai.resonance")]
[Reacts(typeof(ISkill), typeof(SkillEvolved))]
[Reacts(typeof(IPersonalMemory), typeof(AttachmentStored))]
[Reacts(typeof(IDevBox), typeof(DevBoxWorkspaceMutated))]
[Reacts(typeof(IDevBox), typeof(DevBoxGitChanged))]
[Reacts(typeof(IInoWorkbench), typeof(DevBoxWorkspaceMutated))]
[Reacts(typeof(IInoWorkbench), typeof(DevBoxGitChanged))]
[Reacts(typeof(IJobTracker), typeof(OrchestrationCodeChanged))]
[Reacts(typeof(ConversationNeuron), typeof(TurnSettled))]
internal sealed partial class ResonanceFieldNeuron(
    BrainResonanceCoordinator? coordinator = null,
    CallerAuthority? edge = null,
    IServiceProvider? services = null,
    TimeProvider? clock = null,
    ILogger<ResonanceFieldNeuron>? logger = null,
    IBrainMindHost? host = null) : Neuron, IResonanceField
{
    private const string IdleSleepTimerName = "gi.idle-sleep";
    private static readonly TimeSpan IdleSleepConsolidationDelay = TimeSpan.FromSeconds(15);

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<ResonanceFieldNeuron>.Instance;
    private IBrainMindHost? _resolvedHost;
    private bool _sleepConsolidationPending;

    [On]
    public Task On(AttachmentStored attachment)
    { ArgumentNullException.ThrowIfNull(attachment); return TryResolveMindHost() is { } mh ? ResonanceQueryService.HandleAttachmentStoredAsync(mh, Id.Brain, attachment, _logger) : Task.CompletedTask; }

    [On]
    public Task On(SkillEvolved evolved)
    { ArgumentNullException.ThrowIfNull(evolved); return TryResolveMindHost() is { } mh ? ResonanceFieldUpdater.HandleSkillEvolvedAsync(mh, Brain, Context, Id.Brain, evolved, _logger) : Task.CompletedTask; }

    [On]
    public Task On(DevBoxWorkspaceMutated mutated)
    { ArgumentNullException.ThrowIfNull(mutated); return TryResolveMindHost() is { } mh ? ResonanceQueryService.HandleDevBoxWorkspaceMutatedAsync(mh, Id.Brain, mutated, _clock, _logger) : Task.CompletedTask; }

    [On]
    public Task On(DevBoxGitChanged gitChanged)
    { ArgumentNullException.ThrowIfNull(gitChanged); return TryResolveMindHost() is { } mh ? ResonanceQueryService.HandleDevBoxGitChangedAsync(mh, Id.Brain, gitChanged, _logger) : Task.CompletedTask; }

    [On]
    public Task On(OrchestrationCodeChanged codeChanged)
    { ArgumentNullException.ThrowIfNull(codeChanged); return TryResolveMindHost() is { } mh ? ResonanceQueryService.HandleCodeChangedAsync(mh, Id.Brain, codeChanged, _logger) : Task.CompletedTask; }

    [On]
    public async Task On(TurnSettled settled)
    {
        ArgumentNullException.ThrowIfNull(settled);
        if (TryResolveMindHost() is not { } mh)
        {
            return;
        }

        if (await ResonanceFieldUpdater.HandleTurnSettledAsync(mh, Id.Brain, settled, _logger).ConfigureAwait(true))
        {
            ScheduleIdleSleepConsolidation();
        }
    }

    protected override async Task OnReminder(string name, CancellationToken cancellationToken)
    {
        if (!string.Equals(name, IdleSleepTimerName, StringComparison.Ordinal) || !_sleepConsolidationPending) { return; }
        _sleepConsolidationPending = false;
        try
        {
            var summary = await MindHost().GetReadSummary(Id.Brain).ConfigureAwait(true);
            if (summary.PendingDeltaEdgeCount >= 24) { _ = await MindHost().RunSleepConsolidationAsync(Id.Brain, ct: cancellationToken).ConfigureAwait(true); }
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { IdleSleepSkipped(_logger, ex, Id.Brain.Value); }
    }

    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave]
    public Task<ResonanceFieldGateOutcome> EvaluateTurn(string utterance, string modality = "chat", string anchor = "conversations/main", CancellationToken ct = default)
    { RequireTrustedBrainCaller(); return ResonanceQueryService.EvaluateTurnAsync(MindHost(), Id.Brain, _clock, utterance, modality, anchor, ct); }

    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave]
    public Task<ExpertiseTurnPack> PrepareTurn(string utterance, string conversationKey = "conversations/main", string modality = "chat", string[]? extraCasSeeds = null, CancellationToken ct = default)
    { RequireTrustedBrainCaller(); DeferIdleSleepConsolidation(); return ResonanceQueryService.PrepareTurnAsync(MindHost(), Id.Brain, _clock, services, utterance, conversationKey, modality, extraCasSeeds, ct); }

    public async Task RecordEpisode(string runId, string utterance, string replyText, ResonanceEpisodeToolCall[] toolCalls, string modality = "chat", string conversationKey = "conversations/main", CancellationToken ct = default)
    {
        RequireTrustedBrainCaller();
        if (string.IsNullOrWhiteSpace(utterance)) { return; }
        var memoryEmbedder = services?.GetService<IMemoryEmbedder>();
        var epVec = memoryEmbedder is not null ? await memoryEmbedder.EmbedAsync(utterance, ct).ConfigureAwait(true) : HybridMemoryEmbedder.LocalDeterministicEmbed(utterance);
        var traces = (toolCalls ?? []).Select(static t => (t.ToolName, t.ArgumentsJson, t.ResultJson)).ToArray();
        await MindHost().RecordSystemTwoEpisodeAsync(Id.Brain, runId, utterance, replyText, traces, epVec, modality, conversationKey, ct).ConfigureAwait(true);
    }

#pragma warning disable ORLEANS0001 // IResonanceField is in locked sdk/, and RuntimeStabilityV3Facts requires [AlwaysInterleave] on ResonanceFieldNeuron methods.
    [Orleans.Concurrency.AlwaysInterleave]
    public Task<GiProjectXRayOutcome> StartProjectXRay(string rootPath, string? projectGoal = null, int maxFiles = 512, bool queueTeacherDistillation = true, CancellationToken ct = default)
#pragma warning restore ORLEANS0001
    {
        RequireTrustedBrainCaller();
        ArgumentException.ThrowIfNullOrWhiteSpace(rootPath);
        return ResonanceFieldUpdater.StartProjectXRayAsync(MindHost(), Brain, Context, Id.Brain, services, _clock, _logger, rootPath, projectGoal, maxFiles, queueTeacherDistillation, ct);
    }

    [Orleans.Concurrency.ReadOnly]
    public async Task<GiExportedExpertisePack> ExportExperienceExpertise(string? domainPrefix = null, float minQualityScore = 1.0f, CancellationToken ct = default)
    { RequireTrustedBrainCaller(); await MindHost().EnsureHydratedAsync(Id.Brain, ct).ConfigureAwait(true); return await ProjectXRayPipeline.ExportSanitizedExpertiseAsync(MindHost(), Id.Brain, domainPrefix, minQualityScore, _clock).ConfigureAwait(true); }

    public Task<int> ImportExperienceExpertise(GiExportedExpertisePack pack, string? experienceAnchor = null, CancellationToken ct = default)
    { RequireTrustedBrainCaller(); ArgumentNullException.ThrowIfNull(pack); return ResonanceQueryService.ImportExperienceExpertiseAsync(MindHost(), Id.Brain, pack, experienceAnchor, ct); }

    [Orleans.Concurrency.ReadOnly]
    public Task<PortableKnowledgeGraph> ExportKnowledgeGraph(string packId, string? domainPrefix = null, float minQualityScore = 0.9f, CancellationToken ct = default)
    { RequireTrustedBrainCaller(); return PortableKnowledgeGraphService.ExportAsync(MindHost(), Brain, Context, Id.Brain, packId, domainPrefix, minQualityScore, _clock, ct); }

    public Task<int> ImportKnowledgeGraph(PortableKnowledgeGraph graph, bool mountScripts = true, CancellationToken ct = default)
    { RequireTrustedBrainCaller(); return PortableKnowledgeGraphService.ImportAsync(MindHost(), Brain, Context, Id.Brain, graph, mountScripts, edge ?? services?.GetService<CallerAuthority>(), services, ct); }

#pragma warning disable ORLEANS0001 // IResonanceField is in locked sdk/, and RuntimeStabilityV3Facts requires [AlwaysInterleave] on ResonanceFieldNeuron methods.
    [Orleans.Concurrency.AlwaysInterleave]
    public Task<GiSourceIngestionOutcome> IngestSource(string rootPath, string? focusTopic = null, int maxFiles = 256, bool useTeacherModel = true, CancellationToken ct = default)
    { RequireTrustedBrainCaller(); return ResonanceFieldUpdater.IngestSourceAsync(MindHost(), Brain, Context, Id.Brain, services, _logger, rootPath, focusTopic, maxFiles, useTeacherModel, ct); }

    [Orleans.Concurrency.AlwaysInterleave]
    public async Task<GiReadinessSnapshot> Consolidate(int minClusterEpisodes = 2, CancellationToken ct = default)
#pragma warning restore ORLEANS0001
    {
        RequireTrustedBrainCaller();
        await MindHost().EnsureHydratedAsync(Id.Brain, ct).ConfigureAwait(true);
        _ = await ResonanceQueryService.SyncMountedSkillsCoreAsync(MindHost(), Brain, Context, Id.Brain, _logger, ct).ConfigureAwait(true);
        _ = await MindHost().RunSleepConsolidationAsync(Id.Brain, Math.Max(2, minClusterEpisodes), ct: ct).ConfigureAwait(true);
        return await ResonanceQueryService.BuildSnapshotAsync(MindHost(), Id.Brain).ConfigureAwait(true);
    }

    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave]
    public async Task<GiReadinessSnapshot> Snapshot(CancellationToken ct = default)
    { RequireTrustedBrainCaller(); await MindHost().EnsureHydratedAsync(Id.Brain, ct).ConfigureAwait(true); return await ResonanceQueryService.BuildSnapshotAsync(MindHost(), Id.Brain).ConfigureAwait(true); }

    public async Task<int> SyncMountedSkills(CancellationToken ct = default)
    { RequireTrustedBrainCaller(); await MindHost().EnsureHydratedAsync(Id.Brain, ct).ConfigureAwait(true); return await ResonanceQueryService.SyncMountedSkillsCoreAsync(MindHost(), Brain, Context, Id.Brain, _logger, ct).ConfigureAwait(true); }

    public Task<ResonanceSkillSynthesisOutcome> SynthesizeAndMountReactiveSkill(string skillId, string goalSpecification, CancellationToken ct = default)
    { RequirePrivilegedBrainCaller(); return ResonanceQueryService.SynthesizeAndMountReactiveSkillAsync(MindHost(), Brain, Context, Id.Brain, edge, services, _logger, skillId, goalSpecification, ct); }

    public Task<string> Observe(KnotObservation observation, CancellationToken ct = default)
    { RequireTrustedBrainCaller(); ArgumentNullException.ThrowIfNull(observation); return MindHost().ObserveKnotAsync(Id.Brain, observation, ct).AsTask(); }

    public Task<int> Inhibit(KnotInhibition inhibition, CancellationToken ct = default)
    { RequireTrustedBrainCaller(); ArgumentNullException.ThrowIfNull(inhibition); return MindHost().InhibitKnotAsync(Id.Brain, inhibition, ct).AsTask(); }

    private IBrainMindHost? TryResolveMindHost()
    {
        if (_resolvedHost is not null) { return _resolvedHost; }
        if (host is not null) { return _resolvedHost = host; }
        if (IsAttached && Context.ClassOf(BrainMindNeuron.NeuronType) is not null)
        {
            var authority = edge ?? services?.GetService<CallerAuthority>();
            var mindProxy = Context.Get<IBrainMind>(new NeuronId(Id.Brain, BrainMindNeuron.NeuronType, BrainMindNeuron.DefaultKey));
            return _resolvedHost = new BrainMindHost(mindProxy, Id.Brain, authority);
        }

        return coordinator is not null ? (_resolvedHost = coordinator.HostFor(Id.Brain)) : null;
    }

    private IBrainMindHost MindHost()
        => TryResolveMindHost() ?? throw new InvalidOperationException("ResonanceFieldNeuron requires an ai.mind neuron or a BrainResonanceCoordinator.");

    private void ScheduleIdleSleepConsolidation()
    {
        _sleepConsolidationPending = true;
        if (IsAttached) { Context.Timers.Start(IdleSleepTimerName, IdleSleepConsolidationDelay, period: null); }
    }

    private void DeferIdleSleepConsolidation()
    {
        if (_sleepConsolidationPending && IsAttached) { Context.Timers.Start(IdleSleepTimerName, IdleSleepConsolidationDelay, period: null); }
    }

    private void RequireTrustedBrainCaller()
    {
        var caller = RequireSameBrain();
        if (caller.Actor is not (Actor.Person or Actor.Kernel or Actor.Module or Actor.Agent or Actor.App))
        { throw new UnauthorizedAccessException($"ResonanceFieldNeuron refuses untrusted caller '{caller.Actor.GetType().Name}'."); }
    }

    private void RequirePrivilegedBrainCaller()
    {
        var caller = RequireSameBrain();
        if (caller.Actor is not (Actor.Person or Actor.Kernel or Actor.Module or Actor.Agent))
        { throw new UnauthorizedAccessException($"ResonanceFieldNeuron refuses non-privileged caller '{caller.Actor.GetType().Name}' for reactive skill synthesis."); }
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Background idle sleep consolidation skipped for brain '{Brain}'.")]
    private static partial void IdleSleepSkipped(ILogger logger, Exception ex, string brain);
}
