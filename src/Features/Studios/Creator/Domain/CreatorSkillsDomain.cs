using IntoChat.OS.Modules.Apps.Scripts;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Apps.Creator;

internal static partial class CreatorSkillsDomain
{
    public const string MountConsentKind = "behavior.hot-mount";

    public static async Task<CreatorWorkspaceState> SelectBehaviorAsync(
        CreatorServices services, CreatorWorkspaceState state, CreatorSelectBehavior request)
    {
        state = await EnsureBehaviorsLoadedAsync(services, state);
        var scriptId = Blank(request.ScriptId) ?? state.ActiveBehavior?.ScriptId ?? CreatorBehaviorCatalog.DefaultRouterId;
        var entry = FindBehavior(state, scriptId);
        if (entry is null) { return state with { Status = $"Behavior '{scriptId}' was not found." }; }
        var hydrated = await HydrateFromSkillNeuronAsync(services, entry);
        var inspected = await RefreshEntryCapabilitiesAsync(services, hydrated);
        return state.UpsertBehavior(inspected).SelectBehavior(inspected.ScriptId);
    }

    public static async Task<CreatorWorkspaceState> NewBehaviorAsync(
        CreatorServices services, CreatorWorkspaceState state, CreatorNewBehavior request)
    {
        state = await EnsureBehaviorsLoadedAsync(services, state);
        var draft = CreatorBehaviorCatalog.CreateDraft(Blank(request.ScriptId), Blank(request.ExperienceId), state.Behaviors.Length);
        var inspected = await RefreshEntryCapabilitiesAsync(services, draft);
        return state.UpsertBehavior(inspected).SelectBehavior(inspected.ScriptId) with { Status = $"Created draft skill {inspected.ScriptId}" };
    }

    public static async Task<CreatorWorkspaceState?> EditBehaviorFeatureAsync(
        CreatorServices services, CreatorWorkspaceState state, CreatorEditBehaviorFeature request)
    {
        state = await EnsureBehaviorsLoadedAsync(services, state);
        var scriptId = Blank(request.ScriptId) ?? state.ActiveBehavior?.ScriptId;
        if (scriptId is null || FindBehavior(state, scriptId) is not { } entry) { return null; }
        var updated = entry with { FeatureText = request.Value ?? string.Empty, HasUnsavedEdits = true };
        return state.UpsertBehavior(updated) with { Status = $"Edited {updated.FeatureFileName}" };
    }

    public static async Task<CreatorWorkspaceState?> EditBehaviorScriptAsync(
        CreatorServices services, CreatorWorkspaceState state, CreatorEditBehaviorScript request)
    {
        state = await EnsureBehaviorsLoadedAsync(services, state);
        var scriptId = Blank(request.ScriptId) ?? state.ActiveBehavior?.ScriptId;
        if (scriptId is null || FindBehavior(state, scriptId) is not { } entry) { return null; }
        var nextSource = request.Value ?? string.Empty;
        var caps = await InspectCapabilitiesSafeAsync(services, scriptId, nextSource);
        var updated = RebuildEntry(entry, entry.ExperienceId, entry.FeatureText, nextSource, caps, hasUnsavedEdits: true);
        return state.UpsertBehavior(updated) with
        {
            Status = updated.IsValid ? $"AST valid · {updated.ScriptId} ({ShortSha(updated.Sha256)})" : $"AST errors in {updated.ScriptId}",
        };
    }

    public static CreatorWorkspaceState SearchSkills(CreatorWorkspaceState state, CreatorSearchSkills request)
        => state with { SkillSearchQuery = request.Value?.Trim() ?? string.Empty };

