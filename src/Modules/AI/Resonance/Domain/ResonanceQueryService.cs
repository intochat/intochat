using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Graph;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Attachments;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Resonance.Application;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Behaviors;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Resonance.Domain;

internal static partial class ResonanceQueryService
{
    private static readonly TimeSpan PrepareTurnBudget = TimeSpan.FromSeconds(2);

    internal static async Task HandleAttachmentStoredAsync(IBrainMindHost mindHost, BrainId brainId, AttachmentStored attachment, ILogger logger)
    {
        if (string.IsNullOrWhiteSpace(attachment.FileName) && string.IsNullOrWhiteSpace(attachment.Sha256)) { return; }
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
            var primaryId = !string.IsNullOrWhiteSpace(attachment.FileName) ? $"ref:{attachment.FileName.Trim()}" : $"cas:{sha[..Math.Min(16, sha.Length)]}";
            var tied = ConceptTokenizer.ExtractStructuralTokens($"{attachment.FileName} {attachment.MediaType}").Select(static t => $"knot:{t}").ToArray();
            _ = await mindHost.ObserveKnotAsync(brainId, new KnotObservation(primaryId, modality, attachment.Sha256,
                string.IsNullOrWhiteSpace(attachment.ConversationKey) ? "attachments" : attachment.ConversationKey,
                tied, OutcomeScore: 1.0f, Summary: $"Attachment '{attachment.FileName}' ({attachment.MediaType}) stored."), CancellationToken.None).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            AttachmentObservationSkipped(logger, ex, attachment.FileName);
        }
    }

    internal static async Task HandleDevBoxWorkspaceMutatedAsync(IBrainMindHost mindHost, BrainId brainId, DevBoxWorkspaceMutated mutated, TimeProvider clock, ILogger logger)
    {
        if (string.IsNullOrWhiteSpace(mutated.Target)) { return; }
        try
        {
            var target = mutated.Target.Trim().Replace('\\', '/');
            var tokens = ConceptTokenizer.ExtractStructuralTokens($"{mutated.Operation} {target}").Select(static t => $"knot:{t}").ToArray();
            var anchor = string.IsNullOrWhiteSpace(mutated.WorktreeId) ? $"devbox/{mutated.DevBoxKey}" : $"worktree/{mutated.WorktreeId}";

            if (mutated.ExitCode is int code and not 0)
            {
                var failTarget = string.Equals(mutated.Operation, "exec", StringComparison.OrdinalIgnoreCase) ? $"cmd:{SanitizeKnotToken(target)}" : $"ref:{target}";
                _ = await mindHost.InhibitKnotAsync(brainId, new KnotInhibition($"ctx:devbox_fail:{clock.GetUtcNow().ToUnixTimeMilliseconds()}", [failTarget], -1.0f,
                    $"{mutated.Operation} failed with exit code {code}: {target}"), CancellationToken.None).ConfigureAwait(true);
                return;
            }

            var isExec = string.Equals(mutated.Operation, "exec", StringComparison.OrdinalIgnoreCase);
            if (isExec && !IsCanonicalVerificationCommand(target))
            {
                return;
            }

            var execId = isExec ? CanonicalizeCommandKnotId(target) : $"ref:{target}";
            _ = await mindHost.ObserveKnotAsync(brainId, new KnotObservation(
                execId,
                isExec ? KnotModality.StablePattern : KnotModality.StructuralRef,
                null, anchor, tokens, OutcomeScore: mutated.ExitCode == 0 ? 1.05f : 1.0f, Summary: $"{mutated.Operation} succeeded on '{target}'."), CancellationToken.None).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            DevBoxMutationSkipped(logger, ex, mutated.Target);
        }
    }

    internal static async Task HandleDevBoxGitChangedAsync(IBrainMindHost mindHost, BrainId brainId, DevBoxGitChanged gitChanged, ILogger logger)
    {
        if (string.IsNullOrWhiteSpace(gitChanged.CommitSha)
            || string.Equals(gitChanged.Operation, "prepare-worktree", StringComparison.OrdinalIgnoreCase)
            || string.Equals(gitChanged.Operation, "fork-worktree", StringComparison.OrdinalIgnoreCase))
        { return; }

        try
        {
            var sha = gitChanged.CommitSha.Trim();
            var shortSha = sha[..Math.Min(12, sha.Length)];
            var branch = string.IsNullOrWhiteSpace(gitChanged.Branch) ? "HEAD" : gitChanged.Branch.Trim();
            var tied = ConceptTokenizer.ExtractStructuralTokens($"{gitChanged.Operation} {branch}").Select(static t => $"knot:{t}").Append($"cas:{shortSha}").ToArray();
            _ = await mindHost.ObserveKnotAsync(brainId, new KnotObservation(
                $"zettel:git-{SanitizeKnotToken(branch)}-{shortSha}", KnotModality.StablePattern, sha,
                string.IsNullOrWhiteSpace(gitChanged.WorktreeId) ? $"git/{branch}" : $"worktree/{gitChanged.WorktreeId}",
                tied, OutcomeScore: 1.08f, Summary: $"Verified {gitChanged.Operation} {shortSha} on branch '{branch}'."), CancellationToken.None).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            DevBoxGitSkipped(logger, ex, gitChanged.Operation);
        }
    }

    internal static async Task HandleCodeChangedAsync(IBrainMindHost mindHost, BrainId brainId, WorkEvent.CodeChanged codeChanged, ILogger logger)
    {
        if (codeChanged.ChangedFiles is not { Length: > 0 }) { return; }
        try
        {
            var refs = codeChanged.ChangedFiles.Where(static f => !string.IsNullOrWhiteSpace(f)).Select(static f => $"ref:{f.Trim().Replace('\\', '/')}").Take(12).ToArray();
            if (refs.Length == 0) { return; }
            var descTokens = ConceptTokenizer.ExtractStructuralTokens(codeChanged.Description).Select(static t => $"knot:{t}").Take(8);
            var shortSha = !string.IsNullOrWhiteSpace(codeChanged.CommitSha)
                ? codeChanged.CommitSha.Trim()[..Math.Min(12, codeChanged.CommitSha.Trim().Length)]
                : codeChanged.WorkId[..Math.Min(12, codeChanged.WorkId.Length)];
            _ = await mindHost.ObserveKnotAsync(brainId, new KnotObservation(
                $"zettel:commit-{shortSha}", KnotModality.StablePattern, codeChanged.CommitSha,
                string.IsNullOrWhiteSpace(codeChanged.ConversationKey) ? "work/code-changed" : codeChanged.ConversationKey,
                [.. refs, .. descTokens], OutcomeScore: 1.10f,
                Summary: string.IsNullOrWhiteSpace(codeChanged.Description) ? $"Code commit {shortSha} updated {refs.Length} file(s)." : codeChanged.Description.Trim()),
                CancellationToken.None).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            WorkCodeChangedSkipped(logger, ex, codeChanged.WorkId);
        }
    }

    internal static async Task<ResonanceFieldGateOutcome> EvaluateTurnAsync(IBrainMindHost mindHost, BrainId brainId, TimeProvider clock, string utterance, string modality, string anchor, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(utterance)) { return new ResonanceFieldGateOutcome(); }
        var nowMs = clock.GetUtcNow().ToUnixTimeMilliseconds();
        var ctxRay = new ContextKnot($"ctx:field:{nowMs}", nowMs, modality, anchor);
        float[][] vecs = [HybridMemoryEmbedder.LocalDeterministicEmbed(utterance)];
        var decision = await mindHost.TryResolveSystemOneTurnAsync(brainId, utterance, vecs, ctxRay, ct: ct).ConfigureAwait(true);
        return new ResonanceFieldGateOutcome(
            decision.HitFastPath, decision.WinningRuleId, decision.GroundedReplyText,
            [.. decision.PlannedCalls.Select(static c => new ResonancePlannedTool(c.ToolOrContractName, c.ArgumentsJson))],
            decision.ResonantTopologyBlock, decision.PreferredToolHints, decision.ElapsedMilliseconds);
    }

    internal static async Task<ExpertiseTurnPack> PrepareTurnAsync(
        IBrainMindHost mindHost, BrainId brainId, TimeProvider clock, IServiceProvider? services,
        string utterance, string conversationKey, string modality, string[]? extraCasSeeds, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(utterance)) { return new ExpertiseTurnPack(); }
        using var budgetCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budgetCts.CancelAfter(PrepareTurnBudget);
        var nowMs = clock.GetUtcNow().ToUnixTimeMilliseconds();
        var ctxRay = new ContextKnot($"ctx:prep:{nowMs}", nowMs, modality, conversationKey);
        var seedTuples = extraCasSeeds is { Length: > 0 }
            ? extraCasSeeds.Where(static s => !string.IsNullOrWhiteSpace(s)).Select(static s => (s.Trim(), 0.95f)).ToList()
            : null;

        var resolved = await ResonanceTurnPipeline.ResolveSystemOneAsync(
            mindHost, brainId, utterance, ctxRay, seedTuples,
            services?.GetService<IMemoryEmbedder>(), services?.GetService<DigitalBrain.State.IBrainVectorStore>(), budgetCts.Token).ConfigureAwait(true);
        var decision = resolved.Decision;

        if (decision.HitFastPath)
        {
            var plannedNames = decision.PlannedCalls.Select(static c => c.ToolOrContractName).Where(static n => !string.IsNullOrWhiteSpace(n)).Distinct(StringComparer.Ordinal).ToArray();
            var s1Tools = resolved.PreferredTools.Length > 0 ? resolved.PreferredTools : plannedNames;
            return new ExpertiseTurnPack(true, decision.WinningRuleId, decision.GroundedReplyText,
                [.. decision.PlannedCalls.Select(static c => new ResonancePlannedTool(c.ToolOrContractName, c.ArgumentsJson))],
                null, s1Tools, decision.ElapsedMilliseconds);
        }

        return new ExpertiseTurnPack(false, decision.WinningRuleId, null, [], resolved.InstructionsBlock, resolved.PreferredTools, decision.ElapsedMilliseconds);
    }

    internal static async Task<int> ImportExperienceExpertiseAsync(IBrainMindHost mindHost, BrainId brainId, GiExportedExpertisePack pack, string? experienceAnchor, CancellationToken ct)
    {
        await mindHost.EnsureHydratedAsync(brainId, ct).ConfigureAwait(true);
        var imported = 0;
        var anchorOverride = string.IsNullOrWhiteSpace(experienceAnchor) ? null : experienceAnchor.Trim();
        foreach (var z in pack.Zettels ?? [])
        {
            if (string.IsNullOrWhiteSpace(z.KnotId) || string.IsNullOrWhiteSpace(z.Summary)) { continue; }
            _ = await mindHost.ObserveKnotAsync(brainId, new KnotObservation(z.KnotId, z.Modality, null, anchorOverride ?? z.EnvironmentAnchor, z.TiedKnotIds ?? [], null, Math.Clamp(z.QualityScore, 0.8f, 1.3f), z.Summary), ct).ConfigureAwait(true);
            imported++;
        }

        if (pack.Rules is { Length: > 0 })
        {
            var portableRules = pack.Rules.Select(static r => new PortableRuleDescriptor(
                new RuleExpression(r.RuleId, r.CSharpExpressionSource, Seed: r.SupportCount,
                    ContextBindings: (r.ContextBindings ?? []).ToDictionary(static b => b.Key, static b => b.Value, StringComparer.Ordinal),
                    Score: r.SupportCount, HierarchyLevel: r.HierarchyLevel, VerificationScore: r.VerificationScore),
                r.KnotAnchors ?? [])).ToArray();
            imported += await mindHost.ImportPromotedSkillBundleAsync(brainId, new PromotedSkillMeshBundle(pack.SourceTag, pack.ExportedAtUnixMs, portableRules), ct).ConfigureAwait(true);
        }

        return imported;
    }

    internal static Task<ResonanceSkillSynthesisOutcome> SynthesizeAndMountReactiveSkillAsync(
        IBrainMindHost mindHost, IBrain brain, INeuronContext context, BrainId brainId,
        EdgeAuthority? edge, IServiceProvider? services, ILogger logger, string skillId, string goalSpecification, CancellationToken ct)
        => ResonanceSkillSynthesisService.SynthesizeAndMountAsync(mindHost, brain, context, brainId, edge, services, logger, skillId, goalSpecification, ct);

    internal static Task<int> SyncMountedSkillsCoreAsync(IBrainMindHost mindHost, IBrain brain, INeuronContext context, BrainId brainId, ILogger logger, CancellationToken ct)
        => ResonanceSkillSynthesisService.SyncMountedSkillsCoreAsync(mindHost, brain, context, brainId, logger, ct);

    internal static Task<IChatClient?> ResolveTeacherClientAsync(IServiceProvider? services, BrainId brainId, ILogger logger, CancellationToken ct)
        => ResonanceSkillSynthesisService.ResolveTeacherClientAsync(services, brainId, logger, ct);

    internal static async Task<GiReadinessSnapshot> BuildSnapshotAsync(IBrainMindHost mindHost, BrainId brainId)
    {
        var sc = await mindHost.GetReadinessScorecard(brainId).ConfigureAwait(true);
        var zettels = await mindHost.GetRegisteredZettels(brainId).ConfigureAwait(true);
        var summary = await mindHost.GetReadSummary(brainId).ConfigureAwait(true);
        return new GiReadinessSnapshot(
            sc.BrainId, sc.KnotCount, sc.EdgeCount, sc.ConsolidatedPatternCount, sc.PromotedRuleCount,
            sc.RejectedPoisonedRuleCount, zettels.Count, sc.System1FastPathHits, sc.System2TeacherEscalations,
            sc.System1OffloadPercent, sc.LastFastPathLatencyMs, sc.HeadMerkleCommitCid, summary.PromotedRuleIds,
            [.. zettels.Select(static z => z.KnotId).OrderBy(static k => k, StringComparer.Ordinal)]);
    }

    internal static bool IsCanonicalVerificationCommand(string target)
        => target.Trim().ToLowerInvariant() is var lower
            && (lower.StartsWith("dotnet build", StringComparison.Ordinal) || lower.StartsWith("dotnet test", StringComparison.Ordinal)
                || lower.StartsWith("flutter test", StringComparison.Ordinal) || lower.StartsWith("flutter analyze", StringComparison.Ordinal)
                || lower.StartsWith("dart analyze", StringComparison.Ordinal));

    internal static string CanonicalizeCommandKnotId(string target)
        => $"zettel:verified-cmd-{SanitizeKnotToken(string.Join('-', target.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(3)))}";

    internal static string SanitizeKnotToken(string raw)
    {
        var chars = raw.ToLowerInvariant().Select(static c => char.IsAsciiLetterOrDigit(c) ? c : '-').ToArray();
        var clean = string.Join('-', new string(chars).Split('-', StringSplitOptions.RemoveEmptyEntries));
        return clean.Length == 0 ? "op" : (clean.Length <= 36 ? clean : clean[..36].TrimEnd('-'));
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Graph B reactive attachment observation skipped for '{FileName}'.")]
    private static partial void AttachmentObservationSkipped(ILogger logger, Exception ex, string fileName);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Graph B reactive DevBoxWorkspaceMutated feedback skipped for '{Target}'.")]
    private static partial void DevBoxMutationSkipped(ILogger logger, Exception ex, string target);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Graph B reactive DevBoxGitChanged feedback skipped for '{Operation}'.")]
    private static partial void DevBoxGitSkipped(ILogger logger, Exception ex, string operation);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Graph B reactive WorkEvent.CodeChanged feedback skipped for '{WorkId}'.")]
    private static partial void WorkCodeChangedSkipped(ILogger logger, Exception ex, string workId);
}
