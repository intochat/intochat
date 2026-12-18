/*
# Creator
Role: Developer
Shipped: true
Operations: open, select, trace, replay, scenario, share, run, approve, reject, revoke-script, select-behavior, new-behavior, edit-behavior-feature, edit-behavior-script, toggle-script-editor, run-scenarios, hot-mount, unmount-behavior, open-share-sheet, share-sheet-step, edit-share-field, publish-experience

Reactive C# Skills Studio (`ISkill` + `IBehaviorHost`), Plain-English Reqnroll `.feature` Verification Runner, and 3D Brain Topology / State-Space Studio.
Left: Segmented `My Skills` vs `Marketplace (N)` rail (`+ New`, search, `Needs Approval` / `Active Skills` / `Built-in (@ino)`), plus deep-linked graph nodes, units, and synapses.
Center: Flagship Skills Workbench (Hero KPI strip, Causal Wiring & Consent surface, `@ino` `ApprovalCard`, tabbed `Code (C#)` | `BDD Spec (.feature)` | `Split View`), 1-Step Marketplace Publish page, or full-bleed `BrainScene` / Accordant `StateGraphView`.
Right: 5-tab inspector on a `control.tabStrip` child (`State`, `Source`, `Signals`, `State Graph`, `Scenarios`) with `SettingsSection`/`SettingRow` and `ApprovalCard` gates.
*/
using System.Globalization;
using DigitalBrain;
using DigitalBrain.Confirmation;
using DigitalBrain.Neurons;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using DigitalBrain.Units;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Approvals;
using IntoChat.OS.Modules.Apps.Debugger;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Apps.Trace;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.UI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Orleans;

namespace IntoChat.OS.Apps.Creator;


// The owner approves or rejects a gated promotion or hot-mount consent here in person: the inspector's buttons are typed
// signals to this screen ("."), and this screen is an owner surface, so the confirmations inbox sees them present.
[DigitalBrain.Access.OwnerSurface]
[Neuron("app.creator"), Screen("app.creator", Title = "Creator", Icon = "cpu", Category = "Developer")]
public sealed partial class CreatorApp : AggregateScreen<CreatorWorkspaceState>, INavigatedTo<StudioNavArgs>, INavigatedFrom
{
    private const string ApprovalsKey = "approvals/index";

    public const int EdgeSignals = 20;
    public const int MaxHops = 2000;
    public const string AppName = ShippedApps.Creator;

    private readonly ILogger _logger;
    private readonly TimeProvider? _time;
    private readonly IIdentityClient? _identity;
    private readonly IGrainFactory? _grains;
    private readonly IntoChat.OS.Sandbox.Wire.IRoslynSandboxBridge? _roslynBridge;
    private readonly IntoChat.OS.Modules.AI.Resonance.BrainResonanceCoordinator? _resonance;
    private readonly TimeSpan[] _scenarioBudget;
    private readonly Func<string, IReadOnlyDictionary<string, string>, string?, CancellationToken, Task<string>>[] _scenarioRunner;
    private readonly HashSet<string> _running = new(StringComparer.Ordinal);

    [ActivatorUtilitiesConstructor]
    public CreatorApp(
        ILogger<CreatorApp> logger,
        TimeProvider? time = null,
        IIdentityClient? identity = null,
        IGrainFactory? grains = null,
        IntoChat.OS.Sandbox.Wire.IRoslynSandboxBridge? roslynBridge = null,
        IntoChat.OS.Modules.AI.Resonance.BrainResonanceCoordinator? resonance = null)
    {
        _logger = logger;
        _time = time;
        _identity = identity;
        _grains = grains;
        _roslynBridge = roslynBridge;
        _resonance = resonance;
        _scenarioBudget = [TimeSpan.FromSeconds(30)];
        _scenarioRunner = [NoScenarioRuns];
    }

    public TimeSpan ScenarioBudget
    {
        get => _scenarioBudget[0];
        set => _scenarioBudget[0] = value;
    }

    // The host's unit verifier runs the scenarios; a host without one says so.
    public Func<string, IReadOnlyDictionary<string, string>, string?, CancellationToken, Task<string>> RunScenarios
    {
        get => _scenarioRunner[0];
        set => _scenarioRunner[0] = value ?? NoScenarioRuns;
    }

