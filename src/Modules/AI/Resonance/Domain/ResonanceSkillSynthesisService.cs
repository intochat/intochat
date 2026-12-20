using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Resonance.Application;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Behaviors;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Resonance.Domain;

internal static partial class ResonanceSkillSynthesisService
{
    public static async Task<ResonanceSkillSynthesisOutcome> SynthesizeAndMountAsync(
        IBrainMindHost mindHost, IBrain brain, INeuronContext context, BrainId brainId,
        EdgeAuthority? edge, IServiceProvider? services, ILogger logger,
        string skillId, string goalSpecification, CancellationToken ct)
    {
        var incomingCaller = context.Caller;
        var normalizedId = ReactiveSkillGraphBridge.NormalizeSkillId(skillId);
        if (string.IsNullOrWhiteSpace(goalSpecification)) { return FailOutcome(normalizedId, "Goal specification cannot be empty."); }
        if (context.ClassOf("workspace.skill") is null) { return FailOutcome(normalizedId, "workspace.skill is not registered in this brain."); }

        var teacher = await ResolveTeacherClientAsync(services, brainId, logger, ct).ConfigureAwait(true);
        if (teacher is null) { return FailOutcome(normalizedId, "No Teacher IChatClient configured for C# skill synthesis."); }

        string? lastFailure = null;
        for (var attempt = 1; attempt <= 2; attempt++)
        {
            var draft = await RequestSkillDraftAsync(teacher, normalizedId, goalSpecification, lastFailure, ct).ConfigureAwait(true);
            if (draft.Error is not null) { return FailOutcome(normalizedId, draft.Error); }
            if (draft.Source is null) { lastFailure = "Response was not valid JSON with { title, summary, csharpSource, featureText }."; continue; }

            var outcome = await EvolveSkillAsync(brain, brainId, edge, services, incomingCaller, normalizedId, draft.Source, ct).ConfigureAwait(true);
            if (outcome.Compiled && outcome.Verified)
            {
                return await FinalizeVerifiedSkillAsync(mindHost, brain, brainId, normalizedId, outcome, ct).ConfigureAwait(true);
            }

            lastFailure = string.Join("; ", outcome.Diagnostics);
            if (attempt == 2)
            {
                return new ResonanceSkillSynthesisOutcome(normalizedId, true, outcome.Compiled, outcome.Verified, outcome.Mounted, outcome.Version, null, $"Failed verification after 2 attempts: {lastFailure}", outcome.Diagnostics);
            }
        }

        return FailOutcome(normalizedId, lastFailure ?? "Synthesis did not produce valid C# skill JSON.");
    }

    public static async Task<int> SyncMountedSkillsCoreAsync(IBrainMindHost mindHost, IBrain brain, INeuronContext context, BrainId brainId, ILogger logger, CancellationToken ct)
    {
        if (context.ClassOf("behavior.host") is null) { return 0; }
        var hasSkillRegistry = context.ClassOf("workspace.skill") is not null;
        BehaviorScriptManifest[] mounted;
        try { mounted = await brain.Get<IBehaviorHost>(IBehaviorHost.DefaultKey).ListMounted(ct).ConfigureAwait(true); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            ListMountedUnavailable(logger, ex);
            return 0;
        }

        var synced = 0;
        foreach (var manifest in mounted)
        {
            var snapshot = await ResolveSkillSnapshotAsync(brain, hasSkillRegistry, manifest, logger, ct).ConfigureAwait(true);
            _ = await mindHost.IngestReactiveSkillAsync(brainId, snapshot, ct).ConfigureAwait(true);
            synced++;
        }

        return synced;
    }

