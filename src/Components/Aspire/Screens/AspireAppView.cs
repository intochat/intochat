using System.Globalization;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.Aspire.Screens;

internal static class AspireAppView
{
    public static Node RenderShell(AspireAppState state, Rejected? lastRejection, string transition)
    {
        ArgumentNullException.ThrowIfNull(state);
        var obs = state.Observatory;
        var (osAState, osBState) = AspireObservatorySnapshot.ParseReplicaPair(obs.ReplicaStatus, obs.ActiveReplica);
        var toolbarStack = BuildToolbarStack(state, obs, osAState, osBState, lastRejection);
        var body = state.IsConfiguredEndpoint
            ? WebBrowser(state.CurrentUrl, "Aspire Dashboard", key: "aspire-browser", height: 920, automationName: "Aspire Dashboard", chrome: "frameless")
            : RenderUnconfiguredObservatory(state, obs, osAState, osBState);

        return AppShell("aspire-shell", sidebar: null, body: body, toolbar: toolbarStack, inspector: null,
            automationName: "Aspire Dashboard", transition: transition, edgeToEdge: state.IsConfiguredEndpoint,
            externalUrl: state.IsConfiguredEndpoint ? state.CurrentUrl : "");
    }

    private static Node BuildToolbarStack(AspireAppState state, AspireObservatorySnapshot obs, string osA, string osB, Rejected? lastRejection)
    {
        var toolbar = BuildMainToolbar(state, lastRejection);
        var navRow = BuildNavRow(state);
        var obsBar = BuildObservatoryBar(state, obs, osA, osB);
        if (!(state.ShowConnectBar && state.IsConfiguredEndpoint)) { return VStack(Space.Xs, toolbar, navRow, obsBar); }
        var connectBar = HStack(Space.Sm,
            TextField("Aspire Dashboard URL", AspireAppState.DefaultBaseUrl).Key("aspire:url-input").Value(state.BaseUrl).Sends(new AspireConnect()),
            GhostButton("Close").Key("aspire:close-connect").Small().Sends(new AspireToggleConnect()));
        return VStack(Space.Xs, toolbar, navRow, obsBar, connectBar);
    }

    private static Node BuildMainToolbar(AspireAppState state, Rejected? lastRejection)
    {
        var status = lastRejection is not null
            ? StatusPill(StatusKind.Error, string.Join(", ", lastRejection.Rules))
            : StatusPill(state.IsConfiguredEndpoint ? StatusKind.Done : StatusKind.Idle, state.EndpointBadge);
        return AdaptiveToolbar("Aspire Observatory", subtitle: state.Status, actions:
        [
            status,
            GhostButton("Open in Browser").Key("aspire:open-external").Small().Sends(new AspireOpenExternal()).ToNode(),
            GhostButton("Endpoint", Icons.Sliders).Key("aspire:toggle-connect").Small().Sends(new AspireToggleConnect()).ToNode(),
            Button("Reload", Icons.RefreshCw).Key("aspire:reload").Small().Sends(new AspireReload()).ToNode(),
        ], maxVisibleActions: 4, automationName: "Aspire toolbar actions");
    }

    private static Node BuildNavRow(AspireAppState state)
    {
        Node?[] crumbs =
        [
            GhostButton("Aspire", "activity").Key("aspire:crumb-root").Small()
                .Sends(NavigateToCommand(new BrowserNavArgs(Section: "resources"), fromNeuron: "app.aspire", transition: ViewTransition.FadeThrough)).ToNode(),
            GhostButton(AspireAppState.FormatSectionLabel(state.Section)).Key("aspire:crumb-section").Small().Sends(new AspireSelectSection(state.Section)).ToNode(),
            state.TraceId is { Length: > 0 } tid ? new TagPill($"Trace {AspireAppState.ShortTrace(tid)}", "accent", "git-branch") : null,
        ];
        Node[] sectionPills =
        [
            BuildSectionPill("resources", "Resources", state.Section), BuildSectionPill("traces", "Traces", state.Section),
            BuildSectionPill("structuredlogs", "Structured Logs", state.Section), BuildSectionPill("consolelogs", "Console", state.Section),
            BuildSectionPill("metrics", "Metrics", state.Section),
        ];
        return HStack(Space.Sm, Breadcrumb([.. crumbs]), FlexSpacer(), OverflowSafeActionRow(sectionPills, maxVisible: 5, automationName: "Aspire sections"));
    }

