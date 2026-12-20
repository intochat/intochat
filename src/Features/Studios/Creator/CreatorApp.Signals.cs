using System.Globalization;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using IntoChat.OS.Modules.Apps;

namespace IntoChat.OS.Apps.Creator;

public sealed partial class CreatorApp
{
    [On]
    public async Task OnSelectionChanged(DigitalBrain.UI.Commands.SelectionChanged changed)
    {
        ArgumentNullException.ThrowIfNull(changed);
        switch (SignalChild)
        {
            case CreatorView.GraphModeKey: await ApplyDecisionAsync(State.SwitchCanvasMode(changed.Id)); break;
            case CreatorView.ViewportKey: await Show(State.SetPreviewViewport(changed.Id)); break;
            case CreatorView.InspectorTabsKey: await ApplyDecisionAsync(State.SelectInspectorTab(changed.Id)); break;
            case CreatorView.SkillTabsKey: await Show(State.SetSkillTab(changed.Id)); break;
            case CreatorView.ExportWizardStepperKey:
                if (int.TryParse(changed.Id.Replace("step-", "", StringComparison.Ordinal), NumberStyles.Integer, CultureInfo.InvariantCulture, out var step) && step is >= 1 and <= 3)
                {
                    await Show(State with { ShareSheet = State.ShareSheet with { Step = step } });
                }
                break;
        }
    }

    [On]
    public async Task OnReplayScrubbed(DigitalBrain.UI.Commands.ValueChanged changed)
    {
        ArgumentNullException.ThrowIfNull(changed);
        var steps = ReplayScript.Steps(State.ActiveTimelineHops);
        if (steps.Length == 0) { return; }
        var index = Math.Clamp((long)Math.Round(changed.Value) - 1L, 0L, steps.Length - 1L);
        if (State.ReplayCursor != index)
        {
            await ApplyDecisionAsync(State.StepTimeline(index.ToString(CultureInfo.InvariantCulture), steps.Length));
        }
    }

    [On]
    public async Task OnSignalRowSelected(DigitalBrain.UI.Commands.RowSelected selected)
    {
        ArgumentNullException.ThrowIfNull(selected);
        if (!long.TryParse(selected.RowId, NumberStyles.None, CultureInfo.InvariantCulture, out var sequence)) { return; }
        var steps = ReplayScript.Steps(State.ActiveTimelineHops);
        var stepIndex = Array.FindIndex(steps, s => s.Sequence == sequence);
        if (stepIndex >= 0)
        {
            if (State.ReplayCursor != stepIndex)
            {
                await ApplyDecisionAsync(State.StepTimeline(stepIndex.ToString(CultureInfo.InvariantCulture), steps.Length));
            }
            return;
        }
        if (State.Inspection is { Kind: Selection.Edge } edge && Array.Find(edge.Signals, s => s.Sequence == sequence) is { TraceId: { Length: > 0 } traceId })
        {
            await Trace(new CreatorTrace(traceId));
        }
    }

    [On]
    public async Task Open(CreatorOpen request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (TryParseExportSkillInput(request.Input) is { } exportSkillId)
        {
            await OpenExportSkillPrefillAsync(exportSkillId);
            return;
        }
        var next = State.OpenInput(request.Input);
        if (next != State) { await Show(next); }
        await RefreshAsync();
        await InspectAsync();
    }

    [On]
    public async Task Select(CreatorSelect request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var raw = Blank(request.Value) ?? Blank(request.Key);
        if (await TryHandleSelectShortcutAsync(raw)) { return; }

        var selection = Selection.Parse(raw);
        if (State.ProjectedTopology.Nodes.Count == 0) { await RefreshAsync(); }
        if (selection is not null && !CreatorInspectionDomain.Known(State.ProjectedTopology, State.ProjectedSynapses, State.ProjectedDeployedUnits, selection))
        {
            await Show(State with
            {
                Selected = selection,
                ShowTopologyLens = true,
                Transcript = null,
                Inspection = new Inspection(selection.Kind, selection.Id) { Notice = "Not in the brain graph.", Hops = State.ActiveTimelineHops },
            });
            return;
        }
        if (selection is null) { await Show(State.ClearSelection()); return; }
        await Show(State.SelectSelection(selection, State.ActiveTimelineHops.Length));
        await InspectAsync();
    }

