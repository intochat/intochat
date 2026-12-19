using DigitalBrain;
using DigitalBrain.Graph;
using DigitalBrain.Neurons;
using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Modules.AI.Agents.Signals;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Resonance.Domain;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Behaviors;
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
        var hasWork = context.ClassOf("ai.work") is not null;
        var workId = $"xray-{Guid.NewGuid():N}";
        IWork? workProxy = null;
        if (hasWork)
        {
            workProxy = brain.Get<IWork>(IWork.DefaultKey);
            workId = (await workProxy.Begin("ai.resonance", $"xray:{rootPath.GetHashCode():x8}:{clock.GetUtcNow().ToUnixTimeSeconds()}", $"Project X-Ray: {Path.GetFileName(rootPath.TrimEnd('\\', '/'))}", Math.Clamp(maxFiles, 16, 1024), "system/resonance", ct).ConfigureAwait(false)).WorkId;
        }

        var outcome = await mindHost.StartProjectXRayAsync(brainId, rootPath, projectGoal, workId).ConfigureAwait(false);
        if (queueTeacherDistillation)
        {
            var teacher = await ResonanceQueryService.ResolveTeacherClientAsync(services, brainId, logger, ct).ConfigureAwait(false);
            ProjectXRayPipeline.LaunchBackgroundDeepDistillation(mindHost, brainId, rootPath, projectGoal, maxFiles, teacher, services?.GetService<SovereignHome>(), workProxy, hasWork ? workId : null, logger);
            return outcome with { BackgroundDistillationQueued = true };
        }

        if (workProxy is not null) { await workProxy.Complete(workId, ct).ConfigureAwait(false); }
        return outcome;
    }

    public static async Task<GiSourceIngestionOutcome> IngestSourceAsync(
        IBrainMindHost mindHost, IBrain brain, INeuronContext context, BrainId brainId, IServiceProvider? services, ILogger logger,
        string rootPath, string? focusTopic, int maxFiles, bool useTeacherModel, CancellationToken ct)
    {
        var workId = context.ClassOf("ai.work") is not null
            ? (await brain.Get<IWork>().Begin("ai.resonance", $"ingest:{rootPath.GetHashCode():x8}", $"Ingest {Path.GetFileName(rootPath.TrimEnd('\\', '/'))}", Math.Clamp(maxFiles, 1, 4096), "system/resonance", ct).ConfigureAwait(false)).WorkId
            : null;
        try
        {
            var teacher = useTeacherModel ? await ResonanceQueryService.ResolveTeacherClientAsync(services, brainId, logger, ct).ConfigureAwait(false) : null;
            var outcome = await mindHost.IngestSourceAsync(brainId, rootPath, focusTopic, maxFiles, teacher, services?.GetService<SovereignHome>(),
                onProgress: workId is null ? null : async done => await brain.Get<IWork>().Advance(workId, done, done, ct).ConfigureAwait(false), ct: ct).ConfigureAwait(false);
            if (workId is not null) { await brain.Get<IWork>().Complete(workId, ct).ConfigureAwait(false); }
            return outcome with { WorkId = workId };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (workId is not null) { await brain.Get<IWork>().Fail(workId, ex.Message, CancellationToken.None).ConfigureAwait(false); }
            throw;
        }
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Graph B reactive skill ingestion skipped for evolved skill '{SkillId}'.")]
    private static partial void SkillIngestionSkipped(ILogger logger, Exception ex, string skillId);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Graph B reactive TurnSettled handling skipped for '{RunId}'.")]
    private static partial void TurnSettledSkipped(ILogger logger, Exception ex, string runId);
}