    private static Node BuildObservatoryBar(AspireAppState state, AspireObservatorySnapshot obs, string osAState, string osBState)
    {
        var pinLabel = obs.PinVaultTotalCount > 0 ? string.Create(CultureInfo.InvariantCulture, $"pin-vault: {obs.PinVaultStatus} ({obs.PinVaultUnlockedCount}/{obs.PinVaultTotalCount})") : $"pin-vault: {obs.PinVaultStatus}";
        return HStack(Space.Xs,
            StatusPill(obs.PromotedRuleCount > 0 || obs.KnotCount > 0 ? StatusKind.Done : StatusKind.Idle, string.Create(CultureInfo.InvariantCulture, $"GI · S1 {obs.System1OffloadPercent:0.#}% · D_B {obs.FractalDimension:0.##} · {obs.PromotedRuleCount} rules · {obs.KnotCount} knots")),
            StatusPill(ReplicaStatusKind(osAState), $"os-a: {osAState}"),
            StatusPill(ReplicaStatusKind(osBState), $"os-b: {osBState}"),
            StatusPill(PinVaultStatusKind(obs.PinVaultStatus), pinLabel),
            StatusPill(obs.PoolConnected ? (obs.ActiveCompartments > 0 ? StatusKind.Working : StatusKind.Done) : StatusKind.Idle, obs.PoolLimitFormatted()),
            StatusPill(obs.CiRunnersReachable ? (obs.CiRunnersPaused ? StatusKind.NeedsYou : (obs.CiRunnersActivePods > 0 ? StatusKind.Working : StatusKind.Done)) : StatusKind.Idle, obs.CiRunnersFormatted()),
            StatusPill(obs.CompiledVennHeadCount > 0 ? StatusKind.Done : StatusKind.Idle, string.Create(CultureInfo.InvariantCulture, $"Venn · {obs.CompiledVennHeadCount} heads · v{obs.LatestAutoCompileVersion} · {(obs.RecentGiReceipts ?? []).Length} receipts")),
            FlexSpacer(),
            BuildRollStatusPill(state.LastRollKernelStatus),
            OverflowSafeActionRow(BuildObservatoryActions(obs), maxVisible: 4, automationName: "Observatory actions"));
    }

    private static Node? BuildRollStatusPill(string? rollStatus)
        => rollStatus is not { Length: > 0 } ? null
            : StatusPill(rollStatus.StartsWith("Rolled", StringComparison.Ordinal) ? StatusKind.Done
                : (rollStatus.StartsWith("Denied", StringComparison.Ordinal) || rollStatus.StartsWith("Failed", StringComparison.Ordinal) ? StatusKind.Error : StatusKind.Working), rollStatus);

    private static Node[] BuildObservatoryActions(AspireObservatorySnapshot obs) =>
    [
        GhostButton("Refresh Stats", Icons.Sparkles).Key("aspire:refresh-observatory").Small().Sends(new AspireRefreshObservatory()).ToNode(),
        obs.CiRunnersPaused
            ? GhostButton("Resume CI", "play").Key("aspire:ci-resume").Small().Sends(new AspireResumeCiRunners()).ToNode()
            : GhostButton("Pause CI", "pause").Key("aspire:ci-pause").Small().Sends(new AspirePauseCiRunners("operator_pause")).ToNode(),
        GhostButton("Unlock CI (pin-vault)", Icons.KeyRound).Key("aspire:ci-unlock").Small().Sends(new AspireUnlockCiRunners()).ToNode(),
        Button("roll-kernel", Icons.RefreshCw).Key("aspire:roll-kernel").Small().Sends(new AspireRollKernel(AspireApp.ResolveDefaultRollKernelTarget(obs))).ToNode(),
    ];

    private static Node RenderUnconfiguredObservatory(AspireAppState state, AspireObservatorySnapshot obs, string osAState, string osBState)
    {
        var giSummary = string.Create(CultureInfo.InvariantCulture, $"S1 {obs.System1OffloadPercent:0.#}% · D_B {obs.FractalDimension:0.##} · {obs.PromotedRuleCount} rule(s) · {obs.KnotCount} knot(s) · {obs.MeanGateLatencyMs:0.##} ms");
        var pinSummary = obs.PinVaultTotalCount > 0 ? string.Create(CultureInfo.InvariantCulture, $"{obs.PinVaultStatus} ({obs.PinVaultUnlockedCount}/{obs.PinVaultTotalCount})") : obs.PinVaultStatus;
        var targetSummary = state.TraceId is { Length: > 0 } tid ? $"{AspireAppState.FormatSectionLabel(state.Section)} · Trace {AspireAppState.ShortTrace(tid)}" : AspireAppState.FormatSectionLabel(state.Section);
        var setupCard = Card("Connect .NET Aspire Dashboard", "No external Aspire Dashboard URL is configured. Enter your http:// or https:// Aspire endpoint below, or monitor live Sovereign Kernel Observatory telemetry.")
            .Style(OsMixStyles.Card())[
            VStack(Space.Md,
                ErrorBoundaryCard("Aspire Dashboard endpoint not connected", "The embedded .NET Aspire Dashboard is not configured or reachable yet. Connect an http:// or https:// endpoint below, or inspect live Sovereign Kernel telemetry.",
                    detail: $"Candidate URL: {state.BaseUrl}\nTarget section: {targetSummary}", retryLabel: "Refresh Stats", retryCommand: Sends(new AspireRefreshObservatory())),
                BuildUnconfiguredMetricGrid(obs, osAState, osBState, pinSummary),
                HStack(Space.Sm, TextField("Aspire Dashboard URL", AspireAppState.DefaultBaseUrl).Key("aspire:url-input").Value(state.BaseUrl).Sends(new AspireConnect()),
                    PrimaryButton("Connect Aspire", "plug").Key("aspire:connect-submit").Small().Sends(new AspireConnect(state.BaseUrl))),
                RecordCard("Sovereign Kernel Observatory", "Live Kernel & GI Resonance Metrics",
                    [new("GI Resonance", giSummary), new("Kernel Replicas", $"os-a: {osAState} · os-b: {osBState}"), new("Pin Vault", pinSummary), new("Operator Pool", obs.PoolLimitFormatted()), new("CI Runner Pool", obs.CiRunnersFormatted()), new("Target View", targetSummary)]),
                RecordCard("Brain / GI Observatory", "Venn Heads, Auto-Recompile & Live Turn Receipts", [.. BuildBrainObservatoryRows(obs)]))];
        return new Column([new Row([FlexSpacer(), setupCard, FlexSpacer()]) { Extents = [0, 760, 0] }]) { Padding = 32 };
    }

