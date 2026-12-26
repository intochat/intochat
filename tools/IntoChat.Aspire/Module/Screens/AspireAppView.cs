using System.Globalization;
using IntoChat.Rules;
using IntoChat.Sdk.Sandbox.Rules;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Synapses;
using IntoChat.Sdk.UI.UIWirePrimitives;
using static IntoChat.Sdk.UI.Kit.Kit;

namespace IntoChat.Aspire.Screens;

internal static class AspireAppView
{
    public static Node RenderShell(AspireAppState state, Rejected? lastRejection)
    {
        ArgumentNullException.ThrowIfNull(state);
        var obs = state.Observatory;
        var (osAState, osBState) = AspireObservatorySnapshot.ParseReplicaPair(obs.ReplicaStatus, obs.ActiveReplica);
        var toolbarStack = BuildToolbarStack(state, obs, osAState, osBState, lastRejection);
        var body = state.IsConfiguredEndpoint
            ? new WebBrowser("aspire-browser", state.CurrentUrl, "Aspire Dashboard", Height: 920, AutomationName: "Aspire Dashboard", Chrome: "frameless")
            : RenderUnconfiguredObservatory(state, obs, osAState, osBState);

        return new AppShellNode("aspire-shell", Sidebar: null, Body: body, Toolbar: toolbarStack, Inspector: null,
            AutomationName: "Aspire Dashboard", EdgeToEdge: state.IsConfiguredEndpoint,
            ExternalUrl: state.IsConfiguredEndpoint ? state.CurrentUrl : "");
    }

    private static Node BuildToolbarStack(AspireAppState state, AspireObservatorySnapshot obs, string osA, string osB, Rejected? lastRejection)
    {
        var toolbar = BuildMainToolbar(state, lastRejection);
        var navRow = BuildNavRow(state);
        var obsBar = BuildObservatoryBar(state, obs, osA, osB);
        if (!(state.ShowConnectBar && state.IsConfiguredEndpoint)) { return VStack(Space.Xs, toolbar, navRow, obsBar); }
        var connectBar = HStack(Space.Sm,
            Field("Aspire Dashboard URL", FieldKind.Text, AspireAppState.DefaultBaseUrl, "aspire:url-input") with { Value = state.BaseUrl, OnSubmit = Sends(new AspireConnect()) },
            Button("Close", new AspireToggleConnect(), ButtonVariant.Ghost, key: "aspire:close-connect", small: true));
        return VStack(Space.Xs, toolbar, navRow, obsBar, connectBar);
    }

    private static Node BuildMainToolbar(AspireAppState state, Rejected? lastRejection)
    {
        var status = lastRejection is not null
            ? StatusPill(StatusKind.Error, string.Join(", ", lastRejection.Rules))
            : StatusPill(state.IsConfiguredEndpoint ? StatusKind.Done : StatusKind.Idle, state.EndpointBadge);
        return HStack(
            Space.Sm,
            new Heading("Aspire Observatory", 2, state.Status),
            new Spacer(0),
            new ActionRowNode(
            [
                status,
                Button("Open in Browser", new AspireOpenExternal(), ButtonVariant.Ghost, key: "aspire:open-external", small: true),
                Button("Endpoint", new AspireToggleConnect(), ButtonVariant.Ghost, icon: Icons.Sliders, key: "aspire:toggle-connect", small: true),
                Button("Reload", new AspireReload(), ButtonVariant.Secondary, icon: Icons.RefreshCw, key: "aspire:reload", small: true),
            ], MaxVisible: 4, AutomationName: "Aspire toolbar actions"));
    }