    public static async Task<CreatorWorkspaceState> RefreshBehaviorsAsync(CreatorServices services, CreatorWorkspaceState state)
    {
        BehaviorScriptManifest[] mounted = [];
        if (services.BehaviorHost is { } host)
        {
            try { mounted = await host.ListMounted(); }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                Warn_Optional_IBehaviorHost_ListMounted_s(services.Log, error);
            }
        }
        var merged = CreatorBehaviorCatalog.MergeCatalog(state.Behaviors, mounted);
        var activeId = !string.IsNullOrWhiteSpace(state.SelectedBehaviorId)
            && merged.Any(b => string.Equals(b.ScriptId, state.SelectedBehaviorId, StringComparison.Ordinal))
            ? state.SelectedBehaviorId
            : merged.FirstOrDefault()?.ScriptId;
        if (activeId is not null && Array.Find(merged, b => string.Equals(b.ScriptId, activeId, StringComparison.Ordinal)) is { } activeEntry)
        {
            await HydrateActiveInMergedAsync(services, merged, activeEntry);
        }
        return state with { Behaviors = merged, SelectedBehaviorId = activeId, Status = state.Status };
    }

    public static CreatorBehaviorEntry? FindBehavior(CreatorWorkspaceState state, string scriptId)
        => Array.Find(state.Behaviors, b => string.Equals(b.ScriptId, scriptId, StringComparison.Ordinal));

    internal static Task<CreatorWorkspaceState> EnsureBehaviorsLoadedAsync(CreatorServices services, CreatorWorkspaceState state)
        => state.Behaviors.Length == 0 ? RefreshBehaviorsAsync(services, state) : Task.FromResult(state);

    internal static CreatorBehaviorEntry RebuildEntry(
        CreatorBehaviorEntry entry, string experienceId, string featureText, string csharpSource, BehaviorCapabilities caps, bool hasUnsavedEdits)
        => CreatorBehaviorCatalog.BuildEntry(entry.ScriptId, entry.DisplayName, experienceId, entry.Origin, featureText, csharpSource, caps, hasUnsavedEdits) with
        {
            IsMounted = entry.IsMounted,
            MountStatus = entry.MountStatus,
            MountedSha256 = entry.MountedSha256,
            LastError = entry.LastError,
            ProcessedCount = entry.ProcessedCount,
            Version = entry.Version,
            ConsentedContracts = entry.ConsentedContracts,
            PendingRevision = entry.PendingRevision,
        };

    internal static async Task<BehaviorCapabilities> InspectCapabilitiesSafeAsync(
        CreatorServices services, string scriptId, string csharpSource)
    {
        if (services.BehaviorHost is { } host)
        {
            try { return await host.InspectCapabilities(scriptId, csharpSource); }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                Warn_IBehaviorHost_InspectCapabilities_fa(services.Log, error, scriptId);
            }
        }
        var summary = CreatorStateSpaceInspector.AnalyzeBehaviorSource(scriptId, csharpSource);
        var sha = CreatorBehaviorCatalog.ComputeSha256(csharpSource ?? string.Empty);
        var isValid = !string.IsNullOrWhiteSpace(csharpSource);
        return new BehaviorCapabilities(scriptId, sha, [.. summary.Capabilities], [.. summary.Triggers], [], isValid,
            isValid ? [] : ["Behavior script source cannot be empty."]);
    }

    internal static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    internal static string ShortSha(string sha)
        => string.IsNullOrEmpty(sha) ? "none" : (sha.Length <= 8 ? sha : sha[..8]);

    private static async Task HydrateActiveInMergedAsync(CreatorServices services, CreatorBehaviorEntry[] merged, CreatorBehaviorEntry activeEntry)
    {
        var inspected = await RefreshEntryCapabilitiesAsync(services, await HydrateFromSkillNeuronAsync(services, activeEntry));
        for (var i = 0; i < merged.Length; i++)
        {
            if (string.Equals(merged[i].ScriptId, inspected.ScriptId, StringComparison.Ordinal)) { merged[i] = inspected; break; }
        }
    }

    private static async Task<CreatorBehaviorEntry> HydrateFromSkillNeuronAsync(CreatorServices services, CreatorBehaviorEntry entry)
    {
        if (entry.HasUnsavedEdits || services.Skill(entry.ScriptId) is not { } skill) { return entry; }
        try
        {
            var snap = await skill.Read();
            if (snap.Version <= 0 && snap.PendingRevision is null) { return entry; }
            return entry with
            {
                DisplayName = string.IsNullOrWhiteSpace(snap.Title) ? entry.DisplayName : snap.Title,
                CSharpSource = !string.IsNullOrWhiteSpace(snap.CSharpSource) ? snap.CSharpSource : (snap.PendingRevision?.CSharpSource ?? entry.CSharpSource),
                FeatureText = !string.IsNullOrWhiteSpace(snap.FeatureText) ? snap.FeatureText : (snap.PendingRevision?.FeatureText is { Length: > 0 } pf ? pf : entry.FeatureText),
                Version = Math.Max(1, snap.Version),
                ConsentedContracts = snap.ConsentedContracts,
                PendingRevision = snap.PendingRevision,
            };
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_Optional_ISkill_Read_skipped_for(services.Log, error, entry.ScriptId);
            return entry;
        }
    }

    private static async Task<CreatorBehaviorEntry> RefreshEntryCapabilitiesAsync(CreatorServices services, CreatorBehaviorEntry entry)
    {
        var caps = await InspectCapabilitiesSafeAsync(services, entry.ScriptId, entry.CSharpSource);
        return RebuildEntry(entry, entry.ExperienceId, entry.FeatureText, entry.CSharpSource, caps, entry.HasUnsavedEdits);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Optional IBehaviorHost.ListMounted skipped.")]
    private static partial void Warn_Optional_IBehaviorHost_ListMounted_s(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Optional ISkill.Read skipped for {Value0}.")]
    private static partial void Warn_Optional_ISkill_Read_skipped_for(ILogger logger, Exception exception, string Value0);
    [LoggerMessage(Level = LogLevel.Warning, Message = "IBehaviorHost.InspectCapabilities failed for {scriptId}; using structural fallback.")]
    private static partial void Warn_IBehaviorHost_InspectCapabilities_fa(ILogger logger, Exception exception, string scriptId);
}