    private static Task<string> NoScenarioRuns(string alias, IReadOnlyDictionary<string, string> files, string? scenario, CancellationToken ct)
        => Task.FromResult("Scenario runs are not available in this brain.");

    public static AppBundle Bundle => AppBundle.FromScreen<CreatorApp>(
        "creator",
        "4.0.0",
        description: "Plain-English Reqnroll .feature specification workbench, C# Brain.On<T>() behavior compiler & hot-mounter, and 3D brain topology studio.",
        operations:
        [
            new("open", "Show the behavior workbench or open a trace/node."),
            new("select", "Inspect a node, an edge, a pulse, or switch Studio view/tab."),
            new("trace", "Inspect a whole trace by its id."),
            new("replay", "Step the replay timeline: first, prev, toggle, next, last, a step index, or stop."),
            new("scenario", "Run a unit or behavior's scenarios and show the transcript."),
            new("share", "Publish the inspected unit as an interactive App-Post on your profile."),
            new("run", "Inspect an active change run pipeline and unified diff."),
            new("approve", "Approve and promote a pending change run or hot-mount consent."),
            new("reject", "Reject and abort a pending change run."),
            new("revoke-script", "Revoke grants for an external C# script."),
            new("select-behavior", "Select a built-in, mounted, saved, or draft behavior script in the workbench."),
            new("new-behavior", "Create a new plain-English .feature + C# behavior draft."),
            new("edit-behavior-feature", "Update the plain-English Gherkin .feature specification text."),
            new("edit-behavior-script", "Update the C# behavior script source and re-inspect AST capabilities."),
            new("toggle-script-editor", "Show or hide the inline C# behavior script editor."),
            new("run-scenarios", "Deterministically parse, compile, and run the active .feature scenarios."),
            new("hot-mount", "Compile, verify SHA-256, and hot-mount the behavior script to IBehaviorHost."),
            new("unmount-behavior", "Drain and unmount a mounted behavior script from IBehaviorHost."),
            new("open-share-sheet", "Open the Experience packaging and sharing sheet."),
            new("share-sheet-step", "Navigate steps or toggle included behaviors in ShareSheet."),
            new("edit-share-field", "Edit Experience ShareSheet metadata fields."),
            new("publish-experience", "Package and publish the skill bundle to posts and marketplace."),
            new("select-skill-tab", "Switch the active skill studio tab (code, spec, or split)."),
            new("approve-skill", "Approve and hot-mount a pending skill revision on ISkill."),
            new("set-sidebar-tab", "Switch Creator's sidebar between My Skills and Marketplace."),
            new("search-skills", "Filter skills or Marketplace skill packages by search query."),
            new("select-marketplace-skill", "Inspect a Marketplace skill package inside Creator."),
            new("install-marketplace-skill", "Review and install a Marketplace skill package into this brain."),
            new("uninstall-marketplace-skill", "Uninstall a Marketplace skill package from this brain."),
            new("pack-skill", "Export a verified .intochatskill bundle and EvalCertificate via ISkillPackager."),
            new("refresh-observatory", "Refresh BrainIntelligenceScorecard and EvalCertificate telemetry."),
        ],
        sideWidth: 340d);

    public new CreatorWorkspaceState State => base.State;

    public View Render() => PreviewView(State);

    protected override Node Render(CreatorWorkspaceState state)
        => CreatorView.RenderNode(
            state,
            state.ProjectedTopology,
            state.ProjectedApprovals,
            state.Inspection,
            state.ActiveTimelineHops,
            state.ProjectedSynapses,
            ActiveTransition,
            state.ProjectedDeployedUnits,
            new CreatorView.Children(
                Child<ITabStripControl, TabStripProps>,
                Child<ISliderControl, SliderProps>,
                Child<IQueryTableControl, QueryTableProps>,
                Child<ISearchBoxControl, SearchBoxProps>,
                IsAttached && Context.ClassOf("control.stepper") is not null ? Child<IStepperControl, StepperProps> : null));

    public async Task OnNavigatedTo(NavigationArrival<StudioNavArgs> arrival, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(arrival);
        if (TryParseExportSkillInput(arrival.Args?.TargetId) is { } exportSkillId)
        {
            await OpenExportSkillPrefillAsync(exportSkillId);
            return;
        }

        var next = State.ApplyArrival(arrival.Args);
        if (next != State)
        {
            await Show(next);
        }

        await RefreshAsync();
        await InspectAsync();
    }