    private static Node BuildNavRow(AspireAppState state)
    {
        var crumbs = VStack(
            0,
            HStack(
                Space.Xs,
                Button("Aspire", new AspireSelectSection("resources"), ButtonVariant.Ghost, icon: "activity", key: "aspire:crumb-root", small: true),
                Button(AspireAppState.FormatSectionLabel(state.Section), new AspireSelectSection(state.Section), ButtonVariant.Ghost, key: "aspire:crumb-section", small: true),
                state.TraceId is { Length: > 0 } tid ? new TagPill($"Trace {AspireAppState.ShortTrace(tid)}", "accent", "git-branch") : null));
        Node[] sectionPills =
        [
            BuildSectionPill("resources", "Resources", state.Section), BuildSectionPill("traces", "Traces", state.Section),
            BuildSectionPill("structuredlogs", "Structured Logs", state.Section), BuildSectionPill("consolelogs", "Console", state.Section),
            BuildSectionPill("metrics", "Metrics", state.Section),
        ];
        return HStack(Space.Sm, crumbs, new Spacer(0), new ActionRowNode(sectionPills, MaxVisible: 5, AutomationName: "Aspire sections"));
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
            new Spacer(0),
            BuildRollStatusPill(state.LastRollKernelStatus),
            new ActionRowNode(BuildObservatoryActions(obs), MaxVisible: 4, AutomationName: "Observatory actions"));
    }

    private static Node? BuildRollStatusPill(string? rollStatus)
        => rollStatus is not { Length: > 0 } ? null
            : StatusPill(rollStatus.StartsWith("Rolled", StringComparison.Ordinal) ? StatusKind.Done
                : (rollStatus.StartsWith("Denied", StringComparison.Ordinal) || rollStatus.StartsWith("Failed", StringComparison.Ordinal) ? StatusKind.Error : StatusKind.Working), rollStatus);

    private static Node[] BuildObservatoryActions(AspireObservatorySnapshot obs) =>
    [
        Button("Refresh Stats", new AspireRefreshObservatory(), ButtonVariant.Ghost, icon: Icons.Sparkles, key: "aspire:refresh-observatory", small: true),
        obs.CiRunnersPaused
            ? Button("Resume CI", new AspireResumeCiRunners(), ButtonVariant.Ghost, icon: "play", key: "aspire:ci-resume", small: true)
            : Button("Pause CI", new AspirePauseCiRunners("operator_pause"), ButtonVariant.Ghost, icon: "pause", key: "aspire:ci-pause", small: true),
        Button("Unlock CI (pin-vault)", new AspireUnlockCiRunners(), ButtonVariant.Ghost, icon: Icons.KeyRound, key: "aspire:ci-unlock", small: true),
        Button("roll-kernel", new AspireRollKernel(AspireApp.ResolveDefaultRollKernelTarget(obs)), ButtonVariant.Secondary, icon: Icons.RefreshCw, key: "aspire:roll-kernel", small: true),
    ];

    private static Node RenderUnconfiguredObservatory(AspireAppState state, AspireObservatorySnapshot obs, string osAState, string osBState)
    {
        var giSummary = string.Create(CultureInfo.InvariantCulture, $"S1 {obs.System1OffloadPercent:0.#}% · D_B {obs.FractalDimension:0.##} · {obs.PromotedRuleCount} rule(s) · {obs.KnotCount} knot(s) · {obs.MeanGateLatencyMs:0.##} ms");
        var pinSummary = obs.PinVaultTotalCount > 0 ? string.Create(CultureInfo.InvariantCulture, $"{obs.PinVaultStatus} ({obs.PinVaultUnlockedCount}/{obs.PinVaultTotalCount})") : obs.PinVaultStatus;
        var targetSummary = state.TraceId is { Length: > 0 } tid ? $"{AspireAppState.FormatSectionLabel(state.Section)} · Trace {AspireAppState.ShortTrace(tid)}" : AspireAppState.FormatSectionLabel(state.Section);
        var setupCard = new Card(
            "Connect .NET Aspire Dashboard",
            "No external Aspire Dashboard URL is configured. Enter your http:// or https:// Aspire endpoint below, or monitor live Sovereign Kernel Observatory telemetry.",
            [
                VStack(
                    Space.Md,
                    new ErrorBoundaryNode(
                        "Aspire Dashboard endpoint not connected",
                        "The embedded .NET Aspire Dashboard is not configured or reachable yet. Connect an http:// or https:// endpoint below, or inspect live Sovereign Kernel telemetry.",
                        Detail: $"Candidate URL: {state.BaseUrl}\nTarget section: {targetSummary}",
                        Retry: Button("Refresh Stats", new AspireRefreshObservatory(), ButtonVariant.Secondary, key: "aspire:retry")),
                    BuildUnconfiguredMetricGrid(obs, osAState, osBState, pinSummary),
                    HStack(
                        Space.Sm,
                        Field("Aspire Dashboard URL", FieldKind.Text, AspireAppState.DefaultBaseUrl, "aspire:url-input") with { Value = state.BaseUrl, OnSubmit = Sends(new AspireConnect()) },
                        Button("Connect Aspire", new AspireConnect(state.BaseUrl), ButtonVariant.Primary, icon: "plug", key: "aspire:connect-submit", small: true)),
                    new DataTable(
                        "Sovereign Kernel Observatory",
                        ["Metric", "Value"],
                        [
                            ["GI Resonance", giSummary],
                            ["Kernel Replicas", $"os-a: {osAState} · os-b: {osBState}"],
                            ["Pin Vault", pinSummary],
                            ["Operator Pool", obs.PoolLimitFormatted()],
                            ["CI Runner Pool", obs.CiRunnersFormatted()],
                            ["Target View", targetSummary],
                        ]),
                    new DataTable(
                        "Brain / GI Observatory",
                        ["Item", "Detail"],
                        BuildBrainObservatoryRows(obs)))
            ]);
        return new Column([new Row([new Spacer(0), setupCard, new Spacer(0)]) { Extents = [0, 760, 0] }]) { Padding = 32 };
    }

    private static Node BuildUnconfiguredMetricGrid(AspireObservatorySnapshot obs, string osAState, string osBState, string pinSummary)
        => Grid(
            4,
            Space.Sm,
            new MetricTileNode("aspire-s1", "aspire", "System 1 Offload", string.Create(CultureInfo.InvariantCulture, $"{obs.System1OffloadPercent:0.#}%"), Delta: $"D_B {obs.FractalDimension:0.##}", DeltaTone: "accent", StatusLabel: $"{obs.PromotedRuleCount} rules", StatusTone: obs.PromotedRuleCount > 0 ? "done" : "neutral"),
            new MetricTileNode("aspire-replicas", "aspire", "Kernel Replicas", $"{osAState} / {osBState}", StatusLabel: obs.ActiveReplica, StatusTone: ReplicaStatusKind(osAState) == StatusKind.Done ? "done" : "neutral"),
            new MetricTileNode("aspire-pinvault", "aspire", "Pin Vault", pinSummary, StatusLabel: obs.PinVaultStatus, StatusTone: obs.PinVaultUnlockedCount > 0 ? "done" : "neutral"),
            new MetricTileNode("aspire-pool", "aspire", "Operator Pool", obs.PoolConnected ? $"{obs.ActiveCompartments} active" : "Offline", Delta: $"{obs.ParkedCompartments} parked", StatusLabel: obs.PoolConnected ? "Connected" : "Idle", StatusTone: obs.PoolConnected ? "done" : "neutral"));

    private static List<IReadOnlyList<string>> BuildBrainObservatoryRows(AspireObservatorySnapshot obs)
    {
        var recent = obs.RecentGiReceipts ?? [];
        var rows = new List<IReadOnlyList<string>>(4 + recent.Length)
        {
            new[] { "Venn Heads", string.Create(CultureInfo.InvariantCulture, $"{obs.CompiledVennHeadCount} compiled · auto-compile v{obs.LatestAutoCompileVersion}") },
            new[] { "Auto-Recompile", string.Create(CultureInfo.InvariantCulture, $"{obs.AutoRecompileCount} recompile trigger(s) · {recent.Length} recent receipt(s)") },
        };
        foreach (var r in recent.TakeLast(4).Reverse())
        {
            var shortId = r.TurnId.Length > 8 ? r.TurnId[..8] : r.TurnId;
            rows.Add([$"Turn {shortId}", string.Create(CultureInfo.InvariantCulture, $"{r.ExecutionPath} · {r.DecisionGateMode} · {r.ActiveVennHeadId ?? "base"} -> {r.SelectedRoute} · {r.WokenZettelCount} Zettels · {r.GateLatencyMs:0.##}ms · {r.EstimatedTokensOffloaded} tok · {r.OutcomeStatus}")]);
        }

        return rows;
    }

    private static Node BuildSectionPill(string sectionId, string label, string activeSection)
        => Button(label, new AspireSelectSection(sectionId), string.Equals(sectionId, activeSection, StringComparison.Ordinal) ? ButtonVariant.Primary : ButtonVariant.Ghost, key: $"aspire:section:{sectionId}", small: true);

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