    [On]
    public Task Trace(CreatorTrace request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Blank(request.TraceId) is { } traceId ? Select(new CreatorSelect(BrainGraph.PulseKey(traceId))) : Task.CompletedTask;
    }

    [On]
    public async Task Replay(CreatorReplay request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var stepCount = ReplayScript.Steps(State.ActiveTimelineHops).Length;
        await Show(State.StepReplay(request.Cursor, stepCount));
    }

    [On]
    public async Task Scenario(CreatorScenario request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var behaviorMatch = Blank(request.Alias) is { } reqAlias
            ? Array.Find(State.Behaviors, b => string.Equals(b.ScriptId, reqAlias, StringComparison.Ordinal)) : null;
        if (behaviorMatch is not null && RunScenarios == NoScenarioRuns)
        {
            await ExecuteBehaviorScenarios(new CreatorRunScenarios(behaviorMatch.ScriptId));
            return;
        }
        if ((Blank(request.Alias) ?? SelectedAlias()) is not { } alias)
        {
            if (State.Selected is null && State.ActiveBehavior is { } active && RunScenarios == NoScenarioRuns)
            {
                await ExecuteBehaviorScenarios(new CreatorRunScenarios(active.ScriptId));
                return;
            }
            await ApplyDecisionAsync(State.ValidateUnitSelection());
            return;
        }
        await ExecuteUnitScenarioAsync(alias, Blank(request.Name));
    }

    [On]
    public async Task Share(CreatorShare request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if ((Blank(request.Alias) ?? SelectedAlias()) is not { } alias)
        {
            await Show(State with { Status = "Select a unit to share." });
            return;
        }
        await PublishUnitAsPostAsync(alias);
    }

    [On]
    public async Task Run(CreatorRun request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Blank(request.RunId) is { } runId) { await Show(State.SelectRun(runId)); }
        await RefreshAsync();
        await InspectAsync();
    }

    [On]
    public async Task Approve(CreatorApprove request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var approvalId = Blank(request.ApprovalId) ?? State.ProjectedApprovals.FirstOrDefault()?.PlanId;
        if (approvalId is null) { return; }
        await ResolveApprovalAsync(approvalId, approve: true);
    }

    [On]
    public async Task Reject(CreatorReject request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var approvalId = Blank(request.ApprovalId) ?? State.ProjectedApprovals.FirstOrDefault()?.PlanId;
        if (approvalId is null) { return; }
        await ResolveApprovalAsync(approvalId, approve: false);
    }

    [On]
    public async Task RevokeScript(CreatorRevokeScript request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Blank(request.Name) is not { } name) { await Show(State with { Status = "Choose a script to revoke." }); return; }
        if (_identity is null && BehaviorHost is null)
        {
            await Show(State with { Status = $"Could not revoke {name}: identity service is unavailable." });
            return;
        }
        await RevokeScriptGrantsAsync(name);
        await RefreshAsync();
    }

    private async Task<bool> TryHandleSelectShortcutAsync(string? raw)
    {
        if (string.Equals(raw, CreatorView.ToggleStateGraphTarget, StringComparison.Ordinal)) { await Show(State.ToggleStateGraph()); return true; }
        if (raw is null) { return false; }
        if (raw.StartsWith("behavior:", StringComparison.Ordinal)) { await SelectBehavior(new CreatorSelectBehavior(raw["behavior:".Length..])); return true; }
        if (raw.StartsWith("mode:", StringComparison.Ordinal)) { await ApplyDecisionAsync(State.SwitchCanvasMode(raw["mode:".Length..])); return true; }
        if (raw.StartsWith("tab:", StringComparison.Ordinal)) { await ApplyDecisionAsync(State.SelectInspectorTab(raw["tab:".Length..])); return true; }
        if (raw.StartsWith("file:", StringComparison.Ordinal)) { await Show(State.SetSourceFile(raw["file:".Length..])); return true; }
        if (raw.StartsWith("viewport:", StringComparison.Ordinal)) { await Show(State.SetPreviewViewport(raw["viewport:".Length..])); return true; }
        return false;
    }

    private static string? TryParseExportSkillInput(string? rawInput)
    {
        var trimmed = rawInput?.Trim();
        if (string.IsNullOrEmpty(trimmed) || !trimmed.StartsWith(ExportSkillPrefix, StringComparison.OrdinalIgnoreCase)) { return null; }
        var skillId = trimmed[ExportSkillPrefix.Length..].Trim();
        return skillId.Length > 0 ? skillId : null;
    }
}