    private static Node BuildUnconfiguredMetricGrid(AspireObservatorySnapshot obs, string osAState, string osBState, string pinSummary)
        => Grid(4, Space.Sm)[
            MetricTile("aspire-s1", "aspire", "System 1 Offload", string.Create(CultureInfo.InvariantCulture, $"{obs.System1OffloadPercent:0.#}%"), delta: $"D_B {obs.FractalDimension:0.##}", deltaTone: "accent", statusLabel: $"{obs.PromotedRuleCount} rules", statusTone: obs.PromotedRuleCount > 0 ? "done" : "neutral"),
            MetricTile("aspire-replicas", "aspire", "Kernel Replicas", $"{osAState} / {osBState}", statusLabel: obs.ActiveReplica, statusTone: ReplicaStatusKind(osAState) == StatusKind.Done ? "done" : "neutral"),
            MetricTile("aspire-pinvault", "aspire", "Pin Vault", pinSummary, statusLabel: obs.PinVaultStatus, statusTone: obs.PinVaultUnlockedCount > 0 ? "done" : "neutral"),
            MetricTile("aspire-pool", "aspire", "Operator Pool", obs.PoolConnected ? $"{obs.ActiveCompartments} active" : "Offline", delta: $"{obs.ParkedCompartments} parked", statusLabel: obs.PoolConnected ? "Connected" : "Idle", statusTone: obs.PoolConnected ? "done" : "neutral")
        ];

    private static List<RecordFieldNode> BuildBrainObservatoryRows(AspireObservatorySnapshot obs)
    {
        var recent = obs.RecentGiReceipts ?? [];
        var rows = new List<RecordFieldNode>(4 + recent.Length)
        {
            new("Venn Heads", string.Create(CultureInfo.InvariantCulture, $"{obs.CompiledVennHeadCount} compiled · auto-compile v{obs.LatestAutoCompileVersion}")),
            new("Auto-Recompile", string.Create(CultureInfo.InvariantCulture, $"{obs.AutoRecompileCount} recompile trigger(s) · {recent.Length} recent receipt(s)")),
        };
        foreach (var r in recent.TakeLast(4).Reverse())
        {
            var shortId = r.TurnId.Length > 8 ? r.TurnId[..8] : r.TurnId;
            rows.Add(new($"Turn {shortId}", string.Create(CultureInfo.InvariantCulture, $"{r.ExecutionPath} · {r.DecisionGateMode} · {r.ActiveVennHeadId ?? "base"} -> {r.SelectedRoute} · {r.WokenZettelCount} Zettels · {r.GateLatencyMs:0.##}ms · {r.EstimatedTokensOffloaded} tok · {r.OutcomeStatus}")));
        }

        return rows;
    }

    private static Node BuildSectionPill(string sectionId, string label, string activeSection)
        => (string.Equals(sectionId, activeSection, StringComparison.Ordinal) ? PrimaryButton(label) : GhostButton(label))
            .Key($"aspire:section:{sectionId}").Small().Sends(new AspireSelectSection(sectionId));

    private static StatusKind ReplicaStatusKind(string state) => state.Trim().ToLowerInvariant() switch
    {
        "healthy" or "running" or "active" => StatusKind.Done,
        "standby" or "starting" or "rolling" => StatusKind.Working,
        "unhealthy" or "failed" or "degraded" => StatusKind.Error,
        _ => StatusKind.Idle,
    };

    private static StatusKind PinVaultStatusKind(string status) => status switch
    {
        "Unlocked" => StatusKind.Done,
        "Locked" => StatusKind.NeedsYou,
        _ => StatusKind.Idle,
    };
}
