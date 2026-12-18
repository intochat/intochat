using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Contracts;
using DigitalBrain.Graph;
using DigitalBrain.Neurons;
using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Modules.AI.Agents.Signals;
using IntoChat.OS.Modules.AI.Attachments;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Resonance.Domain;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Behaviors;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI.Resonance.Application;

/// <summary>
/// Per-brain Orleans grain (<c>[Neuron("ai.resonance")]</c>) delegating query, ingestion, and synthesis
/// orchestration to <see cref="ResonanceQueryService"/>.
/// </summary>
[Neuron("ai.resonance")]
[Reacts(typeof(ISkill), typeof(SkillEvolved))]
[Reacts(typeof(IAttachments), typeof(AttachmentStored))]
[Reacts(typeof(IDevBox), typeof(DevBoxWorkspaceMutated))]
[Reacts(typeof(IDevBox), typeof(DevBoxGitChanged))]
[Reacts(typeof(IInoWorkbench), typeof(DevBoxWorkspaceMutated))]
[Reacts(typeof(IInoWorkbench), typeof(DevBoxGitChanged))]
[Reacts(typeof(IWork), typeof(WorkEvent.CodeChanged))]
[Reacts(typeof(IConversation), typeof(TurnSettled))]
internal sealed class ResonanceFieldNeuron(
    BrainResonanceCoordinator? coordinator = null,
    EdgeAuthority? edge = null,
    IServiceProvider? services = null,
    TimeProvider? clock = null,
    ILogger<ResonanceFieldNeuron>? logger = null,
    IBrainMindHost? host = null) : Neuron, IResonanceField
{
    private static readonly TimeSpan IdleSleepConsolidationDelay = TimeSpan.FromSeconds(15);

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<ResonanceFieldNeuron>.Instance;
    private readonly BrainResonanceCoordinator? _coordinator = coordinator;
    private readonly IBrainMindHost? _explicitHost = host;
    private IBrainMindHost? _resolvedHost;
    private ITimer? _idleSleepTimer;
    private int _sleepConsolidationPending;
    private int _sleepConsolidationRunning;

    private IBrainMindHost MindHost()
    {
        if (_resolvedHost is not null) { return _resolvedHost; }
        if (_explicitHost is not null) { return _resolvedHost = _explicitHost; }

        if (IsAttached)
        {
            var brain = Id.Brain;
            if (services?.GetService(typeof(global::Orleans.IGrainFactory)) is not null)
            {
                var target = new NeuronId(brain, BrainMindNeuron.NeuronType, BrainMindNeuron.DefaultKey);
                var authority = edge ?? services.GetService<EdgeAuthority>();
                var caller = authority?.Module("ai.resonance", brain)
                    ?? throw new InvalidOperationException("ResonanceFieldNeuron requires an EdgeAuthority to delegate to its single-writer mind grain.");
                var wire = DigitalBrain.Runtime.Orleans.Hosting.NeuronProxyHosting.CallAs<IBrainMindWire>(services, target, caller);
                return _resolvedHost = new BrainMindWireHost(wire, brain);
            }
            if (_coordinator is not null) { return _resolvedHost = _coordinator.HostFor(brain); }
            var proxyTarget = new NeuronId(brain, BrainMindNeuron.NeuronType, BrainMindNeuron.DefaultKey);
            return _resolvedHost = new BrainMindWireHost(Context.Get<IBrainMindWire>(proxyTarget), brain);
        }

        var detached = _coordinator ?? throw new InvalidOperationException("A detached ResonanceFieldNeuron requires a BrainResonanceCoordinator.");
        return _resolvedHost = new BrainResonanceCoordinatorMindHost(detached);
    }

    [On]
    public Task On(AttachmentStored attachment) { ArgumentNullException.ThrowIfNull(attachment); return ResonanceQueryService.HandleAttachmentStoredAsync(MindHost(), Id.Brain, attachment, _logger); }

    [On]
    public async Task On(SkillEvolved evolved)
    {
        ArgumentNullException.ThrowIfNull(evolved);
        if (string.IsNullOrWhiteSpace(evolved.SkillId) || Context.ClassOf("workspace.skill") is null) { return; }
        try
        {
            var snapshot = await Brain.Get<ISkill>(IScriptCursor.Name(evolved.SkillId.Trim())).Read().ConfigureAwait(true);
            _ = await MindHost().IngestReactiveSkillAsync(Id.Brain, snapshot).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        { _logger.LogDebug(ex, "Graph B reactive skill ingestion skipped for evolved skill '{SkillId}'.", evolved.SkillId); }
    }

    [On]
    public Task On(DevBoxWorkspaceMutated mutated) { ArgumentNullException.ThrowIfNull(mutated); return ResonanceQueryService.HandleDevBoxWorkspaceMutatedAsync(MindHost(), Id.Brain, mutated, _clock, _logger); }

    [On]
    public Task On(DevBoxGitChanged gitChanged) { ArgumentNullException.ThrowIfNull(gitChanged); return ResonanceQueryService.HandleDevBoxGitChangedAsync(MindHost(), Id.Brain, gitChanged, _logger); }

    [On]
    public Task On(WorkEvent.CodeChanged codeChanged) { ArgumentNullException.ThrowIfNull(codeChanged); return ResonanceQueryService.HandleCodeChangedAsync(MindHost(), Id.Brain, codeChanged, _logger); }

    [On]
    public async Task On(TurnSettled settled)
    {
        ArgumentNullException.ThrowIfNull(settled);
        if (string.IsNullOrWhiteSpace(settled.UserText)) { return; }
        try
        {
            await MindHost().EnsureHydratedAsync(Id.Brain, CancellationToken.None).ConfigureAwait(true);
            if (!string.IsNullOrWhiteSpace(settled.SingleTool))
            {
                var toolName = settled.SingleTool.Trim();
                var intentTokens = ConceptTokenizer.ExtractStructuralTokens(settled.UserText).Take(10).Select(static t => $"knot:{t}").ToArray();
                _ = await MindHost().ObserveKnotAsync(Id.Brain, new KnotObservation($"tool:{toolName}", KnotModality.ToolBinding, null, toolName, intentTokens, OutcomeScore: 1.0f, Summary: $"Single tool precedent: {toolName}"), CancellationToken.None).ConfigureAwait(true);
            }
            ScheduleIdleSleepConsolidation();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        { _logger.LogDebug(ex, "Graph B reactive TurnSettled handling skipped for '{RunId}'.", settled.RunId); }
    }

    private void ScheduleIdleSleepConsolidation()
    {
        Interlocked.Exchange(ref _sleepConsolidationPending, 1);
        if (_idleSleepTimer is null)
        { _idleSleepTimer = _clock.CreateTimer(static state => ((ResonanceFieldNeuron)state!).OnIdleSleepTimerFired(), this, IdleSleepConsolidationDelay, Timeout.InfiniteTimeSpan); }
        else { _idleSleepTimer.Change(IdleSleepConsolidationDelay, Timeout.InfiniteTimeSpan); }
    }

    private void DeferIdleSleepConsolidationForLiveTurn()
    {
        if (Volatile.Read(ref _sleepConsolidationPending) != 0) { _idleSleepTimer?.Change(IdleSleepConsolidationDelay, Timeout.InfiniteTimeSpan); }
    }

    private void OnIdleSleepTimerFired()
    {
        if (Interlocked.Exchange(ref _sleepConsolidationPending, 0) == 0) { return; }
        if (Interlocked.CompareExchange(ref _sleepConsolidationRunning, 1, 0) != 0) { return; }
        _ = Task.Run(async () =>
        {
            try
            {
                var arena = await MindHost().ArenaFor(Id.Brain);
                if (arena.PendingDeltaEdgeCount >= 24) { _ = await MindHost().RunSleepConsolidationAsync(Id.Brain, ct: CancellationToken.None); }
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { _logger.LogDebug(ex, "Background idle sleep consolidation skipped for brain '{Brain}'.", Id.Brain.Value); }
            finally { Interlocked.Exchange(ref _sleepConsolidationRunning, 0); }
        });
    }

    [ReadOnlyCall, Interleaves]
    public Task<ResonanceFieldGateOutcome> EvaluateTurn(string utterance, string modality = "chat", string anchor = "conversations/main", CancellationToken ct = default)
    { RequireTrustedBrainCaller(); return ResonanceQueryService.EvaluateTurnAsync(MindHost(), Id.Brain, _clock, utterance, modality, anchor, ct); }

    [ReadOnlyCall, Interleaves]
    public Task<ExpertiseTurnPack> PrepareTurn(string utterance, string conversationKey = "conversations/main", string modality = "chat", string[]? extraCasSeeds = null, CancellationToken ct = default)
    { RequireTrustedBrainCaller(); DeferIdleSleepConsolidationForLiveTurn(); return ResonanceQueryService.PrepareTurnAsync(MindHost(), Id.Brain, _clock, services, utterance, conversationKey, modality, extraCasSeeds, ct); }

    [Interleaves]
    public async Task RecordEpisode(string runId, string utterance, string replyText, ResonanceEpisodeToolCall[] toolCalls, string modality = "chat", string conversationKey = "conversations/main", CancellationToken ct = default)
    {
        RequireTrustedBrainCaller();
        if (string.IsNullOrWhiteSpace(utterance)) { return; }
        var memoryEmbedder = services?.GetService<IMemoryEmbedder>();
        var epVec = memoryEmbedder is not null ? await memoryEmbedder.EmbedAsync(utterance, ct).ConfigureAwait(true) : HybridMemoryEmbedder.LocalDeterministicEmbed(utterance);
        var traces = (toolCalls ?? []).Select(static t => (t.ToolName, t.ArgumentsJson, t.ResultJson)).ToArray();
        await MindHost().RecordSystemTwoEpisodeAsync(Id.Brain, runId, utterance, replyText, traces, epVec, modality, conversationKey, ct).ConfigureAwait(true);
    }

    [Interleaves]
    public async Task<GiProjectXRayOutcome> StartProjectXRay(string rootPath, string? projectGoal = null, int maxFiles = 512, bool queueTeacherDistillation = true, CancellationToken ct = default)
    {
        RequireTrustedBrainCaller(); ArgumentException.ThrowIfNullOrWhiteSpace(rootPath);
        var hasWork = Context.ClassOf("ai.work") is not null;
        var workId = $"xray-{Guid.NewGuid():N}";
        IWork? workProxy = null;
        if (hasWork)
        {
            workProxy = Brain.Get<IWork>(IWork.DefaultKey);
            var snap = await workProxy.Begin("ai.resonance", $"xray:{rootPath.GetHashCode():x8}:{_clock.GetUtcNow().ToUnixTimeSeconds()}", $"Project X-Ray: {Path.GetFileName(rootPath.TrimEnd('\\', '/'))}", Math.Clamp(maxFiles, 16, 1024), "system/resonance", ct).ConfigureAwait(true);
            workId = snap.WorkId;
        }
        var outcome = await MindHost().StartProjectXRayAsync(Id.Brain, rootPath, projectGoal, workId).ConfigureAwait(true);
        if (queueTeacherDistillation)
        {
            var teacher = await ResonanceQueryService.ResolveTeacherClientAsync(services, Id.Brain, _logger, ct).ConfigureAwait(true);
            ProjectXRayPipeline.LaunchBackgroundDeepDistillation(MindHost(), Id.Brain, rootPath, projectGoal, maxFiles, teacher, services?.GetService<SovereignHome>(), workProxy, hasWork ? workId : null, _logger);
            return outcome with { BackgroundDistillationQueued = true };
        }
        if (workProxy is not null) { await workProxy.Complete(workId, ct).ConfigureAwait(true); }
        return outcome;
    }

    [ReadOnlyCall, Interleaves]
    public async Task<GiExportedExpertisePack> ExportExperienceExpertise(string? domainPrefix = null, float minQualityScore = 1.0f, CancellationToken ct = default)
    { RequireTrustedBrainCaller(); await MindHost().EnsureHydratedAsync(Id.Brain, ct).ConfigureAwait(true); return await ProjectXRayPipeline.ExportSanitizedExpertiseAsync(MindHost(), Id.Brain, domainPrefix, minQualityScore, _clock).ConfigureAwait(true); }

    [Interleaves]
    public Task<int> ImportExperienceExpertise(GiExportedExpertisePack pack, string? experienceAnchor = null, CancellationToken ct = default)
    { RequireTrustedBrainCaller(); ArgumentNullException.ThrowIfNull(pack); return ResonanceQueryService.ImportExperienceExpertiseAsync(MindHost(), Id.Brain, pack, experienceAnchor, ct); }

    [Interleaves]
    public async Task<GiSourceIngestionOutcome> IngestSource(string rootPath, string? focusTopic = null, int maxFiles = 256, bool useTeacherModel = true, CancellationToken ct = default)
    {
        RequireTrustedBrainCaller();
        string? workId = null;
        if (Context.ClassOf("ai.work") is not null)
        { workId = (await Brain.Get<IWork>().Begin("ai.resonance", $"ingest:{rootPath.GetHashCode():x8}", $"Ingest {Path.GetFileName(rootPath.TrimEnd('\\', '/'))}", Math.Clamp(maxFiles, 1, 4096), "system/resonance", ct).ConfigureAwait(true)).WorkId; }
        try
        {
            var teacher = useTeacherModel ? await ResonanceQueryService.ResolveTeacherClientAsync(services, Id.Brain, _logger, ct).ConfigureAwait(true) : null;
            var outcome = await MindHost().IngestSourceAsync(Id.Brain, rootPath, focusTopic, maxFiles, teacher, services?.GetService<SovereignHome>(),
                onProgress: workId is null ? null : async done => await Brain.Get<IWork>().Advance(workId, done, done, ct).ConfigureAwait(true), ct: ct).ConfigureAwait(true);
            if (workId is not null) { await Brain.Get<IWork>().Complete(workId, ct).ConfigureAwait(true); }
            return outcome with { WorkId = workId };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        { if (workId is not null) { await Brain.Get<IWork>().Fail(workId, ex.Message, CancellationToken.None).ConfigureAwait(true); } throw; }
    }

    [Interleaves]
    public async Task<GiReadinessSnapshot> Consolidate(int minClusterEpisodes = 2, CancellationToken ct = default)
    {
        RequireTrustedBrainCaller();
        await MindHost().EnsureHydratedAsync(Id.Brain, ct).ConfigureAwait(true);
        _ = await ResonanceQueryService.SyncMountedSkillsCoreAsync(MindHost(), Brain, Context, Id.Brain, _logger, ct).ConfigureAwait(true);
        _ = await MindHost().RunSleepConsolidationAsync(Id.Brain, Math.Max(2, minClusterEpisodes), ct: ct).ConfigureAwait(true);
        return await ResonanceQueryService.BuildSnapshotAsync(MindHost(), Id.Brain).ConfigureAwait(true);
    }

    [ReadOnlyCall, Interleaves]
    public async Task<GiReadinessSnapshot> Snapshot(CancellationToken ct = default)
    { RequireTrustedBrainCaller(); await MindHost().EnsureHydratedAsync(Id.Brain, ct).ConfigureAwait(true); return await ResonanceQueryService.BuildSnapshotAsync(MindHost(), Id.Brain).ConfigureAwait(true); }

    [Interleaves]
    public async Task<int> SyncMountedSkills(CancellationToken ct = default)
    { RequireTrustedBrainCaller(); await MindHost().EnsureHydratedAsync(Id.Brain, ct).ConfigureAwait(true); return await ResonanceQueryService.SyncMountedSkillsCoreAsync(MindHost(), Brain, Context, Id.Brain, _logger, ct).ConfigureAwait(true); }

    [Interleaves]
    public Task<ResonanceSkillSynthesisOutcome> SynthesizeAndMountReactiveSkill(string skillId, string goalSpecification, CancellationToken ct = default)
    { RequirePrivilegedBrainCaller(); return ResonanceQueryService.SynthesizeAndMountReactiveSkillAsync(MindHost(), Brain, Context, Id.Brain, edge, services, _logger, skillId, goalSpecification, ct); }

    [Interleaves]
    public Task<string> Observe(KnotObservation observation, CancellationToken ct = default)
    { RequireTrustedBrainCaller(); ArgumentNullException.ThrowIfNull(observation); return MindHost().ObserveKnotAsync(Id.Brain, observation, ct).AsTask(); }

    [Interleaves]
    public Task<int> Inhibit(KnotInhibition inhibition, CancellationToken ct = default)
    { RequireTrustedBrainCaller(); ArgumentNullException.ThrowIfNull(inhibition); return MindHost().InhibitKnotAsync(Id.Brain, inhibition, ct).AsTask(); }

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
}