    public static async Task<IChatClient?> ResolveTeacherClientAsync(IServiceProvider? services, BrainId brainId, ILogger logger, CancellationToken ct)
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
                TeacherFallback(logger, ex);
            }
        }

        return services?.GetService<IChatClient>();
    }

    private static async Task<(SkillDraft? Source, string? Error)> RequestSkillDraftAsync(
        IChatClient teacher, string normalizedId, string goalSpecification, string? lastFailure, CancellationToken ct)
    {
        ChatResponse resp;
        try
        {
            var prompt = BuildReactiveSkillSynthesisPrompt(normalizedId, goalSpecification, lastFailure);
            resp = await teacher.GetResponseAsync([new ChatMessage(ChatRole.User, prompt)], cancellationToken: ct).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return (null, $"Teacher LLM failed: {ex.Message}");
        }

        return TryParseSkillDraft(resp.Text, normalizedId, out var title, out var summary, out var csharp, out var feature)
            ? (new SkillDraft(title, summary, csharp, feature), null)
            : (null, null);
    }

    private static async Task<SkillEvolutionOutcome> EvolveSkillAsync(
        IBrain brain, BrainId brainId, EdgeAuthority? edge, IServiceProvider? services, Caller? incomingCaller,
        string normalizedId, SkillDraft draft, CancellationToken ct)
    {
        var skillKey = IScriptCursor.Name(normalizedId);
        var req = new SkillEvolutionRequest(draft.CSharpSource, draft.FeatureText, draft.Title, draft.Summary, AutoMountWhenVerified: true);
        var outerProxies = incomingCaller?.Actor is Actor.Person ? services?.GetService<INeuronProxies>() : null;
        if (outerProxies is not null && edge is not null && incomingCaller is not null)
        {
            using (edge.Enter(incomingCaller))
            {
                return await outerProxies.Get<ISkill>(new NeuronId(brainId, "workspace.skill", skillKey)).Evolve(req, ct).ConfigureAwait(true);
            }
        }

        return await brain.Get<ISkill>(skillKey).Evolve(req, ct).ConfigureAwait(true);
    }

    private static async Task<ResonanceSkillSynthesisOutcome> FinalizeVerifiedSkillAsync(
        IBrainMindHost mindHost, IBrain brain, BrainId brainId, string normalizedId, SkillEvolutionOutcome outcome, CancellationToken ct)
    {
        var snap = await brain.Get<ISkill>(IScriptCursor.Name(normalizedId)).Read(ct).ConfigureAwait(true);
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

        var zettel = await mindHost.IngestReactiveSkillAsync(brainId, snap, ct).ConfigureAwait(true);
        return new ResonanceSkillSynthesisOutcome(
            normalizedId, true, outcome.Compiled, outcome.Verified, outcome.Mounted, outcome.Version, zettel.KnotId,
            outcome.Verification?.Summary ?? $"Verified and registered {normalizedId} v{outcome.Version}.", outcome.Diagnostics);
    }

    private static async Task<SkillSnapshot> ResolveSkillSnapshotAsync(
        IBrain brain, bool hasSkillRegistry, BehaviorScriptManifest manifest, ILogger logger, CancellationToken ct)
    {
        if (!hasSkillRegistry) { return ReactiveSkillGraphBridge.ProjectManifestFallback(manifest); }
        try
        {
            var read = await brain.Get<ISkill>(IScriptCursor.Name(manifest.ScriptId)).Read(ct).ConfigureAwait(true);
            return string.IsNullOrWhiteSpace(read.CSharpSource) && !string.IsNullOrWhiteSpace(manifest.CSharpSource)
                ? read with { CSharpSource = manifest.CSharpSource }
                : read;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            SkillReadFallback(logger, ex, manifest.ScriptId);
            return ReactiveSkillGraphBridge.ProjectManifestFallback(manifest);
        }
    }

    private static ResonanceSkillSynthesisOutcome FailOutcome(string normalizedId, string reason)
        => new(normalizedId, false, false, false, false, 0, null, reason, [reason]);

    private static string BuildReactiveSkillSynthesisPrompt(string skillId, string goalSpecification, string? previousFailure)
    {
        var repair = string.IsNullOrWhiteSpace(previousFailure) ? string.Empty : $"\nPREVIOUS ATTEMPT FAILED COMPILATION/BDD VERIFICATION — FIX THIS EXACT ERROR:\n{previousFailure}\n";
        return $$"""
            You are synthesizing a live IntoChat OS Reactive C# Behavior Skill (`{{skillId}}`) with a paired Gherkin `.feature` BDD specification.
            Goal specification: {{goalSpecification}}{{repair}}
            RULES FOR C# BEHAVIOR SCRIPTS (`csharpSource`):
            1. Top-level C# script running with ambient `Brain` (`IBrain`) and `CancellationToken ct`.
            2. Allowed namespaces: `IntoChat.OS.Modules.AI.Memory`, `IntoChat.OS.Modules.Flutter.Conversations`, `IntoChat.OS.Modules.Microsoft.GitHub`, `IntoChat.OS.Modules.Microsoft.Roslyn`.
            3. Subscribe to reactive signal streams using NAMED `ct: ct` (`await foreach (var ev in Brain.On<SignalType>(ct: ct))`).
            4. Never use `System.IO.File`, `HttpClient`, `Process`, or `Environment.Exit`.
            Respond ONLY with a single raw JSON object (no markdown fences):
            { "title": "Concise Skill Title", "summary": "One sentence summary", "csharpSource": "...", "featureText": "Feature: ...\n  Scenario: ...\n    Given ...\n    Then ..." }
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

    private sealed record SkillDraft(string Title, string Summary, string CSharpSource, string FeatureText);

    [LoggerMessage(Level = LogLevel.Debug, Message = "ListMounted unavailable during ResonanceFieldNeuron.SyncMountedSkills.")]
    private static partial void ListMountedUnavailable(ILogger logger, Exception ex);

    [LoggerMessage(Level = LogLevel.Debug, Message = "ModelCatalog Fast teacher unavailable in ResonanceFieldNeuron; falling back to IChatClient.")]
    private static partial void TeacherFallback(ILogger logger, Exception ex);

    [LoggerMessage(Level = LogLevel.Debug, Message = "ISkill.Read fallback to manifest for '{ScriptId}'.")]
    private static partial void SkillReadFallback(ILogger logger, Exception ex, string scriptId);
}
