using System.Globalization;
using DigitalBrain.Confirmation;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Behaviors;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Apps.Creator;

internal static partial class CreatorSkillExecutionDomain
{
    public static async Task<CreatorWorkspaceState> ExecuteBehaviorScenariosAsync(
        CreatorServices services, CreatorWorkspaceState state, CreatorRunScenarios request)
    {
        state = await CreatorSkillsDomain.EnsureBehaviorsLoadedAsync(services, state);
        var target = CreatorSkillsDomain.Blank(request.ScriptId) is { } explicitId
            ? CreatorSkillsDomain.FindBehavior(state, explicitId)
            : state.ActiveBehavior;
        var scriptId = CreatorSkillsDomain.Blank(request.ScriptId) ?? target?.ScriptId ?? CreatorBehaviorCatalog.DefaultRouterId;
        var featureText = request.FeatureText ?? target?.FeatureText ?? string.Empty;
        var csharpSource = request.CSharpSource ?? target?.CSharpSource ?? string.Empty;
        var capabilities = await CreatorSkillsDomain.InspectCapabilitiesSafeAsync(services, scriptId, csharpSource);
        var report = await CreatorBehaviorVerifier.RunAsync(scriptId, featureText, csharpSource, capabilities, logger: services.Log, roslynBridge: services.RoslynBridge);
        var nextState = target is not null
            ? state.UpsertBehavior(CreatorSkillsDomain.RebuildEntry(target, target.ExperienceId, featureText, csharpSource, capabilities, target.HasUnsavedEdits))
            : state;
        var passRate = report.TotalCount > 0 ? (double)report.PassedCount / report.TotalCount : 0.0;
        var status = string.Create(CultureInfo.InvariantCulture, $"{report.PassedCount}/{report.TotalCount} scenarios passed in {report.ElapsedMs:0.0}ms");
        return nextState with { LastScenarioRun = report, Transcript = report.Summary, Inspection = nextState.Inspection with { ScenarioPassRate = passRate }, Status = status };
    }

    public static async Task<CreatorWorkspaceState> ApproveSkillAsync(
        CreatorServices services, CreatorWorkspaceState state, CreatorApproveSkill request)
    {
        state = await CreatorSkillsDomain.EnsureBehaviorsLoadedAsync(services, state);
        var scriptId = CreatorSkillsDomain.Blank(request.ScriptId) ?? state.ActiveBehavior?.ScriptId;
        if (scriptId is null) { return state with { Status = "Select a skill to approve." }; }
        if (services.Skill(scriptId) is { } skill)
        {
            try
            {
                var outcome = await skill.ApprovePending();
                var refreshed = await CreatorSkillsDomain.RefreshBehaviorsAsync(services, state);
                return refreshed with
                {
                    PendingMountConsentPlanId = null,
                    PendingMountConsentScriptId = null,
                    Status = outcome.Mounted
                        ? $"Approved & mounted {scriptId} v{outcome.Version} ({CreatorSkillsDomain.ShortSha(outcome.Sha256)})"
                        : (outcome.Diagnostics.Length > 0 ? string.Join("; ", outcome.Diagnostics) : $"Could not approve {scriptId}."),
                };
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                Warn_ISkill_ApprovePending_failed_for_fal(services.Log, error, scriptId);
            }
        }
        return await HotMountBehaviorAsync(services, state, new CreatorHotMountBehavior(scriptId));
    }

