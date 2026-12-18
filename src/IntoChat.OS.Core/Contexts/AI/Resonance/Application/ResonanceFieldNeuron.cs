using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Contracts;
using DigitalBrain.Graph;
using DigitalBrain.Neurons;
using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Modules.AI.Agents.Signals;
using IntoChat.OS.Modules.AI.Attachments;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Resonance.Domain;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Behaviors;
using IntoChat.OS.Modules.Flutter.Conversations;
using DigitalBrain.State;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI.Resonance.Application;

/// <summary>
/// Per-brain Orleans grain (<c>[Neuron("ai.resonance")]</c>, <c>doc3 §3.1</c>) hosting the brain's
/// <see cref="BrainMindAggregate"/> behind typed <see cref="IResonanceField"/> neuron calls and reactively
/// ingesting &amp; synthesizing live C# <see cref="ISkill"/> + Gherkin <c>.feature</c> specs and DevBox/Work outcomes into Graph B.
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
    private static readonly TimeSpan PrepareTurnBudget = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan IdleSleepConsolidationDelay = TimeSpan.FromSeconds(15);

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<ResonanceFieldNeuron>.Instance;
    private readonly BrainResonanceCoordinator? _coordinator = coordinator;
    private readonly IBrainMindHost? _explicitHost = host;
    private IBrainMindHost? _resolvedHost;
    private ITimer? _idleSleepTimer;
    private int _sleepConsolidationPending;
    private int _sleepConsolidationRunning;

    /// <summary>
    /// The single-writer mind for this brain: the <see cref="IBrainMind"/> grain when attached (resolved through the
    /// host's neuron proxies), or the in-process coordinator facade when the neuron runs detached (unit facts that
    /// construct the coordinator/facade directly). Never a process-global per-brain cache.
    /// </summary>
    private IBrainMindHost MindHost()
    {
        if (_resolvedHost is not null)
        {
            return _resolvedHost;
        }

        if (_explicitHost is not null)
        {
            return _resolvedHost = _explicitHost;
        }

        if (IsAttached)
        {
            var brain = Id.Brain;
            if (services?.GetService(typeof(global::Orleans.IGrainFactory)) is not null)
            {
                var target = new DigitalBrain.NeuronId(brain, BrainMindNeuron.NeuronType, BrainMindNeuron.DefaultKey);
                var authority = edge ?? services.GetService<EdgeAuthority>();
                var caller = authority?.Module("ai.resonance", brain)
                    ?? throw new InvalidOperationException("ResonanceFieldNeuron requires an EdgeAuthority to delegate to its single-writer mind grain.");
                var wire = DigitalBrain.Runtime.Orleans.Hosting.NeuronProxyHosting.CallAs<IBrainMindWire>(services, target, caller);
                return _resolvedHost = new BrainMindWireHost(wire, brain);
            }

            if (_coordinator is not null)
            {
                return _resolvedHost = _coordinator.HostFor(brain);
            }

            var proxyTarget = new DigitalBrain.NeuronId(brain, BrainMindNeuron.NeuronType, BrainMindNeuron.DefaultKey);
            return _resolvedHost = new BrainMindWireHost(Context.Get<IBrainMindWire>(proxyTarget), brain);
        }

        var detached = _coordinator ?? throw new InvalidOperationException("A detached ResonanceFieldNeuron requires a BrainResonanceCoordinator.");
        return _resolvedHost = new BrainResonanceCoordinatorMindHost(detached);
    }

    [On]
    public async Task On(AttachmentStored attachment)
    {
        ArgumentNullException.ThrowIfNull(attachment);
        if (string.IsNullOrWhiteSpace(attachment.FileName) && string.IsNullOrWhiteSpace(attachment.Sha256))
        {
            return;
        }

        try
        {
            var modality = attachment.MediaType switch
            {
                var m when m.StartsWith("image/", StringComparison.OrdinalIgnoreCase) => KnotModality.Image,
                var m when m.StartsWith("audio/", StringComparison.OrdinalIgnoreCase) => KnotModality.Audio,
                var m when m.StartsWith("video/", StringComparison.OrdinalIgnoreCase) => KnotModality.Video,
                _ => KnotModality.StructuralRef,
            };
            var sha = attachment.Sha256 ?? string.Empty;
            var primaryId = !string.IsNullOrWhiteSpace(attachment.FileName)
                ? $"ref:{attachment.FileName.Trim()}"
                : $"cas:{sha[..Math.Min(16, sha.Length)]}";
            var tied = ConceptTokenizer.ExtractStructuralTokens($"{attachment.FileName} {attachment.MediaType}")
                .Select(static t => $"knot:{t}")
                .ToArray();

            _ = await MindHost().ObserveKnotAsync(
                Id.Brain,
                new KnotObservation(
                    PrimaryKnotId: primaryId,
                    Modality: modality,
                    ContentCasSha256: attachment.Sha256,
                    EnvironmentAnchor: string.IsNullOrWhiteSpace(attachment.ConversationKey) ? "attachments" : attachment.ConversationKey,
                    TiedKnotIds: tied,
                    OutcomeScore: 1.0f,
                    Summary: $"Attachment '{attachment.FileName}' ({attachment.MediaType}) stored."),
                CancellationToken.None).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "Graph B reactive attachment observation skipped for '{FileName}'.", attachment.FileName);
        }
    }

    [On]
    public async Task On(SkillEvolved evolved)
    {
        ArgumentNullException.ThrowIfNull(evolved);
        if (string.IsNullOrWhiteSpace(evolved.SkillId) || Context.ClassOf("workspace.skill") is null)
        {
            return;
        }

        try
        {
            var skillKey = IScriptCursor.Name(evolved.SkillId.Trim());
            var snapshot = await Brain.Get<ISkill>(skillKey).Read().ConfigureAwait(true);
            _ = await MindHost().IngestReactiveSkillAsync(Id.Brain, snapshot).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "Graph B reactive skill ingestion skipped for evolved skill '{SkillId}'.", evolved.SkillId);
        }
    }

    [On]
    public async Task On(DevBoxWorkspaceMutated mutated)
    {
        ArgumentNullException.ThrowIfNull(mutated);
        if (string.IsNullOrWhiteSpace(mutated.Target))
        {
            return;
        }

        try
        {
            var target = mutated.Target.Trim().Replace('\\', '/');
            var tokens = ConceptTokenizer.ExtractStructuralTokens($"{mutated.Operation} {target}")
                .Select(static t => $"knot:{t}")
                .ToArray();
            var anchor = string.IsNullOrWhiteSpace(mutated.WorktreeId) ? $"devbox/{mutated.DevBoxKey}" : $"worktree/{mutated.WorktreeId}";

            if (mutated.ExitCode is int code and not 0)
            {
                var failTarget = string.Equals(mutated.Operation, "exec", StringComparison.OrdinalIgnoreCase)
                    ? $"cmd:{SanitizeKnotToken(target)}"
                    : $"ref:{target}";
                _ = await MindHost().InhibitKnotAsync(
                    Id.Brain,
                    new KnotInhibition(
                        TriggerKnotId: $"ctx:devbox_fail:{_clock.GetUtcNow().ToUnixTimeMilliseconds()}",
                        RetiredKnotIds: [failTarget],
                        Weight: -1.0f,
                        Reason: $"{mutated.Operation} failed with exit code {code}: {target}"),
                    CancellationToken.None).ConfigureAwait(true);
                return;
            }

            var primaryKnot = string.Equals(mutated.Operation, "exec", StringComparison.OrdinalIgnoreCase)
                ? $"zettel:verified-cmd-{SanitizeKnotToken(target)}"
                : $"ref:{target}";
            var modality = string.Equals(mutated.Operation, "exec", StringComparison.OrdinalIgnoreCase)
                ? KnotModality.StablePattern
                : KnotModality.StructuralRef;
            _ = await MindHost().ObserveKnotAsync(
                Id.Brain,
                new KnotObservation(
                    PrimaryKnotId: primaryKnot,
                    Modality: modality,
                    ContentCasSha256: null,
                    EnvironmentAnchor: anchor,
                    TiedKnotIds: tokens,
                    OutcomeScore: mutated.ExitCode == 0 ? 1.05f : 1.0f,
                    Summary: $"{mutated.Operation} succeeded on '{target}'."),
                CancellationToken.None).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "Graph B reactive DevBoxWorkspaceMutated feedback skipped for '{Target}'.", mutated.Target);
        }
    }

    [On]
    public async Task On(DevBoxGitChanged gitChanged)
    {
        ArgumentNullException.ThrowIfNull(gitChanged);
        if (string.IsNullOrWhiteSpace(gitChanged.CommitSha)
            || string.Equals(gitChanged.Operation, "prepare-worktree", StringComparison.OrdinalIgnoreCase)
            || string.Equals(gitChanged.Operation, "fork-worktree", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        try
        {
            var sha = gitChanged.CommitSha.Trim();
            var shortSha = sha[..Math.Min(12, sha.Length)];
            var branch = string.IsNullOrWhiteSpace(gitChanged.Branch) ? "HEAD" : gitChanged.Branch.Trim();
            var tied = ConceptTokenizer.ExtractStructuralTokens($"{gitChanged.Operation} {branch}")
                .Select(static t => $"knot:{t}")
                .Append($"cas:{shortSha}")
                .ToArray();
            _ = await MindHost().ObserveKnotAsync(
                Id.Brain,
                new KnotObservation(
                    PrimaryKnotId: $"zettel:git-{SanitizeKnotToken(branch)}-{shortSha}",
                    Modality: KnotModality.StablePattern,
                    ContentCasSha256: sha,
                    EnvironmentAnchor: string.IsNullOrWhiteSpace(gitChanged.WorktreeId) ? $"git/{branch}" : $"worktree/{gitChanged.WorktreeId}",
                    TiedKnotIds: tied,
                    OutcomeScore: 1.08f,
                    Summary: $"Verified {gitChanged.Operation} {shortSha} on branch '{branch}'."),
                CancellationToken.None).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "Graph B reactive DevBoxGitChanged feedback skipped for '{Operation}'.", gitChanged.Operation);
        }
    }

    [On]
    public async Task On(WorkEvent.CodeChanged codeChanged)
    {
        ArgumentNullException.ThrowIfNull(codeChanged);
        if (codeChanged.ChangedFiles is not { Length: > 0 })
        {
            return;
        }

        try
        {
            var refs = codeChanged.ChangedFiles
                .Where(static f => !string.IsNullOrWhiteSpace(f))
                .Select(static f => $"ref:{f.Trim().Replace('\\', '/')}")
                .Take(12)
                .ToArray();
            if (refs.Length == 0)
            {
                return;
            }

            var descTokens = ConceptTokenizer.ExtractStructuralTokens(codeChanged.Description)
                .Select(static t => $"knot:{t}")
                .Take(8);
            var shortSha = !string.IsNullOrWhiteSpace(codeChanged.CommitSha)
                ? codeChanged.CommitSha.Trim()[..Math.Min(12, codeChanged.CommitSha.Trim().Length)]
                : codeChanged.WorkId[..Math.Min(12, codeChanged.WorkId.Length)];
            _ = await MindHost().ObserveKnotAsync(
                Id.Brain,
                new KnotObservation(
                    PrimaryKnotId: $"zettel:commit-{shortSha}",
                    Modality: KnotModality.StablePattern,
                    ContentCasSha256: codeChanged.CommitSha,
                    EnvironmentAnchor: string.IsNullOrWhiteSpace(codeChanged.ConversationKey) ? "work/code-changed" : codeChanged.ConversationKey,
                    TiedKnotIds: [.. refs, .. descTokens],
                    OutcomeScore: 1.10f,
                    Summary: string.IsNullOrWhiteSpace(codeChanged.Description)
                        ? $"Code commit {shortSha} updated {refs.Length} file(s)."
                        : codeChanged.Description.Trim()),
                CancellationToken.None).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "Graph B reactive WorkEvent.CodeChanged feedback skipped for '{WorkId}'.", codeChanged.WorkId);
        }
    }

    [On]
    public async Task On(TurnSettled settled)
    {
        ArgumentNullException.ThrowIfNull(settled);
        if (string.IsNullOrWhiteSpace(settled.UserText))
        {
            return;
        }

        try
        {
            await MindHost().EnsureHydratedAsync(Id.Brain, CancellationToken.None).ConfigureAwait(true);

            // Single-tool precedent reinforcement in Graph B (folding IVennSystemOne tool centroids into ResonanceArena)
            if (!string.IsNullOrWhiteSpace(settled.SingleTool))
            {
                var toolName = settled.SingleTool.Trim();
                var toolKnot = $"tool:{toolName}";
                var intentTokens = ConceptTokenizer.ExtractStructuralTokens(settled.UserText)
                    .Take(10)
                    .Select(static t => $"knot:{t}")
                    .ToArray();
                _ = await MindHost().ObserveKnotAsync(
                    Id.Brain,
                    new KnotObservation(
                        PrimaryKnotId: toolKnot,
                        Modality: KnotModality.ToolBinding,
                        ContentCasSha256: null,
                        EnvironmentAnchor: toolName,
                        TiedKnotIds: intentTokens,
                        OutcomeScore: 1.0f,
                        Summary: $"Single tool precedent: {toolName}"),
                    CancellationToken.None).ConfigureAwait(true);
            }

            ScheduleIdleSleepConsolidation();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "Graph B reactive TurnSettled handling skipped for '{RunId}'.", settled.RunId);
        }
    }

    private void ScheduleIdleSleepConsolidation()
    {
        Interlocked.Exchange(ref _sleepConsolidationPending, 1);
        if (_idleSleepTimer is null)
        {
            _idleSleepTimer = _clock.CreateTimer(
                static state => ((ResonanceFieldNeuron)state!).OnIdleSleepTimerFired(),
                this,
                IdleSleepConsolidationDelay,
                Timeout.InfiniteTimeSpan);
        }
        else
        {
            _idleSleepTimer.Change(IdleSleepConsolidationDelay, Timeout.InfiniteTimeSpan);
        }
    }

    private void DeferIdleSleepConsolidationForLiveTurn()
    {
        if (Volatile.Read(ref _sleepConsolidationPending) != 0)
        {
            _idleSleepTimer?.Change(IdleSleepConsolidationDelay, Timeout.InfiniteTimeSpan);
        }
    }

    private void OnIdleSleepTimerFired()
    {
        if (Interlocked.Exchange(ref _sleepConsolidationPending, 0) == 0)
        {
            return;
        }

        if (Interlocked.CompareExchange(ref _sleepConsolidationRunning, 1, 0) != 0)
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                var arena = await MindHost().ArenaFor(Id.Brain);
                if (arena.PendingDeltaEdgeCount >= 24)
                {
                    _ = await MindHost().RunSleepConsolidationAsync(Id.Brain, ct: CancellationToken.None);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogDebug(ex, "Background idle sleep consolidation skipped for brain '{Brain}'.", Id.Brain.Value);
            }
            finally
            {
                Interlocked.Exchange(ref _sleepConsolidationRunning, 0);
            }
        });
    }

    private static string SanitizeKnotToken(string raw)
    {
        var chars = raw.ToLowerInvariant()
            .Select(static c => char.IsAsciiLetterOrDigit(c) ? c : '-')
            .ToArray();
        var clean = string.Join('-', new string(chars).Split('-', StringSplitOptions.RemoveEmptyEntries));
        if (clean.Length == 0) { return "op"; }
        return clean.Length <= 36 ? clean : clean[..36].TrimEnd('-');
    }

    [ReadOnlyCall]
    [Interleaves]
    public async Task<ResonanceFieldGateOutcome> EvaluateTurn(
        string utterance,
        string modality = "chat",
        string anchor = "conversations/main",
        CancellationToken ct = default)
    {
        RequireTrustedBrainCaller();
        if (string.IsNullOrWhiteSpace(utterance))
        {
            return new ResonanceFieldGateOutcome();
        }

        var nowMs = _clock.GetUtcNow().ToUnixTimeMilliseconds();
        var ctxRay = new ContextKnot($"ctx:field:{nowMs}", nowMs, modality, anchor);
        float[][] vecs = [HybridMemoryEmbedder.LocalDeterministicEmbed(utterance)];

        var decision = await MindHost().TryResolveSystemOneTurnAsync(Id.Brain, utterance, vecs, ctxRay, ct: ct).ConfigureAwait(true);
        return new ResonanceFieldGateOutcome(
            decision.HitFastPath,
            decision.WinningRuleId,
            decision.GroundedReplyText,
            [.. decision.PlannedCalls.Select(static c => new ResonancePlannedTool(c.ToolOrContractName, c.ArgumentsJson))],
            decision.ResonantTopologyBlock,
            decision.PreferredToolHints,
            decision.ElapsedMilliseconds);
    }

    [ReadOnlyCall]
    [Interleaves]
    public async Task<ExpertiseTurnPack> PrepareTurn(
        string utterance,
        string conversationKey = "conversations/main",
        string modality = "chat",
        string[]? extraCasSeeds = null,
        CancellationToken ct = default)
    {
        RequireTrustedBrainCaller();
        if (string.IsNullOrWhiteSpace(utterance))
        {
            return new ExpertiseTurnPack();
        }

        DeferIdleSleepConsolidationForLiveTurn();

        using var budgetCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budgetCts.CancelAfter(PrepareTurnBudget);
        var budgetCt = budgetCts.Token;

        var nowMs = _clock.GetUtcNow().ToUnixTimeMilliseconds();
        var ctxRay = new ContextKnot($"ctx:prep:{nowMs}", nowMs, modality, conversationKey);
        var seedTuples = extraCasSeeds is { Length: > 0 }
            ? extraCasSeeds.Where(static s => !string.IsNullOrWhiteSpace(s)).Select(static s => (s.Trim(), 0.95f)).ToList()
            : null;

        var resolved = await ResonanceTurnPipeline.ResolveSystemOneAsync(
            MindHost(),
            Id.Brain,
            utterance,
            ctxRay,
            seedTuples,
            services?.GetService<IMemoryEmbedder>(),
            services?.GetService<IBrainVectorStore>(),
            budgetCt).ConfigureAwait(true);
        var decision = resolved.Decision;

        if (decision.HitFastPath)
        {
            var plannedNames = decision.PlannedCalls
                .Select(static c => c.ToolOrContractName)
                .Where(static n => !string.IsNullOrWhiteSpace(n))
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            var s1Tools = resolved.PreferredTools.Length > 0 ? resolved.PreferredTools : plannedNames;
            return new ExpertiseTurnPack(
                HitSystemOne: true,
                WinningRuleId: decision.WinningRuleId,
                GroundedReplyText: decision.GroundedReplyText,
                PlannedCalls: [.. decision.PlannedCalls.Select(static c => new ResonancePlannedTool(c.ToolOrContractName, c.ArgumentsJson))],
                ExpertiseInstructionsBlock: null,
                PreferredTools: s1Tools,
                ElapsedMilliseconds: decision.ElapsedMilliseconds);
        }

        return new ExpertiseTurnPack(
            HitSystemOne: false,
            WinningRuleId: decision.WinningRuleId,
            GroundedReplyText: null,
            PlannedCalls: [],
            ExpertiseInstructionsBlock: resolved.InstructionsBlock,
            PreferredTools: resolved.PreferredTools,
            ElapsedMilliseconds: decision.ElapsedMilliseconds);
    }

    [Interleaves]
    public async Task RecordEpisode(
        string runId,
        string utterance,
        string replyText,
        ResonanceEpisodeToolCall[] toolCalls,
        string modality = "chat",
        string conversationKey = "conversations/main",
        CancellationToken ct = default)
    {
        RequireTrustedBrainCaller();
        if (string.IsNullOrWhiteSpace(utterance))
        {
            return;
        }

        var memoryEmbedder = services?.GetService<IMemoryEmbedder>();
        var epVec = memoryEmbedder is not null
            ? await memoryEmbedder.EmbedAsync(utterance, ct).ConfigureAwait(true)
            : HybridMemoryEmbedder.LocalDeterministicEmbed(utterance);

        var traces = (toolCalls ?? [])
            .Select(static t => (t.ToolName, t.ArgumentsJson, t.ResultJson))
            .ToArray();

        await MindHost().RecordSystemTwoEpisodeAsync(
            Id.Brain,
            runId,
            utterance,
            replyText,
            traces,
            epVec,
            modality,
            conversationKey,
            ct).ConfigureAwait(true);
    }

    [Interleaves]
    public async Task<GiProjectXRayOutcome> StartProjectXRay(
        string rootPath,
        string? projectGoal = null,
        int maxFiles = 512,
        bool queueTeacherDistillation = true,
        CancellationToken ct = default)
    {
        RequireTrustedBrainCaller();
        ArgumentException.ThrowIfNullOrWhiteSpace(rootPath);

        var hasWork = Context.ClassOf("ai.work") is not null;
        var workId = $"xray-{Guid.NewGuid():N}";
        IWork? workProxy = null;
        if (hasWork)
        {
            workProxy = Brain.Get<IWork>(IWork.DefaultKey);
            var folderName = Path.GetFileName(rootPath.TrimEnd('\\', '/'));
            var snap = await workProxy.Begin(
                "ai.resonance",
                $"xray:{rootPath.GetHashCode():x8}:{_clock.GetUtcNow().ToUnixTimeSeconds()}",
                $"Project X-Ray: {folderName}",
                Math.Clamp(maxFiles, 16, 1024),
                "system/resonance",
                ct).ConfigureAwait(true);
            workId = snap.WorkId;
        }

        var outcome = await MindHost().StartProjectXRayAsync(Id.Brain, rootPath, projectGoal, workId).ConfigureAwait(true);

        if (queueTeacherDistillation)
        {
            var teacher = await ResolveTeacherClientAsync(ct).ConfigureAwait(true);
            var home = services?.GetService<SovereignHome>();
            ProjectXRayPipeline.LaunchBackgroundDeepDistillation(
                MindHost(),
                Id.Brain,
                rootPath,
                projectGoal,
                maxFiles,
                teacher,
                home,
                workProxy,
                hasWork ? workId : null,
                _logger);
            return outcome with { BackgroundDistillationQueued = true };
        }

        if (workProxy is not null)
        {
            await workProxy.Complete(workId, ct).ConfigureAwait(true);
        }

        return outcome;
    }

    [ReadOnlyCall]
    [Interleaves]
    public async Task<GiExportedExpertisePack> ExportExperienceExpertise(
        string? domainPrefix = null,
        float minQualityScore = 1.0f,
        CancellationToken ct = default)
    {
        RequireTrustedBrainCaller();
        await MindHost().EnsureHydratedAsync(Id.Brain, ct).ConfigureAwait(true);
        return await ProjectXRayPipeline.ExportSanitizedExpertiseAsync(MindHost(), Id.Brain, domainPrefix, minQualityScore, _clock).ConfigureAwait(true);
    }

    [Interleaves]
    public async Task<int> ImportExperienceExpertise(
        GiExportedExpertisePack pack,
        string? experienceAnchor = null,
        CancellationToken ct = default)
    {
        RequireTrustedBrainCaller();
        ArgumentNullException.ThrowIfNull(pack);
        await MindHost().EnsureHydratedAsync(Id.Brain, ct).ConfigureAwait(true);

        var imported = 0;
        var anchorOverride = string.IsNullOrWhiteSpace(experienceAnchor) ? null : experienceAnchor.Trim();

        foreach (var z in pack.Zettels ?? [])
        {
            if (string.IsNullOrWhiteSpace(z.KnotId) || string.IsNullOrWhiteSpace(z.Summary))
            {
                continue;
            }

            _ = await MindHost().ObserveKnotAsync(
                Id.Brain,
                new KnotObservation(
                    PrimaryKnotId: z.KnotId,
                    Modality: z.Modality,
                    ContentCasSha256: null,
                    EnvironmentAnchor: anchorOverride ?? z.EnvironmentAnchor,
                    TiedKnotIds: z.TiedKnotIds ?? [],
                    OutcomeScore: Math.Clamp(z.QualityScore, 0.8f, 1.3f),
                    Summary: z.Summary),
                ct).ConfigureAwait(true);
            imported++;
        }

        if (pack.Rules is { Length: > 0 })
        {
            var portableRules = pack.Rules
                .Select(static r => new PortableRuleDescriptor(
                    new RuleExpression(
                        r.RuleId,
                        r.CSharpExpressionSource,
                        Seed: r.SupportCount,
                        ContextBindings: (r.ContextBindings ?? []).ToDictionary(static b => b.Key, static b => b.Value, StringComparer.Ordinal),
                        Score: r.SupportCount,
                        HierarchyLevel: r.HierarchyLevel,
                        VerificationScore: r.VerificationScore),
                    r.KnotAnchors ?? []))
                .ToArray();
            var bundle = new PromotedSkillMeshBundle(pack.SourceTag, pack.ExportedAtUnixMs, portableRules);
            imported += await MindHost().ImportPromotedSkillBundleAsync(Id.Brain, bundle, ct).ConfigureAwait(true);
        }

        return imported;
    }

    [Interleaves]
    public async Task<GiSourceIngestionOutcome> IngestSource(
        string rootPath,
        string? focusTopic = null,
        int maxFiles = 256,
        bool useTeacherModel = true,
        CancellationToken ct = default)
    {
        RequireTrustedBrainCaller();
        var hasWork = Context.ClassOf("ai.work") is not null;
        string? workId = null;
        if (hasWork)
        {
            var work = Brain.Get<IWork>();
            var snap = await work.Begin(
                "ai.resonance",
                $"ingest:{rootPath.GetHashCode():x8}",
                $"Ingest {Path.GetFileName(rootPath.TrimEnd('\\', '/'))}",
                Math.Clamp(maxFiles, 1, 4096),
                "system/resonance",
                ct).ConfigureAwait(true);
            workId = snap.WorkId;
        }

        try
        {
            var teacher = useTeacherModel ? await ResolveTeacherClientAsync(ct).ConfigureAwait(true) : null;
            var home = services?.GetService<SovereignHome>();
            var outcome = await MindHost().IngestSourceAsync(
                Id.Brain,
                rootPath,
                focusTopic,
                maxFiles,
                teacher,
                home,
                onProgress: workId is null
                    ? null
                    : async done => await Brain.Get<IWork>().Advance(workId, done, done, ct).ConfigureAwait(true),
                ct: ct).ConfigureAwait(true);

            if (workId is not null)
            {
                await Brain.Get<IWork>().Complete(workId, ct).ConfigureAwait(true);
            }

            return outcome with { WorkId = workId };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (workId is not null)
            {
                await Brain.Get<IWork>().Fail(workId, ex.Message, CancellationToken.None).ConfigureAwait(true);
            }

            throw;
        }
    }

    [Interleaves]
    public async Task<GiReadinessSnapshot> Consolidate(int minClusterEpisodes = 2, CancellationToken ct = default)
    {
        RequireTrustedBrainCaller();
        await MindHost().EnsureHydratedAsync(Id.Brain, ct).ConfigureAwait(true);
        _ = await SyncMountedSkillsCoreAsync(ct).ConfigureAwait(true);
        _ = await MindHost().RunSleepConsolidationAsync(Id.Brain, Math.Max(2, minClusterEpisodes), ct: ct).ConfigureAwait(true);
        return await BuildSnapshotAsync().ConfigureAwait(true);
    }

    [ReadOnlyCall]
    [Interleaves]
    public async Task<GiReadinessSnapshot> Snapshot(CancellationToken ct = default)
    {
        RequireTrustedBrainCaller();
        await MindHost().EnsureHydratedAsync(Id.Brain, ct).ConfigureAwait(true);
        return await BuildSnapshotAsync().ConfigureAwait(true);
    }

    [Interleaves]
    public async Task<int> SyncMountedSkills(CancellationToken ct = default)
    {
        RequireTrustedBrainCaller();
        await MindHost().EnsureHydratedAsync(Id.Brain, ct).ConfigureAwait(true);
        return await SyncMountedSkillsCoreAsync(ct).ConfigureAwait(true);
    }

    [Interleaves]
    public async Task<ResonanceSkillSynthesisOutcome> SynthesizeAndMountReactiveSkill(
        string skillId,
        string goalSpecification,
        CancellationToken ct = default)
    {
        RequirePrivilegedBrainCaller();
        var incomingCaller = Context.Caller;
        var normalizedId = ReactiveSkillGraphBridge.NormalizeSkillId(skillId);
        if (string.IsNullOrWhiteSpace(goalSpecification))
        {
            return new ResonanceSkillSynthesisOutcome(normalizedId, false, false, false, false, 0, null, "Goal specification cannot be empty.", []);
        }

        if (Context.ClassOf("workspace.skill") is null)
        {
            return new ResonanceSkillSynthesisOutcome(normalizedId, false, false, false, false, 0, null, "workspace.skill is not registered in this brain.", []);
        }

        var teacher = await ResolveTeacherClientAsync(ct).ConfigureAwait(true);
        if (teacher is null)
        {
            return new ResonanceSkillSynthesisOutcome(normalizedId, false, false, false, false, 0, null, "No Teacher IChatClient configured for C# skill synthesis.", []);
        }

        string? lastFailure = null;
        for (var attempt = 1; attempt <= 2; attempt++)
        {
            var prompt = BuildReactiveSkillSynthesisPrompt(normalizedId, goalSpecification, lastFailure);
            ChatResponse resp;
            try
            {
                resp = await teacher.GetResponseAsync([new ChatMessage(ChatRole.User, prompt)], cancellationToken: ct).ConfigureAwait(true);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return new ResonanceSkillSynthesisOutcome(normalizedId, false, false, false, false, 0, null, $"Teacher LLM failed: {ex.Message}", [ex.Message]);
            }

            if (!TryParseSkillDraft(resp.Text, normalizedId, out var title, out var summary, out var csharp, out var feature))
            {
                lastFailure = "Response was not valid JSON with { title, summary, csharpSource, featureText }.";
                continue;
            }

            var skillKey = IScriptCursor.Name(normalizedId);
            SkillEvolutionOutcome outcome;
            var outerProxies = incomingCaller?.Actor is Actor.Person ? services?.GetService<INeuronProxies>() : null;
            if (outerProxies is not null && edge is not null && incomingCaller is not null)
            {
                using (edge.Enter(incomingCaller))
                {
                    outcome = await outerProxies.Get<ISkill>(new NeuronId(Id.Brain, "workspace.skill", skillKey)).Evolve(
                        new SkillEvolutionRequest(csharp, feature, title, summary, AutoMountWhenVerified: true),
                        ct).ConfigureAwait(true);
                }
            }
            else
            {
                outcome = await Brain.Get<ISkill>(skillKey).Evolve(
                    new SkillEvolutionRequest(csharp, feature, title, summary, AutoMountWhenVerified: true),
                    ct).ConfigureAwait(true);
            }

            if (outcome.Compiled && outcome.Verified)
            {
                var snap = await Brain.Get<ISkill>(skillKey).Read(ct).ConfigureAwait(true);
                if (!outcome.Mounted && snap.PendingRevision is { } pending)
                {
                    snap = snap with
                    {
                        Title = pending.Title,
                        Summary = pending.Summary,
                        CSharpSource = pending.CSharpSource,
                        FeatureText = pending.FeatureText,
                        Sha256 = pending.Sha256,
                        SubscribedSignals = pending.SubscribedSignals,
                        ScopedContracts = pending.ScopedContracts,
                        LastVerification = pending.Verification,
                    };
                }
                var zettel = await MindHost().IngestReactiveSkillAsync(Id.Brain, snap, ct).ConfigureAwait(true);
                return new ResonanceSkillSynthesisOutcome(
                    normalizedId,
                    Synthesized: true,
                    Compiled: outcome.Compiled,
                    Verified: outcome.Verified,
                    Mounted: outcome.Mounted,
                    Version: outcome.Version,
                    KnotId: zettel.KnotId,
                    Summary: outcome.Verification?.Summary ?? $"Verified and registered {normalizedId} v{outcome.Version}.",
                    Diagnostics: outcome.Diagnostics);
            }

            lastFailure = string.Join("; ", outcome.Diagnostics);
            if (attempt == 2)
            {
                return new ResonanceSkillSynthesisOutcome(
                    normalizedId,
                    Synthesized: true,
                    Compiled: outcome.Compiled,
                    Verified: outcome.Verified,
                    Mounted: outcome.Mounted,
                    Version: outcome.Version,
                    KnotId: null,
                    Summary: $"Failed verification after 2 attempts: {lastFailure}",
                    Diagnostics: outcome.Diagnostics);
            }
        }

        return new ResonanceSkillSynthesisOutcome(normalizedId, false, false, false, false, 0, null, lastFailure ?? "Synthesis did not produce valid C# skill JSON.", [lastFailure ?? "Invalid JSON"]);
    }

    [Interleaves]
    public async Task<string> Observe(KnotObservation observation, CancellationToken ct = default)
    {
        RequireTrustedBrainCaller();
        ArgumentNullException.ThrowIfNull(observation);
        return await MindHost().ObserveKnotAsync(Id.Brain, observation, ct).ConfigureAwait(true);
    }

    [Interleaves]
    public async Task<int> Inhibit(KnotInhibition inhibition, CancellationToken ct = default)
    {
        RequireTrustedBrainCaller();
        ArgumentNullException.ThrowIfNull(inhibition);
        return await MindHost().InhibitKnotAsync(Id.Brain, inhibition, ct).ConfigureAwait(true);
    }

    private async Task<IChatClient?> ResolveTeacherClientAsync(CancellationToken ct)
    {
        if (services?.GetService<ModelCatalog>() is { } catalog)
        {
            try
            {
                var role = await catalog.ResolveRoleClientAsync(Id.Brain, ModelRole.Fast, requiresTools: false, invokesTools: false, ct: ct).ConfigureAwait(true);
                return role.Client;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogDebug(ex, "ModelCatalog Fast teacher unavailable in ResonanceFieldNeuron; falling back to IChatClient.");
            }
        }

        return services?.GetService<IChatClient>();
    }

    private static string BuildReactiveSkillSynthesisPrompt(string skillId, string goalSpecification, string? previousFailure)
    {
        var repairHint = string.IsNullOrWhiteSpace(previousFailure)
            ? string.Empty
            : $"\nPREVIOUS ATTEMPT FAILED COMPILATION/BDD VERIFICATION — FIX THIS EXACT ERROR:\n{previousFailure}\n";

        return $$"""
            You are synthesizing a live IntoChat OS Reactive C# Behavior Skill (`{{skillId}}`) with a paired Gherkin `.feature` BDD specification.
            Goal specification: {{goalSpecification}}{{repairHint}}

            RULES FOR C# BEHAVIOR SCRIPTS (`csharpSource`):
            1. Top-level C# script running with ambient `Brain` (`IBrain`) and `CancellationToken ct`.
            2. Allowed namespaces/contracts:
               - `using IntoChat.OS.Modules.AI.Memory;` (`Brain.Get<IMemory>()`, `Brain.Get<IWork>()`)
               - `using IntoChat.OS.Modules.Flutter.Conversations;` (`Brain.Get<IConversation>("conversations/main")`, `Brain.On<UserMessagePosted>(ct: ct)`)
               - `using IntoChat.OS.Modules.Microsoft.GitHub; using IntoChat.OS.Modules.Microsoft.GitHub.Signals; using IntoChat.OS.Modules.Microsoft.Roslyn;`
            3. Subscribe to reactive signal streams using NAMED `ct: ct` (`await foreach (var ev in Brain.On<SignalType>(ct: ct))` — NEVER positional `(ct)`, because the first optional parameter is `object? source = null`!) or object-scoped `Brain.On<GitHubPrOpened, GitHubPrSynchronized>(repo, ct)`.
            4. Never use `System.IO.File`, `HttpClient`, `Process`, or `Environment.Exit`.

            RULES FOR GHERKIN `.feature` (`featureText`) — ONLY USE THESE BUILT-IN STEP DEFINITIONS:
            - `Given a clean DigitalBrain TestOS`
            - `When user posts "<message>" in conversation "main"`
            - `Then script is valid`
            - `And script subscribes to "<CSharpSignalTypeName>"` (IMPORTANT: pass the C# signal record type name used in `Brain.On<T>`, e.g. `"UserMessagePosted"`, `"GitHubPrOpened"`)
            - `And memory contains fact "<substring>"` / `And memory contains episode "<substring>"`
            - OR for GitHub PR skills:
              `Given GitHub pull request "intochat/intochat#10" exists titled "<title>" with file "Sample.cs" containing "<valid C# code>"`
              `When GitHub pull request "intochat/intochat#10" is opened with event "evt-10"`
              `Then GitHub pull request "intochat/intochat#10" has review verdict "Approve" containing "<substring>"`

            Respond ONLY with a single raw JSON object (no markdown fences):
            {
              "title": "Concise Skill Title",
              "summary": "One sentence summary of what this reactive skill does",
              "csharpSource": "...",
              "featureText": "Feature: ...\n  Scenario: ...\n    Given ...\n    Then ..."
            }
            """;
    }

    private static bool TryParseSkillDraft(
        string? raw,
        string fallbackId,
        out string title,
        out string summary,
        out string csharpSource,
        out string featureText)
    {
        title = fallbackId;
        summary = string.Empty;
        csharpSource = string.Empty;
        featureText = string.Empty;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var trimmed = raw.Trim();
        var start = trimmed.IndexOf('{');
        var end = trimmed.LastIndexOf('}');
        if (start < 0 || end <= start)
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(trimmed[start..(end + 1)]);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            title = root.TryGetProperty("title", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() ?? fallbackId : fallbackId;
            summary = root.TryGetProperty("summary", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString() ?? "" : "";
            csharpSource = root.TryGetProperty("csharpSource", out var cs) && cs.ValueKind == JsonValueKind.String ? cs.GetString() ?? "" : "";
            featureText = root.TryGetProperty("featureText", out var ft) && ft.ValueKind == JsonValueKind.String ? ft.GetString() ?? "" : "";
            return !string.IsNullOrWhiteSpace(csharpSource) && !string.IsNullOrWhiteSpace(featureText);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private async Task<int> SyncMountedSkillsCoreAsync(CancellationToken ct)
    {
        if (Context.ClassOf("behavior.host") is null)
        {
            return 0;
        }

        var synced = 0;
        var hasSkillRegistry = Context.ClassOf("workspace.skill") is not null;
        BehaviorScriptManifest[] mounted;
        try
        {
            mounted = await Brain.Get<IBehaviorHost>(IBehaviorHost.DefaultKey).ListMounted(ct).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "ListMounted unavailable during ResonanceFieldNeuron.SyncMountedSkills.");
            return 0;
        }

        foreach (var manifest in mounted)
        {
            SkillSnapshot snapshot;
            if (hasSkillRegistry)
            {
                try
                {
                    var key = IScriptCursor.Name(manifest.ScriptId);
                    var read = await Brain.Get<ISkill>(key).Read(ct).ConfigureAwait(true);
                    snapshot = string.IsNullOrWhiteSpace(read.CSharpSource) && !string.IsNullOrWhiteSpace(manifest.CSharpSource)
                        ? read with { CSharpSource = manifest.CSharpSource }
                        : read;
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    _logger.LogDebug(ex, "ISkill.Read fallback to manifest for '{ScriptId}'.", manifest.ScriptId);
                    snapshot = ReactiveSkillGraphBridge.ProjectManifestFallback(manifest);
                }
            }
            else
            {
                snapshot = ReactiveSkillGraphBridge.ProjectManifestFallback(manifest);
            }

            _ = await MindHost().IngestReactiveSkillAsync(Id.Brain, snapshot, ct).ConfigureAwait(true);
            synced++;
        }

        return synced;
    }

    private async Task<GiReadinessSnapshot> BuildSnapshotAsync()
    {
        var sc = await MindHost().GetReadinessScorecard(Id.Brain).ConfigureAwait(true);
        var zettels = await MindHost().GetRegisteredZettels(Id.Brain).ConfigureAwait(true);
        var arena = await MindHost().ArenaFor(Id.Brain).ConfigureAwait(true);
        var ruleIds = arena.Rules.Keys.OrderBy(static k => k, StringComparer.Ordinal).ToArray();
        return new GiReadinessSnapshot(
            sc.BrainId,
            sc.KnotCount,
            sc.EdgeCount,
            sc.ConsolidatedPatternCount,
            sc.PromotedRuleCount,
            sc.RejectedPoisonedRuleCount,
            zettels.Count,
            sc.System1FastPathHits,
            sc.System2TeacherEscalations,
            sc.System1OffloadPercent,
            sc.LastFastPathLatencyMs,
            sc.HeadMerkleCommitCid,
            ruleIds,
            [.. zettels.Select(static z => z.KnotId).OrderBy(static k => k, StringComparer.Ordinal)]);
    }

    private void RequireTrustedBrainCaller()
    {
        var caller = RequireSameBrain();
        if (caller.Actor is Actor.Person or Actor.Kernel or Actor.Module or Actor.Agent or Actor.App)
        {
            return;
        }

        throw new UnauthorizedAccessException($"ResonanceFieldNeuron refuses untrusted caller '{caller.Actor.GetType().Name}'.");
    }

    /// <summary>
    /// Stricter gate for skill-synthesis / registry-mutating calls: same-brain consented reactive
    /// C# skills (<see cref="Actor.App"/>) may evaluate turns (<see cref="EvaluateTurn"/>) and record
    /// universal observations (<see cref="Observe"/>), but only first-class principals
    /// (Person/Kernel/Module/Agent) may synthesize and mount new reactive skills.
    /// </summary>
    private void RequirePrivilegedBrainCaller()
    {
        var caller = RequireSameBrain();
        if (caller.Actor is Actor.Person or Actor.Kernel or Actor.Module or Actor.Agent)
        {
            return;
        }

        throw new UnauthorizedAccessException($"ResonanceFieldNeuron refuses non-privileged caller '{caller.Actor.GetType().Name}' for reactive skill synthesis.");
    }
}
