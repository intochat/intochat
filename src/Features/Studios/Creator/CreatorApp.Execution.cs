using DigitalBrain;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Social;
using Microsoft.Extensions.Logging;
using UnitAliasPrimitive = IntoChat.OS.Host.Primitives.UnitAlias;

namespace IntoChat.OS.Apps.Creator;

public sealed partial class CreatorApp
{
    private async Task ExecuteUnitScenarioAsync(string alias, string? scenarioName)
    {
        if (!_running.TryAdd(alias, 0))
        {
            await Show(State with { Status = $"The scenarios of {alias} are already running." });
            return;
        }
        var transcript = await RunUnitScenarioSafeAsync(alias, scenarioName);
        await Show(State with
        {
            Inspection = State.Inspection with { ScenarioPassRate = CreatorStateSpaceInspector.ComputeTranscriptPassRate(transcript) ?? State.Inspection.ScenarioPassRate },
            Transcript = transcript,
            InspectorTab = "scenarios",
            Status = $"Ran the scenarios of {alias}",
        });
    }

    private async Task<string> RunUnitScenarioSafeAsync(string alias, string? scenarioName)
    {
        using var budget = new CancellationTokenSource(ScenarioBudget);
        try
        {
            return DebuggerReads is { } reads && await reads.Loaded(alias)
                ? await RunScenarios(alias, await CreatorInspectionDomain.FilesAsync(Services, State, alias), scenarioName, budget.Token)
                : $"{alias} is not a loaded unit.";
        }
        catch (OperationCanceledException) when (budget.IsCancellationRequested)
        {
            return $"✗ budget: the scenarios of {alias} did not finish within {ScenarioBudget.TotalSeconds:0.#}s";
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_A_scenario_run_that_fails_says_why_i(_logger, error);
            return $"The scenarios did not run: {error.Message}";
        }
        finally { _running.TryRemove(alias, out _); }
    }

    private async Task PublishUnitAsPostAsync(string alias)
    {
        try
        {
            var files = await CreatorInspectionDomain.FilesAsync(Services, State, alias);
            if (Posts is not { } posts) { await Show(State with { Status = $"Could not share {alias}: the post store is unavailable." }); return; }
            var draft = BuildUnitPostDraft(alias, files);
            await posts.Publish(draft);
            await Show(State with { Status = $"Shared {alias} as App-Post post-{alias}" });
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_Sharing_to_profile_is_optional_when_(_logger, error);
            await Show(State with { Status = $"Could not share {alias}: {error.Message}" });
        }
    }

    private PostDraft BuildUnitPostDraft(string alias, Dictionary<string, string> files)
    {
        var csSource = string.Join("\n\n", files.Where(kv => kv.Key.EndsWith(".cs", StringComparison.Ordinal)).OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Value));
        var summary = files.TryGetValue("spec.md", out var spec) && !string.IsNullOrWhiteSpace(spec) ? spec.Trim() : $"Shared unit {alias}";
        var brainId = State.Selected is { Kind: Selection.Node, Id: { Length: > 0 } nodeId } && nodeId.IndexOf('/', StringComparison.Ordinal) is > 0 and var slash
            ? nodeId[..slash] : TryBrainIdValue();
        var target = BrainId.IsValid(brainId) && UnitAliasPrimitive.TryParse(alias, out var parsed) ? parsed.StateNeuron(new BrainId(brainId)).ToString() : alias;
        var sharedFiles = files.OrderBy(static kv => kv.Key, StringComparer.Ordinal).Select(static kv => new SharedSourceFile(kv.Key, kv.Value)).ToArray();
        var template = files.Keys.Any(static p => p.EndsWith(".cs", StringComparison.Ordinal)) || string.IsNullOrWhiteSpace(csSource) ? null : csSource;
        return new PostDraft(summary, [], new AppDefinitionShare(alias, alias, sharedFiles),
            Id: $"post-{alias}", Title: alias, Audience: new Audience.Only([]), EmbeddedApps: [new("main", alias, alias, target)],
            CreatedAt: NowUtc(), TemplateSource: template);
    }

    private async Task ResolveApprovalAsync(string approvalId, bool approve)
    {
        var verb = approve ? "approve" : "reject";
        try
        {
            await ApplyApprovalDecisionAsync(approvalId, approve, verb);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            if (approve) { Warn_Approval_resolution_failed(_logger, error); } else { Warn_Reject_resolution_failed(_logger, error); }
            await Show(State with { Status = $"Could not {verb} {approvalId}: {error.Message}" });
        }
        await RefreshAsync();
    }

    private async Task ApplyApprovalDecisionAsync(string approvalId, bool approve, string verb)
    {
        if (ConfirmationInbox is not { } inbox)
        {
            await Show(State with { Status = $"Could not {verb} {approvalId}: confirmations inbox unavailable." });
            return;
        }
        await inbox.Resolve(approvalId, approve);
        var isPendingMount = string.Equals(approvalId, State.PendingMountConsentPlanId, StringComparison.Ordinal);
        if (approve && isPendingMount && State.PendingMountConsentScriptId is { Length: > 0 } scriptId)
        {
            await Show(State with { PendingMountConsentPlanId = null, PendingMountConsentScriptId = null, Status = $"Approved {approvalId}" });
            await HotMountBehavior(new CreatorHotMountBehavior(scriptId));
            return;
        }
        await Show(State with
        {
            PendingMountConsentPlanId = !approve && isPendingMount ? null : State.PendingMountConsentPlanId,
            PendingMountConsentScriptId = !approve && isPendingMount ? null : State.PendingMountConsentScriptId,
            Status = $"{(approve ? "Approved" : "Rejected")} {approvalId}",
        });
    }

    private async Task RevokeScriptGrantsAsync(string name)
    {
        try
        {
            var unmounted = BehaviorHost is { } host && await host.Unmount(name);
            var revoked = await RevokeIdentityScriptGrantsAsync(name);
            var status = (unmounted, revoked) switch
            {
                (true, > 0) => $"Unmounted script {name} and revoked {revoked} grant(s).",
                (true, 0) => $"Unmounted script {name}.",
                (false, > 0) => $"Revoked {revoked} grant(s) for script {name}.",
                _ => $"No active grants found for script {name}.",
            };
            await Show(State with { Status = status });
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_Revoking_grants_for_script_failed(_logger, error, name);
            await Show(State with { Status = $"Could not revoke {name}: {error.Message}" });
        }
    }

    private async Task<int> RevokeIdentityScriptGrantsAsync(string name)
    {
        if (_identity is null || TryBrainIdValue() is not { Length: > 0 } brainId) { return 0; }
        var appId = $"script.{name}";
        var grantee = $"app:{appId}";
        var active = await _identity.ListGrants(brainId);
        var revoked = 0;
        foreach (var grant in active.Where(g => string.Equals(g.Grantee, grantee, StringComparison.Ordinal) || string.Equals(g.AppId, appId, StringComparison.Ordinal)))
        {
            await _identity.RevokeAsOwner(brainId, grant.Id);
            revoked++;
        }
        return revoked;
    }

    private async Task OpenExportSkillPrefillAsync(string skillId)
    {
        var selected = State.SelectBehavior(skillId);
        if (selected != State) { await Show(selected); }
        await RefreshAsync();
        await OpenShareExperienceSheet(new CreatorOpenShareExperienceSheet(skillId));
    }
}