    public static async Task<CreatorWorkspaceState> HotMountBehaviorAsync(
        CreatorServices services, CreatorWorkspaceState state, CreatorHotMountBehavior request)
    {
        state = await CreatorSkillsDomain.EnsureBehaviorsLoadedAsync(services, state);
        var scriptId = CreatorSkillsDomain.Blank(request.ScriptId) ?? state.ActiveBehavior?.ScriptId;
        if (scriptId is null || CreatorSkillsDomain.FindBehavior(state, scriptId) is not { } entry)
        {
            return state with { Status = "Select a behavior script to hot-mount." };
        }
        var experienceId = CreatorSkillsDomain.Blank(request.ExperienceId) ?? entry.ExperienceId;
        var caps = await CreatorSkillsDomain.InspectCapabilitiesSafeAsync(services, entry.ScriptId, entry.CSharpSource);
        var inspectedEntry = CreatorSkillsDomain.RebuildEntry(entry, experienceId, entry.FeatureText, entry.CSharpSource, caps, entry.HasUnsavedEdits);
        if (!caps.IsValid)
        {
            var err = caps.ValidationErrors.Length > 0 ? caps.ValidationErrors[0] : "Compilation or AST check failed.";
            return state.UpsertBehavior(inspectedEntry) with { Status = $"Cannot mount {entry.ScriptId}: {err}" };
        }
        if (services.IsNonPersonCaller()) { return await RequestMountConsentAsync(services, state, entry, inspectedEntry, caps); }
        if (services.BehaviorHost is not { } host)
        {
            return state.UpsertBehavior(inspectedEntry) with { Status = $"Behavior host unavailable in this brain for {entry.ScriptId}." };
        }
        return await MountIntoHostAsync(services, state, host, entry, inspectedEntry, caps, experienceId);
    }

    public static async Task<CreatorWorkspaceState?> UnmountBehaviorAsync(
        CreatorServices services, CreatorWorkspaceState state, CreatorUnmountBehavior request)
    {
        state = await CreatorSkillsDomain.EnsureBehaviorsLoadedAsync(services, state);
        var scriptId = CreatorSkillsDomain.Blank(request.ScriptId) ?? state.ActiveBehavior?.ScriptId;
        if (scriptId is null) { return null; }
        if (services.BehaviorHost is not { } host) { return state with { Status = $"Behavior host unavailable to unmount {scriptId}." }; }
        try
        {
            var removed = await host.Unmount(scriptId);
            var status = removed ? $"Unmounted {scriptId}" : $"{scriptId} was not mounted.";
            if (CreatorSkillsDomain.FindBehavior(state, scriptId) is { } entry)
            {
                return state.UpsertBehavior(entry with { IsMounted = false, MountStatus = null, MountedSha256 = null, LastError = null }) with { Status = status };
            }
            return state with { Status = status };
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_Could_not_unmount(services.Log, error, scriptId);
            return state with { Status = $"Could not unmount {scriptId}: {error.Message}" };
        }
    }

    public static (string[] Rights, string[] Signals) AggregateRightsAndSignals(CreatorWorkspaceState state, string[] scriptIds)
    {
        var set = new HashSet<string>(scriptIds, StringComparer.Ordinal);
        var entries = state.Behaviors.Where(b => set.Contains(b.ScriptId)).ToArray();
        return (
            entries.SelectMany(static e => e.ScopedContracts).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray(),
            entries.SelectMany(static e => e.SubscribedSignals).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray());
    }

    private static async Task<CreatorWorkspaceState> RequestMountConsentAsync(
        CreatorServices services, CreatorWorkspaceState state, CreatorBehaviorEntry entry, CreatorBehaviorEntry inspectedEntry, BehaviorCapabilities caps)
    {
        var planId = $"hot-mount:{entry.ScriptId}:{CreatorSkillsDomain.ShortSha(caps.Sha256)}";
        if (services.ConfirmationRequests is { } requests)
        {
            try
            {
                var rightsSummary = caps.ScopedContracts.Length > 0 ? string.Join(", ", caps.ScopedContracts) : "(no scoped contracts)";
                var signalsSummary = caps.SubscribedSignals.Length > 0 ? string.Join(", ", caps.SubscribedSignals) : "(no signal subscriptions)";
                var plan = new ConfirmationPlan(
                    planId, ConfirmationAction.Other, false, $"Hot-Mount behavior '{entry.ScriptId}'?",
                    $"SHA-256: {caps.Sha256}\nContracts: {rightsSummary}\nSignals: {signalsSummary}", "Hot-Mount", "Cancel", entry.ScriptId)
                { RequiresPerson = true, Kind = CreatorSkillsDomain.MountConsentKind, Subject = entry.ScriptId };
                _ = await requests.Request(plan);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                Warn_Optional_confirmation_request_skippe(services.Log, error, entry.ScriptId);
            }
        }
        return state.UpsertBehavior(inspectedEntry) with
        {
            PendingMountConsentPlanId = planId,
            PendingMountConsentScriptId = entry.ScriptId,
            Status = $"Owner consent required to hot-mount {entry.ScriptId} ({CreatorSkillsDomain.ShortSha(caps.Sha256)}).",
        };
    }