    public Rule CanNavigateFrom(NavigationDeparture departure)
    {
        ArgumentNullException.ThrowIfNull(departure);
        bool inFlight;
        lock (_running)
        {
            inFlight = _running.Count > 0 || State.ScenarioInFlight;
        }

        return (State with { ScenarioInFlight = inFlight }).CanDepart(departure.Force);
    }

    public Task OnNavigatedFrom(NavigationDeparture departure, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(departure);
        return Task.CompletedTask;
    }

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken);

        await FollowChild<ITabStripControl, DigitalBrain.UI.Commands.SelectionChanged>(CreatorView.GraphModeKey);
        await FollowChild<ITabStripControl, DigitalBrain.UI.Commands.SelectionChanged>(CreatorView.ViewportKey);
        await FollowChild<ITabStripControl, DigitalBrain.UI.Commands.SelectionChanged>(CreatorView.InspectorTabsKey);
        await FollowChild<ITabStripControl, DigitalBrain.UI.Commands.SelectionChanged>(CreatorView.SkillTabsKey);
        if (Context.ClassOf("control.stepper") is not null)
        {
            await FollowChild<IStepperControl, DigitalBrain.UI.Commands.SelectionChanged>(CreatorView.ExportWizardStepperKey);
        }
        await FollowChild<ISliderControl, DigitalBrain.UI.Commands.ValueChanged>(CreatorView.ReplaySliderKey);
        await FollowChild<IQueryTableControl, DigitalBrain.UI.Commands.RowSelected>(CreatorView.InspectorSignalsKey);

        await RefreshAsync();
    }

    // The studio lens / graph mode, preview width, skill tab and inspector tab are tab strip children that own nothing: Creator holds them
    // and draws them as props.
    [DigitalBrain.Neurons.On]
    public async Task OnSelectionChanged(DigitalBrain.UI.Commands.SelectionChanged changed)
    {
        ArgumentNullException.ThrowIfNull(changed);
        switch (SignalChild)
        {
            case CreatorView.GraphModeKey:
                await ApplyDecisionAsync(State.SwitchCanvasMode(changed.Id));
                break;
            case CreatorView.ViewportKey:
                await Show(State.SetPreviewViewport(changed.Id));
                break;
            case CreatorView.InspectorTabsKey:
                await ApplyDecisionAsync(State.SelectInspectorTab(changed.Id));
                break;
            case CreatorView.SkillTabsKey:
                await Show(State.SetSkillTab(changed.Id));
                break;
            case CreatorView.ExportWizardStepperKey:
                if (int.TryParse(changed.Id.Replace("step-", "", StringComparison.Ordinal), NumberStyles.Integer, CultureInfo.InvariantCulture, out var step)
                    && step is >= 1 and <= 3)
                {
                    await Show(State with { ShareSheet = State.ShareSheet with { Step = step } });
                }
                break;
        }
    }

    // The replay slider draws Creator's cursor: step n of the timeline is value n. Letting go moves the cursor to that step.
    [DigitalBrain.Neurons.On]
    public async Task OnReplayScrubbed(DigitalBrain.UI.Commands.ValueChanged changed)
    {
        ArgumentNullException.ThrowIfNull(changed);
        var steps = ReplayScript.Steps(State.ActiveTimelineHops);
        if (steps.Length == 0)
        {
            return;
        }

        var index = Math.Clamp((long)Math.Round(changed.Value) - 1L, 0L, steps.Length - 1L);
        if (State.ReplayCursor != index)
        {
            await ApplyDecisionAsync(State.StepTimeline(index.ToString(CultureInfo.InvariantCulture), steps.Length));
        }
    }

    // A row of the signals table is a journal sequence: a timeline hop steps the cursor to it; an edge signal of another trace opens it.
    [DigitalBrain.Neurons.On]
    public async Task OnSignalRowSelected(DigitalBrain.UI.Commands.RowSelected selected)
    {
        ArgumentNullException.ThrowIfNull(selected);
        if (!long.TryParse(selected.RowId, NumberStyles.None, CultureInfo.InvariantCulture, out var sequence))
        {
            return;
        }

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

        if (State.Inspection is { Kind: Selection.Edge } edge
            && Array.Find(edge.Signals, s => s.Sequence == sequence) is { TraceId: { Length: > 0 } traceId })
        {
            await Trace(new CreatorTrace(traceId));
        }
    }

    [DigitalBrain.Neurons.On]
    public async Task Open(CreatorOpen request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (TryParseExportSkillInput(request.Input) is { } exportSkillId)
        {
            await OpenExportSkillPrefillAsync(exportSkillId);
            return;
        }

        var next = State.OpenInput(request.Input);
        if (next != State)
        {
            await Show(next);
        }

        await RefreshAsync();
        await InspectAsync();
    }

    private const string ExportSkillPrefix = "export-skill:";

    private static string? TryParseExportSkillInput(string? rawInput)
    {
        if (string.IsNullOrWhiteSpace(rawInput))
        {
            return null;
        }

        var trimmed = rawInput.Trim();
        if (!trimmed.StartsWith(ExportSkillPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var skillId = trimmed[ExportSkillPrefix.Length..].Trim();
        return skillId.Length > 0 ? skillId : null;
    }

    private async Task OpenExportSkillPrefillAsync(string skillId)
    {
        var selected = State.SelectBehavior(skillId);
        if (selected != State)
        {
            await Show(selected);
        }

        await RefreshAsync();
        await OpenShareExperienceSheet(new CreatorOpenShareExperienceSheet(skillId));
    }

    [DigitalBrain.Neurons.On]
    public async Task Select(CreatorSelect request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var raw = Blank(request.Value) ?? Blank(request.Key);
        if (string.Equals(raw, CreatorView.ToggleStateGraphTarget, StringComparison.Ordinal))
        {
            await Show(State.ToggleStateGraph());
            return;
        }

        if (raw is not null && raw.StartsWith("behavior:", StringComparison.Ordinal))
        {
            await SelectBehavior(new CreatorSelectBehavior(raw["behavior:".Length..]));
            return;
        }

        if (raw is not null && raw.StartsWith("mode:", StringComparison.Ordinal))
        {
            await ApplyDecisionAsync(State.SwitchCanvasMode(raw["mode:".Length..]));
            return;
        }

        if (raw is not null && raw.StartsWith("tab:", StringComparison.Ordinal))
        {
            await ApplyDecisionAsync(State.SelectInspectorTab(raw["tab:".Length..]));
            return;
        }

        if (raw is not null && raw.StartsWith("file:", StringComparison.Ordinal))
        {
            await Show(State.SetSourceFile(raw["file:".Length..]));
            return;
        }

        if (raw is not null && raw.StartsWith("viewport:", StringComparison.Ordinal))
        {
            await Show(State.SetPreviewViewport(raw["viewport:".Length..]));
            return;
        }

        var selection = Selection.Parse(raw);
        if (State.ProjectedTopology.Nodes.Count == 0)
        {
            await RefreshAsync();
        }

        if (selection is not null && !CreatorInspectionDomain.Known(
            State.ProjectedTopology,
            State.ProjectedSynapses,
            State.ProjectedDeployedUnits,
            selection))
        {
            await Show(State with
            {
                Selected = selection,
                ShowTopologyLens = true,
                Transcript = null,
                Inspection = new Inspection(selection.Kind, selection.Id)
                {
                    Notice = "Not in the brain graph.",
                    Hops = State.ActiveTimelineHops,
                },
            });
            return;
        }

        if (selection is null)
        {
            await Show(State.ClearSelection());
            return;
        }

        await Show(State.SelectSelection(selection, State.ActiveTimelineHops.Length));
        await InspectAsync();
    }

    [DigitalBrain.Neurons.On]
    public Task Trace(CreatorTrace request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Blank(request.TraceId) is { } traceId
            ? Select(new CreatorSelect(BrainGraph.PulseKey(traceId)))
            : Task.CompletedTask;
    }

    [DigitalBrain.Neurons.On]
    public async Task Replay(CreatorReplay request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var stepCount = ReplayScript.Steps(State.ActiveTimelineHops).Length;
        await Show(State.StepReplay(request.Cursor, stepCount));
    }

    [DigitalBrain.Neurons.On]
    public async Task Scenario(CreatorScenario request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var behaviorMatch = Blank(request.Alias) is { } reqAlias
            ? Array.Find(State.Behaviors, b => string.Equals(b.ScriptId, reqAlias, StringComparison.Ordinal))
            : null;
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

        bool alreadyRunning;
        lock (_running)
        {
            alreadyRunning = !_running.Add(alias);
        }

        if (alreadyRunning)
        {
            await Show(State with { Status = $"The scenarios of {alias} are already running." });
            return;
        }

        string transcript;
        using var budget = new CancellationTokenSource(ScenarioBudget);
        try
        {
            transcript = DebuggerReads is { } reads && await reads.Loaded(alias)
                ? await RunScenarios(alias, await CreatorInspectionDomain.FilesAsync(InspectionContext(State), alias), Blank(request.Name), budget.Token)
                : $"{alias} is not a loaded unit.";
        }
        catch (OperationCanceledException) when (budget.IsCancellationRequested)
        {
            transcript = $"✗ budget: the scenarios of {alias} did not finish within {ScenarioBudget.TotalSeconds:0.#}s";
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_A_scenario_run_that_fails_says_why_i(_logger, error);
            transcript = $"The scenarios did not run: {error.Message}";
        }
        finally
        {
            lock (_running) { _running.Remove(alias); }
        }

        await Show(State with
        {
            Inspection = State.Inspection with
            {
                ScenarioPassRate = CreatorStateSpaceInspector.ComputeTranscriptPassRate(transcript) ?? State.Inspection.ScenarioPassRate,
            },
            Transcript = transcript,
            InspectorTab = "scenarios",
            Status = $"Ran the scenarios of {alias}",
        });
    }

    [DigitalBrain.Neurons.On]
    public async Task Share(CreatorShare request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if ((Blank(request.Alias) ?? SelectedAlias()) is not { } alias)
        {
            await Show(State with { Status = "Select a unit to share." });
            return;
        }

        try
        {
            var files = await CreatorInspectionDomain.FilesAsync(InspectionContext(State), alias);
            var csSource = string.Join("\n\n", files
                .Where(kv => kv.Key.EndsWith(".cs", StringComparison.Ordinal))
                .OrderBy(kv => kv.Key, StringComparer.Ordinal)
                .Select(kv => kv.Value));
            var summary = files.TryGetValue("spec.md", out var spec) && !string.IsNullOrWhiteSpace(spec)
                ? spec.Trim()
                : $"Shared unit {alias}";
            var brainId = State.Selected is { Kind: Selection.Node, Id: { Length: > 0 } nodeId }
                && nodeId.IndexOf('/', StringComparison.Ordinal) is > 0 and var slash
                ? nodeId[..slash]
                : TryBrainIdValue();
            var embeddedTarget = BrainId.IsValid(brainId) && IntoChat.OS.Host.Primitives.UnitAlias.TryParse(alias, out var parsedAlias)
                ? parsedAlias.StateNeuron(new BrainId(brainId)).ToString()
                : alias;
            if (Posts is not { } posts)
            {
                await Show(State with { Status = $"Could not share {alias}: the post store is unavailable." });
                return;
            }

            await posts.Publish(new IntoChat.OS.Modules.Apps.Social.PostDraft(
                summary,
                [],
                new IntoChat.OS.Modules.Apps.Social.AppDefinitionShare(
                    alias,
                    alias,
                    [.. files.OrderBy(static kv => kv.Key, StringComparer.Ordinal).Select(static kv => new IntoChat.OS.Modules.Apps.Social.SharedSourceFile(kv.Key, kv.Value))]),
                Id: $"post-{alias}",
                Title: alias,
                Audience: new Audience.Only([]),
                EmbeddedApps: [new("main", alias, alias, embeddedTarget)],
                CreatedAt: NowUtc(),
                TemplateSource: files.Keys.Any(static path => path.EndsWith(".cs", StringComparison.Ordinal)) || string.IsNullOrWhiteSpace(csSource) ? null : csSource));
            await Show(State with { Status = $"Shared {alias} as App-Post post-{alias}" });
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_Sharing_to_profile_is_optional_when_(_logger, error);
            await Show(State with { Status = $"Could not share {alias}: {error.Message}" });
        }
    }

    [DigitalBrain.Neurons.On]
    public async Task Run(CreatorRun request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Blank(request.RunId) is { } runId)
        {
            await Show(State.SelectRun(runId));
        }

        await RefreshAsync();
        await InspectAsync();
    }

    [DigitalBrain.Neurons.On]
    public async Task Approve(CreatorApprove request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var approvalId = Blank(request.ApprovalId) ?? State.ProjectedApprovals.FirstOrDefault()?.PlanId;
        if (approvalId is null) { return; }

        try
        {
            if (ConfirmationInbox is not { } inbox)
            {
                await Show(State with { Status = $"Could not approve {approvalId}: confirmations inbox unavailable." });
                return;
            }

            await inbox.Resolve(approvalId, true);
            if (string.Equals(approvalId, State.PendingMountConsentPlanId, StringComparison.Ordinal)
                && State.PendingMountConsentScriptId is { Length: > 0 } pendingScriptId)
            {
                await Show(State with
                {
                    PendingMountConsentPlanId = null,
                    PendingMountConsentScriptId = null,
                    Status = $"Approved {approvalId}",
                });
                await HotMountBehavior(new CreatorHotMountBehavior(pendingScriptId));
                return;
            }

            await Show(State with { Status = $"Approved {approvalId}" });
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_Approval_resolution_failed(_logger, error);
            await Show(State with { Status = $"Could not approve {approvalId}: {error.Message}" });
        }

        await RefreshAsync();
    }

    [DigitalBrain.Neurons.On]
    public async Task Reject(CreatorReject request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var approvalId = Blank(request.ApprovalId) ?? State.ProjectedApprovals.FirstOrDefault()?.PlanId;
        if (approvalId is null) { return; }

        try
        {
            if (ConfirmationInbox is not { } inbox)
            {
                await Show(State with { Status = $"Could not reject {approvalId}: confirmations inbox unavailable." });
                return;
            }

            await inbox.Resolve(approvalId, false);
            var isPendingMount = string.Equals(approvalId, State.PendingMountConsentPlanId, StringComparison.Ordinal);
            await Show(State with
            {
                PendingMountConsentPlanId = isPendingMount ? null : State.PendingMountConsentPlanId,
                PendingMountConsentScriptId = isPendingMount ? null : State.PendingMountConsentScriptId,
                Status = $"Rejected {approvalId}",
            });
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_Reject_resolution_failed(_logger, error);
            await Show(State with { Status = $"Could not reject {approvalId}: {error.Message}" });
        }

        await RefreshAsync();
    }

    [DigitalBrain.Neurons.On]
    public async Task RevokeScript(CreatorRevokeScript request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Blank(request.Name) is not { } name)
        {
            await Show(State with { Status = "Choose a script to revoke." });
            return;
        }

        if (_identity is not { } identity && BehaviorHost is null)
        {
            await Show(State with { Status = $"Could not revoke {name}: identity service is unavailable." });
            return;
        }

        try
        {
            var unmounted = false;
            if (BehaviorHost is { } host)
            {
                unmounted = await host.Unmount(name);
            }

            var revokedCount = 0;
            if (_identity is not null && TryBrainIdValue() is { Length: > 0 } brainId)
            {
                var appId = $"script.{name}";
                var grantee = $"app:{appId}";
                var active = await _identity.ListGrants(brainId);
                var matching = active
                    .Where(g => string.Equals(g.Grantee, grantee, StringComparison.Ordinal)
                        || string.Equals(g.AppId, appId, StringComparison.Ordinal))
                    .ToArray();

                foreach (var grant in matching)
                {
                    await _identity.RevokeAsOwner(brainId, grant.Id);
                    revokedCount++;
                }
            }

            var status = (unmounted, revokedCount) switch
            {
                (true, > 0) => $"Unmounted script {name} and revoked {revokedCount} grant(s).",
                (true, 0) => $"Unmounted script {name}.",
                (false, > 0) => $"Revoked {revokedCount} grant(s) for script {name}.",
                _ => $"No active grants found for script {name}.",
            };
            await Show(State with { Status = status });
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_Revoking_grants_for_script_failed(_logger, error, name);
            await Show(State with { Status = $"Could not revoke {name}: {error.Message}" });
        }

        await RefreshAsync();
    }


    [LoggerMessage(Level = LogLevel.Warning, Message = "A scenario run that fails says why in its transcript.")]
    private static partial void Warn_A_scenario_run_that_fails_says_why_i(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Sharing to profile is optional when the profile neuron is not registered.")]
    private static partial void Warn_Sharing_to_profile_is_optional_when_(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Approval resolution failed.")]
    private static partial void Warn_Approval_resolution_failed(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Reject resolution failed.")]
    private static partial void Warn_Reject_resolution_failed(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Revoking grants for script '{name}' failed.")]
    private static partial void Warn_Revoking_grants_for_script_failed(ILogger logger, Exception exception, string name);
}
