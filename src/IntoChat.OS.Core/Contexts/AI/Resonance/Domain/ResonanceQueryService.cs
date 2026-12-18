using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Graph;
using DigitalBrain.Neurons;
using DigitalBrain.State;
using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Modules.AI.Agents.Signals;
using IntoChat.OS.Modules.AI.Attachments;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Resonance.Application;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Behaviors;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Resonance.Domain;

internal static class ResonanceQueryService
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
            logger.LogDebug(ex, "Graph B reactive attachment observation skipped for '{FileName}'.", attachment.FileName);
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
            _ = await mindHost.ObserveKnotAsync(brainId, new KnotObservation(
                isExec ? $"zettel:verified-cmd-{SanitizeKnotToken(target)}" : $"ref:{target}",
                isExec ? KnotModality.StablePattern : KnotModality.StructuralRef,
                null, anchor, tokens, OutcomeScore: mutated.ExitCode == 0 ? 1.05f : 1.0f, Summary: $"{mutated.Operation} succeeded on '{target}'."), CancellationToken.None).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Graph B reactive DevBoxWorkspaceMutated feedback skipped for '{Target}'.", mutated.Target);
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
            logger.LogDebug(ex, "Graph B reactive DevBoxGitChanged feedback skipped for '{Operation}'.", gitChanged.Operation);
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
            logger.LogDebug(ex, "Graph B reactive WorkEvent.CodeChanged feedback skipped for '{WorkId}'.", codeChanged.WorkId);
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
            services?.GetService<IMemoryEmbedder>(), services?.GetService<IBrainVectorStore>(), budgetCts.Token).ConfigureAwait(true);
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
            _ = await mindHost.ObserveKnotAsync(brainId, new KnotObservation(
                z.KnotId, z.Modality, null, anchorOverride ?? z.EnvironmentAnchor,
                z.TiedKnotIds ?? [], OutcomeScore: Math.Clamp(z.QualityScore, 0.8f, 1.3f), Summary: z.Summary), ct).ConfigureAwait(true);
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

    internal static async Task<ResonanceSkillSynthesisOutcome> SynthesizeAndMountReactiveSkillAsync(
        IBrainMindHost mindHost, DigitalBrain.IBrain brain, INeuronContext context, BrainId brainId,
        EdgeAuthority? edge, IServiceProvider? services, ILogger logger,
        string skillId, string goalSpecification, CancellationToken ct)
    {
        var incomingCaller = context.Caller;
        var normalizedId = ReactiveSkillGraphBridge.NormalizeSkillId(skillId);
        if (string.IsNullOrWhiteSpace(goalSpecification)) { return new ResonanceSkillSynthesisOutcome(normalizedId, false, false, false, false, 0, null, "Goal specification cannot be empty.", []); }
        if (context.ClassOf("workspace.skill") is null) { return new ResonanceSkillSynthesisOutcome(normalizedId, false, false, false, false, 0, null, "workspace.skill is not registered in this brain.", []); }

        var teacher = await ResolveTeacherClientAsync(services, brainId, logger, ct).ConfigureAwait(true);
        if (teacher is null) { return new ResonanceSkillSynthesisOutcome(normalizedId, false, false, false, false, 0, null, "No Teacher IChatClient configured for C# skill synthesis.", []); }

        string? lastFailure = null;
        for (var attempt = 1; attempt <= 2; attempt++)
        {
            var prompt = BuildReactiveSkillSynthesisPrompt(normalizedId, goalSpecification, lastFailure);
            ChatResponse resp;
            try { resp = await teacher.GetResponseAsync([new ChatMessage(ChatRole.User, prompt)], cancellationToken: ct).ConfigureAwait(true); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            { return new ResonanceSkillSynthesisOutcome(normalizedId, false, false, false, false, 0, null, $"Teacher LLM failed: {ex.Message}", [ex.Message]); }

            if (!TryParseSkillDraft(resp.Text, normalizedId, out var title, out var summary, out var csharp, out var feature))
            { lastFailure = "Response was not valid JSON with { title, summary, csharpSource, featureText }."; continue; }

            var skillKey = IScriptCursor.Name(normalizedId);
            SkillEvolutionOutcome outcome;
            var outerProxies = incomingCaller?.Actor is Actor.Person ? services?.GetService<INeuronProxies>() : null;
            if (outerProxies is not null && edge is not null && incomingCaller is not null)
            {
                using (edge.Enter(incomingCaller))
                {
                    outcome = await outerProxies.Get<ISkill>(new NeuronId(brainId, "workspace.skill", skillKey))
                        .Evolve(new SkillEvolutionRequest(csharp, feature, title, summary, AutoMountWhenVerified: true), ct).ConfigureAwait(true);
                }
            }
            else
            {
                outcome = await brain.Get<ISkill>(skillKey)
                    .Evolve(new SkillEvolutionRequest(csharp, feature, title, summary, AutoMountWhenVerified: true), ct).ConfigureAwait(true);
            }

            if (outcome.Compiled && outcome.Verified)
            {
                var snap = await brain.Get<ISkill>(skillKey).Read(ct).ConfigureAwait(true);
                if (!outcome.Mounted && snap.PendingRevision is { } pending)
                {
                    snap = snap with
                    {
                        Title = pending.Title, Summary = pending.Summary, CSharpSource = pending.CSharpSource,
                        FeatureText = pending.FeatureText, Sha256 = pending.Sha256,
                        SubscribedSignals = pending.SubscribedSignals, ScopedContracts = pending.ScopedContracts,
                        LastVerification = pending.Verification,
                    };
                }
                var zettel = await mindHost.IngestReactiveSkillAsync(brainId, snap, ct).ConfigureAwait(true);
                return new ResonanceSkillSynthesisOutcome(normalizedId, true, outcome.Compiled, outcome.Verified, outcome.Mounted, outcome.Version, zettel.KnotId,
                    outcome.Verification?.Summary ?? $"Verified and registered {normalizedId} v{outcome.Version}.", outcome.Diagnostics);
            }

            lastFailure = string.Join("; ", outcome.Diagnostics);
            if (attempt == 2)
            {
                return new ResonanceSkillSynthesisOutcome(normalizedId, true, outcome.Compiled, outcome.Verified, outcome.Mounted, outcome.Version, null,
                    $"Failed verification after 2 attempts: {lastFailure}", outcome.Diagnostics);
            }
        }

        return new ResonanceSkillSynthesisOutcome(normalizedId, false, false, false, false, 0, null, lastFailure ?? "Synthesis did not produce valid C# skill JSON.", [lastFailure ?? "Invalid JSON"]);
    }

    internal static async Task<int> SyncMountedSkillsCoreAsync(IBrainMindHost mindHost, DigitalBrain.IBrain brain, INeuronContext context, BrainId brainId, ILogger logger, CancellationToken ct)
    {
        if (context.ClassOf("behavior.host") is null) { return 0; }
        var synced = 0;
        var hasSkillRegistry = context.ClassOf("workspace.skill") is not null;
        BehaviorScriptManifest[] mounted;
        try { mounted = await brain.Get<IBehaviorHost>(IBehaviorHost.DefaultKey).ListMounted(ct).ConfigureAwait(true); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "ListMounted unavailable during ResonanceFieldNeuron.SyncMountedSkills.");
            return 0;
        }

        foreach (var manifest in mounted)
        {
            SkillSnapshot snapshot;
            if (hasSkillRegistry)
            {
                try
                {
                    var read = await brain.Get<ISkill>(IScriptCursor.Name(manifest.ScriptId)).Read(ct).ConfigureAwait(true);
                    snapshot = string.IsNullOrWhiteSpace(read.CSharpSource) && !string.IsNullOrWhiteSpace(manifest.CSharpSource) ? read with { CSharpSource = manifest.CSharpSource } : read;
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    logger.LogDebug(ex, "ISkill.Read fallback to manifest for '{ScriptId}'.", manifest.ScriptId);
                    snapshot = ReactiveSkillGraphBridge.ProjectManifestFallback(manifest);
                }
            }
            else { snapshot = ReactiveSkillGraphBridge.ProjectManifestFallback(manifest); }

            _ = await mindHost.IngestReactiveSkillAsync(brainId, snapshot, ct).ConfigureAwait(true);
            synced++;
        }
        return synced;
    }

    internal static async Task<GiReadinessSnapshot> BuildSnapshotAsync(IBrainMindHost mindHost, BrainId brainId)
    {
        var sc = await mindHost.GetReadinessScorecard(brainId).ConfigureAwait(true);
        var zettels = await mindHost.GetRegisteredZettels(brainId).ConfigureAwait(true);
        var arena = await mindHost.ArenaFor(brainId).ConfigureAwait(true);
        var ruleIds = arena.Rules.Keys.OrderBy(static k => k, StringComparer.Ordinal).ToArray();
        return new GiReadinessSnapshot(
            sc.BrainId, sc.KnotCount, sc.EdgeCount, sc.ConsolidatedPatternCount, sc.PromotedRuleCount,
            sc.RejectedPoisonedRuleCount, zettels.Count, sc.System1FastPathHits, sc.System2TeacherEscalations,
            sc.System1OffloadPercent, sc.LastFastPathLatencyMs, sc.HeadMerkleCommitCid, ruleIds,
            [.. zettels.Select(static z => z.KnotId).OrderBy(static k => k, StringComparer.Ordinal)]);
    }

    internal static async Task<IChatClient?> ResolveTeacherClientAsync(IServiceProvider? services, BrainId brainId, ILogger logger, CancellationToken ct)
    {
        if (services?.GetService<ModelCatalog>() is { } catalog)
        {
            try
            {
                var role = await catalog.ResolveRoleClientAsync(brainId, ModelRole.Fast, requiresTools: false, invokesTools: false, ct: ct).ConfigureAwait(true);
                return role.Client;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogDebug(ex, "ModelCatalog Fast teacher unavailable in ResonanceFieldNeuron; falling back to IChatClient.");
            }
        }
        return services?.GetService<IChatClient>();
    }

    internal static string SanitizeKnotToken(string raw)
    {
        var chars = raw.ToLowerInvariant().Select(static c => char.IsAsciiLetterOrDigit(c) ? c : '-').ToArray();
        var clean = string.Join('-', new string(chars).Split('-', StringSplitOptions.RemoveEmptyEntries));
        if (clean.Length == 0) { return "op"; }
        return clean.Length <= 36 ? clean : clean[..36].TrimEnd('-');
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

    private static bool TryParseSkillDraft(string? raw, string fallbackId, out string title, out string summary, out string csharpSource, out string featureText)
    {
        title = fallbackId; summary = string.Empty; csharpSource = string.Empty; featureText = string.Empty;
        if (string.IsNullOrWhiteSpace(raw)) { return false; }
        var trimmed = raw.Trim();
        var start = trimmed.IndexOf('{');
        var end = trimmed.LastIndexOf('}');
        if (start < 0 || end <= start) { return false; }
        try
        {
            using var doc = JsonDocument.Parse(trimmed[start..(end + 1)]);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) { return false; }
            title = root.TryGetProperty("title", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() ?? fallbackId : fallbackId;
            summary = root.TryGetProperty("summary", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString() ?? "" : "";
            csharpSource = root.TryGetProperty("csharpSource", out var cs) && cs.ValueKind == JsonValueKind.String ? cs.GetString() ?? "" : "";
            featureText = root.TryGetProperty("featureText", out var ft) && ft.ValueKind == JsonValueKind.String ? ft.GetString() ?? "" : "";
            return !string.IsNullOrWhiteSpace(csharpSource) && !string.IsNullOrWhiteSpace(featureText);
        }
        catch (JsonException) { return false; }
    }
}