    private static async Task<CreatorWorkspaceState> MountIntoHostAsync(
        CreatorServices services, CreatorWorkspaceState state, IBehaviorHost host, CreatorBehaviorEntry entry,
        CreatorBehaviorEntry inspectedEntry, BehaviorCapabilities caps, string experienceId)
    {
        try
        {
            var nextVersion = await SyncSkillEvolutionAsync(services, entry);
            var mountResult = await host.Mount(entry.ScriptId, entry.CSharpSource, caps.Sha256, experienceId);
            if (!mountResult.Succeeded || mountResult.Manifest is null)
            {
                var err = mountResult.Errors.Length > 0 ? string.Join("; ", mountResult.Errors) : "Mount failed.";
                return state.UpsertBehavior(inspectedEntry with { LastError = err }) with { Status = $"Hot-mount failed for {entry.ScriptId}: {err}" };
            }
            var m = mountResult.Manifest;
            var mountedEntry = inspectedEntry with
            {
                IsMounted = true,
                MountStatus = m.Status,
                MountedSha256 = m.Sha256,
                LastError = m.LastError,
                ProcessedCount = m.ProcessedCount,
                HasUnsavedEdits = false,
                Version = nextVersion,
                PendingRevision = null,
            };
            return state.UpsertBehavior(mountedEntry) with { PendingMountConsentPlanId = null, PendingMountConsentScriptId = null, Status = $"Mounted {m.ScriptId} ({CreatorSkillsDomain.ShortSha(m.Sha256)})" };
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_Hot_mount_failed_for(services.Log, error, entry.ScriptId);
            return state.UpsertBehavior(inspectedEntry with { LastError = error.Message }) with { Status = $"Hot-mount failed for {entry.ScriptId}: {error.Message}" };
        }
    }

    private static async Task<int> SyncSkillEvolutionAsync(CreatorServices services, CreatorBehaviorEntry entry)
    {
        if (services.Skill(entry.ScriptId) is not { } skill) { return entry.Version; }
        try
        {
            var outcome = await skill.Evolve(new SkillEvolutionRequest(entry.CSharpSource, null, entry.DisplayName, AutoMountWhenVerified: true));
            return outcome.Mounted ? Math.Max(1, outcome.Version) : entry.Version;
        }
        catch (Exception skillError) when (skillError is not OperationCanceledException)
        {
            Warn_Optional_ISkill_Evolve_sync_skipped_(services.Log, skillError, entry.ScriptId);
            return entry.Version;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "ISkill.ApprovePending failed for {scriptId}; falling back to HotMountBehavior.")]
    private static partial void Warn_ISkill_ApprovePending_failed_for_fal(ILogger logger, Exception exception, string scriptId);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Optional confirmation request skipped for {Value0}.")]
    private static partial void Warn_Optional_confirmation_request_skippe(ILogger logger, Exception exception, string Value0);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Optional ISkill.Evolve sync skipped during HotMountBehavior for {Value0}.")]
    private static partial void Warn_Optional_ISkill_Evolve_sync_skipped_(ILogger logger, Exception exception, string Value0);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Hot-mount failed for {Value0}.")]
    private static partial void Warn_Hot_mount_failed_for(ILogger logger, Exception exception, string Value0);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not unmount {scriptId}.")]
    private static partial void Warn_Could_not_unmount(ILogger logger, Exception exception, string scriptId);
}
