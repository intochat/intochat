using IntoChat.OS.Graph;
using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Modules.AI.Agents.Signals;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Resonance.Domain;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Behaviors;
using IntoChat.OS.Neurons;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Resonance.Application;

internal static partial class ResonanceFieldUpdater
{
    public static async Task HandleSkillEvolvedAsync(IBrainMindHost mindHost, IBrain brain, INeuronContext context, BrainId brainId, SkillEvolved evolved, ILogger logger)
    {
        if (string.IsNullOrWhiteSpace(evolved.SkillId) || context.ClassOf("workspace.skill") is null) { return; }
        try
        {
            var snapshot = await brain.Get<ISkill>(IScriptCursor.Name(evolved.SkillId.Trim())).Read().ConfigureAwait(false);
            _ = await mindHost.IngestReactiveSkillAsync(brainId, snapshot).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            SkillIngestionSkipped(logger, ex, evolved.SkillId);
        }
    }

    public static async Task<bool> HandleTurnSettledAsync(IBrainMindHost mindHost, BrainId brainId, TurnSettled settled, ILogger logger)
    {
        if (string.IsNullOrWhiteSpace(settled.UserText)) { return false; }
        try
        {
            await mindHost.EnsureHydratedAsync(brainId, CancellationToken.None).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(settled.SingleTool))
            {
                var toolName = settled.SingleTool.Trim();
                var intentTokens = ConceptTokenizer.ExtractStructuralTokens(settled.UserText).Take(10).Select(static t => $"knot:{t}").ToArray();
                _ = await mindHost.ObserveKnotAsync(brainId, new KnotObservation($"tool:{toolName}", KnotModality.ToolBinding, null, toolName, intentTokens, OutcomeScore: 1.0f, Summary: $"Single tool precedent: {toolName}"), CancellationToken.None).ConfigureAwait(false);
            }

            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            TurnSettledSkipped(logger, ex, settled.RunId);
            return false;
        }
    }

    public static async Task<GiProjectXRayOutcome> StartProjectXRayAsync(
        IBrainMindHost mindHost, IBrain brain, INeuronContext context, BrainId brainId, IServiceProvider? services, TimeProvider clock, ILogger logger,
        string rootPath, string? projectGoal, int maxFiles, bool queueTeacherDistillation, CancellationToken ct)
    {
        var hasOrchestrator = context.ClassOf("ai.orchestrator") is not null;
        var workId = $"xray-{Guid.NewGuid():N}";
        IOrchestrator? runProxy = null;
        if (hasOrchestrator)
        {
            var title = $"Project X-Ray: {Path.GetFileName(rootPath.TrimEnd('\\', '/'))}";
            var started = await brain.Get<IOrchestrator>().Start(
                "ai.resonance", $"xray:{rootPath.GetHashCode():x8}:{clock.GetUtcNow().ToUnixTimeSeconds()}",
                title, "system/resonance",
                [new OrchestrationTaskSpec(IOrchestrator.MainTaskId, title, TotalSteps: Math.Clamp(maxFiles, 16, 1024))], ct: ct).ConfigureAwait(false);
            workId = started.Id;
            runProxy = brain.Get<IOrchestrator>(workId);
        }

        var outcome = await mindHost.StartProjectXRayAsync(brainId, rootPath, projectGoal, workId).ConfigureAwait(false);
        if (queueTeacherDistillation)
        {
            var teacher = await ResonanceQueryService.ResolveTeacherClientAsync(services, brainId, logger, ct).ConfigureAwait(false);
            ProjectXRayPipeline.LaunchBackgroundDeepDistillation(mindHost, brainId, rootPath, projectGoal, maxFiles, teacher, services?.GetService<SovereignHome>(), runProxy, hasOrchestrator ? workId : null, logger);
            return outcome with { BackgroundDistillationQueued = true };
        }

        if (runProxy is not null) { _ = await runProxy.UpdateTask(new OrchestrationTaskPatch(IOrchestrator.MainTaskId, TaskPhase.Completed), ct).ConfigureAwait(false); }
        return outcome;
    }

    public static async Task<GiSourceIngestionOutcome> IngestSourceAsync(
        IBrainMindHost mindHost, IBrain brain, INeuronContext context, BrainId brainId, IServiceProvider? services, ILogger logger,
        string rootPath, string? focusTopic, int maxFiles, bool useTeacherModel, CancellationToken ct)
    {
        string? workId = null;
        IOrchestrator? runProxy = null;
        if (context.ClassOf("ai.orchestrator") is not null)
        {
            var title = $"Ingest {Path.GetFileName(rootPath.TrimEnd('\\', '/'))}";
            workId = (await brain.Get<IOrchestrator>().Start(
                "ai.resonance", $"ingest:{rootPath.GetHashCode():x8}", title, "system/resonance",
                [new OrchestrationTaskSpec(IOrchestrator.MainTaskId, title, TotalSteps: Math.Clamp(maxFiles, 1, 4096))], ct: ct).ConfigureAwait(false)).Id;
            runProxy = brain.Get<IOrchestrator>(workId);
        }

        try
        {
            var teacher = useTeacherModel ? await ResonanceQueryService.ResolveTeacherClientAsync(services, brainId, logger, ct).ConfigureAwait(false) : null;
            var outcome = await mindHost.IngestSourceAsync(brainId, rootPath, focusTopic, maxFiles, teacher, services?.GetService<SovereignHome>(),
                onProgress: runProxy is null ? null : async done => _ = await runProxy.UpdateTask(new OrchestrationTaskPatch(IOrchestrator.MainTaskId, TaskPhase.Running, DoneSteps: done), ct).ConfigureAwait(false), ct: ct).ConfigureAwait(false);
            if (runProxy is not null) { _ = await runProxy.UpdateTask(new OrchestrationTaskPatch(IOrchestrator.MainTaskId, TaskPhase.Completed), ct).ConfigureAwait(false); }
            return outcome with { WorkId = workId };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (runProxy is not null) { _ = await runProxy.UpdateTask(new OrchestrationTaskPatch(IOrchestrator.MainTaskId, TaskPhase.Failed, Error: ex.Message), CancellationToken.None).ConfigureAwait(false); }
            throw;
        }
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Graph B reactive skill ingestion skipped for evolved skill '{SkillId}'.")]
    private static partial void SkillIngestionSkipped(ILogger logger, Exception ex, string skillId);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Graph B reactive TurnSettled handling skipped for '{RunId}'.")]
    private static partial void TurnSettledSkipped(ILogger logger, Exception ex, string runId);
}
