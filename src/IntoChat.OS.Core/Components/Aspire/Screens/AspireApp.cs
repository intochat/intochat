/*
# .NET Aspire Dashboard
Role: Operator
Shipped: true
Operations: open, select-section, focus-trace, connect, reload, open-external, roll-kernel, refresh-observatory, ui.navigate-to, ui.navigate-from

Built-in full-bleed WebBrowser operator surface (`app.aspire`) targeting the live .NET Aspire Dashboard
for resources, distributed traces (`traces/detail/{traceId}`), structured logs, console logs, metrics,
and the integrated Sovereign OS Telemetry Observatory (`BrainIntelligenceScorecard`, `os-a`/`os-b` replicas,
`pin-vault` presence, and `devcontainer-orchestrator` `operator_pool` gauges).
*/
using System.Diagnostics;
using System.Globalization;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using IntoChat.CiRunners;
using IntoChat.OS.Host.Custody.PinVault;
using IntoChat.OS.Host.Primitives;
using IntoChat.OS.Modules.AI.Decisions;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Apps.Session;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.UI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.Aspire.Screens;

[Signal("aspire.open")]
public sealed record AspireOpen(
    string? Section = null,
    string? View = null,
    string? TraceId = null,
    string? BaseUrl = null,
    string? Input = null) : Signal;

[Signal("aspire.select-section")]
public sealed record AspireSelectSection(string? Section = null) : Signal;

[Signal("aspire.focus-trace")]
public sealed record AspireFocusTrace(string? TraceId = null) : Signal;

[Signal("aspire.connect")]
/// <summary>Connects to <paramref name="BaseUrl"/>, or to the URL typed into the endpoint field (its value).</summary>
public sealed record AspireConnect(string? BaseUrl = null, string? Value = null) : Signal;

[Signal("aspire.toggle-connect")]
public sealed record AspireToggleConnect : Signal;

[Signal("aspire.reload")]
public sealed record AspireReload : Signal;

[Signal("aspire.open-external")]
public sealed record AspireOpenExternal : Signal;

[Signal("aspire.roll-kernel")]
public sealed record AspireRollKernel(string? Resource = null) : Signal;

[Signal("aspire.refresh-observatory")]
public sealed record AspireRefreshObservatory : Signal;

[Signal("aspire.ci-runners.pause")]
public sealed record AspirePauseCiRunners(string? Reason = null) : Signal;

[Signal("aspire.ci-runners.resume")]
public sealed record AspireResumeCiRunners : Signal;

[Signal("aspire.ci-runners.unlock")]
public sealed record AspireUnlockCiRunners : Signal;

[Neuron("app.aspire")]
[Screen("app.aspire", Title = ".NET Aspire", Icon = "activity", Category = "Developer", Launch = AppLaunch.Maximized)]
public sealed partial class AspireApp : AggregateScreen<AspireAppState>, INavigatedTo<BrowserNavArgs>, INavigatedFrom
{
    public const string AppName = "aspire";

    private ILogger Log { get; }

    private IConfiguration? Configuration { get; }

    private PinVaultStatusReader? PinVaultReader { get; }

    private ICompartmentSlotPool? CompartmentPool { get; }

    private BrainResonanceCoordinator? Resonance { get; }

    private TimeProvider Clock { get; }

    public AspireApp() : this(null, null, null, null, null, null) { }

    [ActivatorUtilitiesConstructor]
    public AspireApp(
        IConfiguration? configuration = null,
        ILogger<AspireApp>? logger = null,
        PinVaultStatusReader? pinVaultReader = null,
        ICompartmentSlotPool? compartmentPool = null,
        BrainResonanceCoordinator? resonance = null,
        TimeProvider? time = null)
    {
        Configuration = configuration;
        Log = (ILogger?)logger ?? NullLogger<AspireApp>.Instance;
        PinVaultReader = pinVaultReader;
        CompartmentPool = compartmentPool;
        Resonance = resonance;
        Clock = time ?? TimeProvider.System;
    }

    public static AppBundle Bundle => AppBundle.FromScreen<AspireApp>(
        AppName,
        "1.0.0",
        description: "Built-in .NET Aspire operator dashboard for resources, distributed traces, structured logs, console logs, metrics, and Sovereign OS telemetry.",
        operations:
        [
            new("open", "Open the .NET Aspire Dashboard on a section or trace deep-link."),
            new("select-section", "Switch between resources, traces, structuredlogs, consolelogs, and metrics."),
            new("focus-trace", "Deep-link directly to a distributed trace span tree."),
            new("connect", "Connect to a live http/https .NET Aspire Dashboard endpoint."),
            new("reload", "Reload the active .NET Aspire Dashboard frame."),
            new("open-external", "Open the active .NET Aspire Dashboard URL in the system browser."),
            new("roll-kernel", "Owner-gated blue/green kernel roll via IAspire.Execute(\"os-b\", \"roll-kernel\")."),
            new("refresh-observatory", "Refresh Sovereign OS Observatory telemetry (GI scorecard, pin-vault, operator_pool, replicas)."),
            new(UiNavigateTo.SignalAlias, "Navigate into Aspire with typed BrowserNavArgs."),
            new(UiNavigateFrom.SignalAlias, "Evaluate departure rules before leaving Aspire."),
        ]);

    public new AspireAppState State => base.State;

    public View Render() => PreviewView(State);

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken);
        Debug_ActivatedScreen(Log, SafeScreenLabel());
        var hydrated = await RefreshObservatoryStateAsync(HydrateEndpointFromConfiguration(State), cancellationToken);
        if (hydrated != State)
        {
            await Show(hydrated);
        }
    }

    public async Task OnNavigatedTo(NavigationArrival<BrowserNavArgs> arrival, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(arrival);
        var basis = await RefreshObservatoryStateAsync(HydrateEndpointFromConfiguration(State), cancellationToken);
        var decision = basis.ApplyNavigation(arrival.Args, arrival.Transition);
        if (decision.IsAccepted && basis != State && decision.Next == basis)
        {
            await Show(basis);
            return;
        }

        await ApplyDecisionAsync(decision);
    }

    public Rule CanNavigateFrom(NavigationDeparture departure)
    {
        ArgumentNullException.ThrowIfNull(departure);
        return State.CanDepartRule(departure);
    }

    public Task OnNavigatedFrom(NavigationDeparture departure, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(departure);
        return State.ShowConnectBar || (departure.Force && State.NavigationLocked)
            ? Store(State with { ShowConnectBar = false, NavigationLocked = false })
            : Task.CompletedTask;
    }

    [On]
    public async Task Open(AspireOpen request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var basis = await RefreshObservatoryStateAsync(HydrateEndpointFromConfiguration(State), CancellationToken.None);
        var requestedSection = !string.IsNullOrWhiteSpace(request.Section) ? request.Section : request.View;
        if (string.IsNullOrWhiteSpace(requestedSection)
            && string.IsNullOrWhiteSpace(request.TraceId)
            && string.IsNullOrWhiteSpace(request.BaseUrl)
            && string.IsNullOrWhiteSpace(request.Input))
        {
            await Show(basis);
            return;
        }

        var nav = new BrowserNavArgs(
            Section: requestedSection,
            TraceId: request.TraceId,
            Route: request.Input,
            BaseUrl: request.BaseUrl);
        await ApplyDecisionAsync(basis.ApplyNavigation(nav, ViewTransition.FadeThrough));
    }

    [On]
    public Task SelectSection(AspireSelectSection request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return ApplyDecisionAsync(State.SelectSection(request.Section));
    }

    [On]
    public Task FocusTrace(AspireFocusTrace request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return ApplyDecisionAsync(State.FocusTrace(request.TraceId));
    }

    [On]
    public Task Connect(AspireConnect request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return ApplyDecisionAsync(State.ConnectEndpoint(request.BaseUrl ?? request.Value));
    }

    [On]
    public Task ToggleConnect(AspireToggleConnect request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Store(State.ToggleConnectBar());
    }

    [On]
    public async Task Reload(AspireReload request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var refreshed = await RefreshObservatoryStateAsync(State.Reload(), CancellationToken.None);
        await Store(refreshed);
    }

    [On]
    public async Task RefreshObservatory(AspireRefreshObservatory request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var refreshed = await RefreshObservatoryStateAsync(State, CancellationToken.None);
        await Store(refreshed);
    }

    [On]
    public async Task PauseCiRunners(AspirePauseCiRunners request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (OptionalCiRunners() is { } pool)
        {
            try { _ = await pool.Pause(request.Reason); }
            catch (Exception ex) when (ex is not OperationCanceledException) { Debug_ObservatoryReadOptional(Log, "ci-runners.pause", ex); }
        }

        await Store(await RefreshObservatoryStateAsync(State, CancellationToken.None));
    }

    [On]
    public async Task ResumeCiRunners(AspireResumeCiRunners request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (OptionalCiRunners() is { } pool)
        {
            try { _ = await pool.Resume(); }
            catch (Exception ex) when (ex is not OperationCanceledException) { Debug_ObservatoryReadOptional(Log, "ci-runners.resume", ex); }
        }

        await Store(await RefreshObservatoryStateAsync(State, CancellationToken.None));
    }

    [On]
    public async Task UnlockCiRunners(AspireUnlockCiRunners request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (OptionalCiRunners() is { } pool)
        {
            try { _ = await pool.TriggerGuiUnlock(); }
            catch (Exception ex) when (ex is not OperationCanceledException) { Debug_ObservatoryReadOptional(Log, "ci-runners.unlock", ex); }
        }

        await Store(await RefreshObservatoryStateAsync(State, CancellationToken.None));
    }

    [On]
    public async Task RollKernel(AspireRollKernel request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!IsOwnerAuthorized())
        {
            var denied = State with { LastRollKernelStatus = "Denied: roll-kernel requires Owner standing." };
            await Store(denied);
            return;
        }

        var target = string.IsNullOrWhiteSpace(request.Resource)
            ? ResolveDefaultRollKernelTarget(State.Observatory)
            : request.Resource.Trim();
        var aspire = OptionalAspire();
        if (aspire is null)
        {
            await Store(State with { LastRollKernelStatus = $"Unavailable: IAspire control plane is not registered for {target}." });
            return;
        }

        try
        {
            var result = await aspire.Execute(target, "roll-kernel");
            var rollStatus = result.Accepted
                ? $"Rolled {result.Resource}: {result.Message ?? "accepted"}"
                : $"Refused {result.Resource}: {result.Reason ?? result.Message ?? "rejected"}";
            var updated = await RefreshObservatoryStateAsync(
                State with { LastRollKernelStatus = rollStatus },
                CancellationToken.None);
            await Store(updated);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Warn_RollKernelFailed(Log, target, ex);
            await Store(State with { LastRollKernelStatus = $"Failed rolling {target}: {ex.Message}" });
        }
    }

    internal static string ResolveDefaultRollKernelTarget(AspireObservatorySnapshot obs)
    {
        var active = string.IsNullOrWhiteSpace(obs.ActiveReplica) ? "os-a" : obs.ActiveReplica.Trim();
        if (!string.IsNullOrWhiteSpace(obs.ReplicaStatus))
        {
            var replicas = obs.ReplicaStatus
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(static entry =>
                {
                    var colon = entry.IndexOf(':');
                    return (colon > 0 ? entry[..colon] : entry).Trim();
                })
                .Where(static name => !string.IsNullOrWhiteSpace(name))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

            var standby = replicas.FirstOrDefault(r => !string.Equals(r, active, StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrWhiteSpace(standby))
            {
                return standby;
            }

            if (replicas.Length > 0)
            {
                return replicas[0];
            }
        }

        return active;
    }

    [On]
    public Task OpenExternal(AspireOpenExternal request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var url = State.CurrentUrl;
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            Log.LogInformation("Aspire dashboard external URL requested: {DashboardUrl}", uri.AbsoluteUri);
        }
        return Task.CompletedTask;
    }

    public static (string BaseUrl, bool IsConfigured) ResolveEndpoint(IConfiguration? configuration)
    {
        Func<string, string?> read = configuration is not null
            ? key => configuration[key]
            : static key => Environment.GetEnvironmentVariable(key.Replace(":", "__", StringComparison.Ordinal));

        foreach (var key in AspireAppState.EndpointKeys)
        {
            if (AspireAppState.TryNormalizeBaseUrl(read(key), out var url))
            {
                return (url!, true);
            }
        }

        return (AspireAppState.DefaultBaseUrl, false);
    }

    private AspireAppState HydrateEndpointFromConfiguration(AspireAppState current)
    {
        if (current.IsConfiguredEndpoint)
        {
            return current;
        }

        var (resolvedUrl, isConfigured) = ResolveEndpoint(Configuration);
        return isConfigured
            ? current with
            {
                BaseUrl = resolvedUrl,
                IsConfiguredEndpoint = true,
                Status = $"Aspire Dashboard · {AspireAppState.FormatSectionLabel(current.Section)}",
            }
            : current;
    }

    protected override Node Render(AspireAppState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        var breadcrumbItems = new List<Node?>
        {
            GhostButton("Aspire", "activity")
                .Key("aspire:crumb-root")
                .Small()
                .Sends(NavigateToCommand(new BrowserNavArgs(Section: "resources"), fromNeuron: "app.aspire", transition: ViewTransition.FadeThrough))
                .ToNode(),
            GhostButton(AspireAppState.FormatSectionLabel(state.Section))
                .Key("aspire:crumb-section")
                .Small()
                .Sends(new AspireSelectSection(state.Section))
                .ToNode(),
            state.TraceId is { Length: > 0 } crumbTrace
                ? new TagPill($"Trace {AspireAppState.ShortTrace(crumbTrace)}", "accent", "git-branch")
                : null,
        };

        var navRow = HStack(
            Space.Sm,
            Breadcrumb([.. breadcrumbItems]),
            FlexSpacer(),
            OverflowSafeActionRow(
                [
                    BuildSectionPill("resources", "Resources", state.Section),
                    BuildSectionPill("traces", "Traces", state.Section),
                    BuildSectionPill("structuredlogs", "Structured Logs", state.Section),
                    BuildSectionPill("consolelogs", "Console", state.Section),
                    BuildSectionPill("metrics", "Metrics", state.Section),
                ],
                maxVisible: 5,
                automationName: "Aspire sections"));

        var toolbar = AdaptiveToolbar(
            "Aspire Observatory",
            subtitle: state.Status,
            actions:
            [
                LastRejection is { } rejection
                    ? StatusPill(StatusKind.Error, string.Join(", ", rejection.Rules))
                    : StatusPill(state.IsConfiguredEndpoint ? StatusKind.Done : StatusKind.Idle, state.EndpointBadge),
                GhostButton("Open in Browser")
                    .Key("aspire:open-external")
                    .Small()
                    .Sends(new AspireOpenExternal())
                    .ToNode(),
                GhostButton("Endpoint", Icons.Sliders)
                    .Key("aspire:toggle-connect")
                    .Small()
                    .Sends(new AspireToggleConnect())
                    .ToNode(),
                Button("Reload", Icons.RefreshCw)
                    .Key("aspire:reload")
                    .Small()
                    .Sends(new AspireReload())
                    .ToNode(),
            ],
            maxVisibleActions: 4,
            automationName: "Aspire toolbar actions");

        var obs = state.Observatory;
        var (osAState, osBState) = AspireObservatorySnapshot.ParseReplicaPair(obs.ReplicaStatus, obs.ActiveReplica);
        var observatoryBar = HStack(
            Space.Xs,
            StatusPill(
                obs.PromotedRuleCount > 0 || obs.KnotCount > 0 ? StatusKind.Done : StatusKind.Idle,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"GI · S1 {obs.System1OffloadPercent:0.#}% · D_B {obs.FractalDimension:0.##} · {obs.PromotedRuleCount} rules · {obs.KnotCount} knots")),
            StatusPill(
                ReplicaStatusKind(osAState),
                $"os-a: {osAState}"),
            StatusPill(
                ReplicaStatusKind(osBState),
                $"os-b: {osBState}"),
            StatusPill(
                PinVaultStatusKind(obs.PinVaultStatus),
                obs.PinVaultTotalCount > 0
                    ? string.Create(CultureInfo.InvariantCulture, $"pin-vault: {obs.PinVaultStatus} ({obs.PinVaultUnlockedCount}/{obs.PinVaultTotalCount})")
                    : $"pin-vault: {obs.PinVaultStatus}"),
            StatusPill(
                obs.PoolConnected ? (obs.ActiveCompartments > 0 ? StatusKind.Working : StatusKind.Done) : StatusKind.Idle,
                obs.PoolLimitFormatted()),
            StatusPill(
                obs.CiRunnersReachable ? (obs.CiRunnersPaused ? StatusKind.NeedsYou : (obs.CiRunnersActivePods > 0 ? StatusKind.Working : StatusKind.Done)) : StatusKind.Idle,
                obs.CiRunnersFormatted()),
            StatusPill(
                obs.CompiledVennHeadCount > 0 ? StatusKind.Done : StatusKind.Idle,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Venn · {obs.CompiledVennHeadCount} heads · v{obs.LatestAutoCompileVersion} · {(obs.RecentGiReceipts ?? []).Length} receipts")),
            FlexSpacer(),
            state.LastRollKernelStatus is { Length: > 0 } rollStatus
                ? StatusPill(
                    rollStatus.StartsWith("Rolled", StringComparison.Ordinal) ? StatusKind.Done
                        : (rollStatus.StartsWith("Denied", StringComparison.Ordinal) || rollStatus.StartsWith("Failed", StringComparison.Ordinal) ? StatusKind.Error : StatusKind.Working),
                    rollStatus)
                : null,
            OverflowSafeActionRow(
                [
                    GhostButton("Refresh Stats", Icons.Sparkles)
                        .Key("aspire:refresh-observatory")
                        .Small()
                        .Sends(new AspireRefreshObservatory())
                        .ToNode(),
                    obs.CiRunnersPaused
                        ? GhostButton("Resume CI", "play")
                            .Key("aspire:ci-resume")
                            .Small()
                            .Sends(new AspireResumeCiRunners())
                            .ToNode()
                        : GhostButton("Pause CI", "pause")
                            .Key("aspire:ci-pause")
                            .Small()
                            .Sends(new AspirePauseCiRunners("operator_pause"))
                            .ToNode(),
                    GhostButton("Unlock CI (pin-vault)", Icons.KeyRound)
                        .Key("aspire:ci-unlock")
                        .Small()
                        .Sends(new AspireUnlockCiRunners())
                        .ToNode(),
                    Button("roll-kernel", Icons.RefreshCw)
                        .Key("aspire:roll-kernel")
                        .Small()
                        .Sends(new AspireRollKernel(ResolveDefaultRollKernelTarget(obs)))
                        .ToNode(),
                ],
                maxVisible: 4,
                automationName: "Observatory actions"));

        Node toolbarStack = state.ShowConnectBar && state.IsConfiguredEndpoint
            ? VStack(
                Space.Xs,
                toolbar,
                navRow,
                observatoryBar,
                HStack(
                    Space.Sm,
                    TextField("Aspire Dashboard URL", AspireAppState.DefaultBaseUrl)
                        .Key("aspire:url-input")
                        .Value(state.BaseUrl)
                        .Sends(new AspireConnect()),
                    GhostButton("Close")
                        .Key("aspire:close-connect")
                        .Small()
                        .Sends(new AspireToggleConnect())))
            : VStack(
                Space.Xs,
                toolbar,
                navRow,
                observatoryBar);

        Node body = state.IsConfiguredEndpoint
            ? WebBrowser(
                state.CurrentUrl,
                "Aspire Dashboard",
                key: "aspire-browser",
                height: 920,
                automationName: "Aspire Dashboard",
                chrome: "frameless")
            : RenderUnconfiguredObservatory(state, obs, osAState, osBState);

        return AppShell(
            "aspire-shell",
            sidebar: null,
            body: body,
            toolbar: toolbarStack,
            inspector: null,
            automationName: "Aspire Dashboard",
            transition: ActiveTransition,
            edgeToEdge: state.IsConfiguredEndpoint,
            externalUrl: state.IsConfiguredEndpoint ? state.CurrentUrl : "");
    }

    private static Node RenderUnconfiguredObservatory(
        AspireAppState state,
        AspireObservatorySnapshot obs,
        string osAState,
        string osBState)
    {
        var giSummary = string.Create(
            CultureInfo.InvariantCulture,
            $"S1 {obs.System1OffloadPercent:0.#}% · D_B {obs.FractalDimension:0.##} · {obs.PromotedRuleCount} rule(s) · {obs.KnotCount} knot(s) · {obs.MeanGateLatencyMs:0.##} ms");
        var pinSummary = obs.PinVaultTotalCount > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{obs.PinVaultStatus} ({obs.PinVaultUnlockedCount}/{obs.PinVaultTotalCount})")
            : obs.PinVaultStatus;
        var targetSummary = state.TraceId is { Length: > 0 } tid
            ? $"{AspireAppState.FormatSectionLabel(state.Section)} · Trace {AspireAppState.ShortTrace(tid)}"
            : AspireAppState.FormatSectionLabel(state.Section);

        var recentReceipts = obs.RecentGiReceipts ?? [];
        var brainObservatoryRows = new List<RecordFieldNode>(4 + recentReceipts.Length)
        {
            new("Venn Heads", string.Create(CultureInfo.InvariantCulture, $"{obs.CompiledVennHeadCount} compiled · auto-compile v{obs.LatestAutoCompileVersion}")),
            new("Auto-Recompile", string.Create(CultureInfo.InvariantCulture, $"{obs.AutoRecompileCount} recompile trigger(s) · {recentReceipts.Length} recent receipt(s)")),
        };
        foreach (var r in recentReceipts.TakeLast(4).Reverse())
        {
            var shortId = r.TurnId.Length > 8 ? r.TurnId[..8] : r.TurnId;
            brainObservatoryRows.Add(new(
                $"Turn {shortId}",
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"{r.ExecutionPath} · {r.DecisionGateMode} · {r.ActiveVennHeadId ?? "base"} -> {r.SelectedRoute} · {r.WokenZettelCount} Zettels · {r.GateLatencyMs:0.##}ms · {r.EstimatedTokensOffloaded} tok · {r.OutcomeStatus}")));
        }

        var setupCard = Card(
            "Connect .NET Aspire Dashboard",
            "No external Aspire Dashboard URL is configured. Enter your http:// or https:// Aspire endpoint below, or monitor live Sovereign Kernel Observatory telemetry.")
            .Style(OsMixStyles.Card())[
            VStack(
                Space.Md,
                ErrorBoundaryCard(
                    "Aspire Dashboard endpoint not connected",
                    "The embedded .NET Aspire Dashboard is not configured or reachable yet. Connect an http:// or https:// endpoint below, or inspect live Sovereign Kernel telemetry.",
                    detail: $"Candidate URL: {state.BaseUrl}\nTarget section: {targetSummary}",
                    retryLabel: "Refresh Stats",
                    retryCommand: Sends(new AspireRefreshObservatory())),
                Grid(4, Space.Sm)[
                    MetricTile("aspire-s1", "aspire", "System 1 Offload", string.Create(CultureInfo.InvariantCulture, $"{obs.System1OffloadPercent:0.#}%"), delta: $"D_B {obs.FractalDimension:0.##}", deltaTone: "accent", statusLabel: $"{obs.PromotedRuleCount} rules", statusTone: obs.PromotedRuleCount > 0 ? "done" : "neutral"),
                    MetricTile("aspire-replicas", "aspire", "Kernel Replicas", $"{osAState} / {osBState}", statusLabel: obs.ActiveReplica, statusTone: ReplicaStatusKind(osAState) == StatusKind.Done ? "done" : "neutral"),
                    MetricTile("aspire-pinvault", "aspire", "Pin Vault", pinSummary, statusLabel: obs.PinVaultStatus, statusTone: obs.PinVaultUnlockedCount > 0 ? "done" : "neutral"),
                    MetricTile("aspire-pool", "aspire", "Operator Pool", obs.PoolConnected ? $"{obs.ActiveCompartments} active" : "Offline", delta: $"{obs.ParkedCompartments} parked", statusLabel: obs.PoolConnected ? "Connected" : "Idle", statusTone: obs.PoolConnected ? "done" : "neutral")
                ],
                HStack(
                    Space.Sm,
                    TextField("Aspire Dashboard URL", AspireAppState.DefaultBaseUrl)
                        .Key("aspire:url-input")
                        .Value(state.BaseUrl)
                        .Sends(new AspireConnect()),
                    PrimaryButton("Connect Aspire", "plug")
                        .Key("aspire:connect-submit")
                        .Small()
                        .Sends(new AspireConnect(state.BaseUrl))),
                RecordCard(
                    "Sovereign Kernel Observatory",
                    "Live Kernel & GI Resonance Metrics",
                    [
                        new("GI Resonance", giSummary),
                        new("Kernel Replicas", $"os-a: {osAState} · os-b: {osBState}"),
                        new("Pin Vault", pinSummary),
                        new("Operator Pool", obs.PoolLimitFormatted()),
                        new("CI Runner Pool", obs.CiRunnersFormatted()),
                        new("Target View", targetSummary),
                    ]),
                RecordCard(
                    "Brain / GI Observatory",
                    "Venn Heads, Auto-Recompile & Live Turn Receipts",
                    [.. brainObservatoryRows]))
        ];

        return new Column([new Row([FlexSpacer(), setupCard, FlexSpacer()]) { Extents = [0, 760, 0] }])
        {
            Padding = 32,
        };
    }

    private static Node BuildSectionPill(string sectionId, string label, string activeSection)
    {
        var selected = string.Equals(sectionId, activeSection, StringComparison.Ordinal);
        var builder = selected ? PrimaryButton(label) : GhostButton(label);
        return builder
            .Key($"aspire:section:{sectionId}")
            .Small()
            .Sends(new AspireSelectSection(sectionId));
    }

    private string SafeScreenLabel()
    {
        try
        {
            return Id.ToString();
        }
        catch (InvalidOperationException ex)
        {
            Debug_NeuronIdUnavailable(Log, ex);
            return "app.aspire";
        }
    }

    private async Task<AspireAppState> RefreshObservatoryStateAsync(AspireAppState current, CancellationToken ct)
    {
        double s1 = current.Observatory.System1OffloadPercent;
        double fractalDimension = current.Observatory.FractalDimension;
        int rules = current.Observatory.PromotedRuleCount;
        int knots = current.Observatory.KnotCount;
        double gateLatencyMs = current.Observatory.MeanGateLatencyMs;

        if (Resonance is { } resonance)
        {
            try
            {
                var brain = TryBrainId() ?? new BrainId("owner");
                var scorecard = await resonance.HostFor(brain).GetReadinessScorecard(brain);
                s1 = scorecard.System1OffloadPercent;
                fractalDimension = scorecard.FractalDimension;
                rules = scorecard.PromotedRuleCount;
                knots = scorecard.KnotCount;
                gateLatencyMs = scorecard.LastFastPathLatencyMs;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Debug_ObservatoryReadOptional(Log, "scorecard", ex);
            }
        }

        var pinVaultStatus = "Unavailable";
        var pinUnlocked = 0;
        var pinTotal = 0;
        if (PinVaultReader is { } pinReader)
        {
            try
            {
                var snap = await pinReader.ReadAsync(ct);
                pinTotal = snap.Entries.Length;
                pinUnlocked = snap.Entries.Count(static e => e.UnlockedInRam);
                pinVaultStatus = pinTotal == 0
                    ? "Empty"
                    : (pinUnlocked > 0 ? "Unlocked" : "Locked");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Debug_ObservatoryReadOptional(Log, "pin-vault", ex);
            }
        }

        var activeCompartments = 0;
        var parkedCompartments = 0;
        var poolRamUsedMb = 0.0;
        var poolRamLimitMb = 0.0;
        var poolCpuLimitCores = 0.0;
        var poolConnected = false;
        if (CompartmentPool is { } slotPool)
        {
            try
            {
                var pool = await slotPool.GetPoolSnapshotAsync(ct: ct);
                poolConnected = pool.Connected;
                if (pool.Connected)
                {
                    activeCompartments = pool.ActiveSlots;
                    parkedCompartments = pool.ParkedSlots;
                    poolRamUsedMb = pool.LiveRamUsedBytes / 1048576.0;
                    poolRamLimitMb = pool.PoolRamLimitBytes / 1048576.0;
                    poolCpuLimitCores = pool.PoolCpuLimitCores ?? 0.0;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Debug_ObservatoryReadOptional(Log, "operator_pool", ex);
            }
        }

        var (activeReplica, replicaStatus) = await ResolveReplicaTelemetryAsync();
        var (compiledVennHeads, autoRecompileCount, latestAutoCompileVersion, recentReceipts) = await ResolveBrainGiObservatoryAsync(ct);
        var (ciReachable, ciPaused, ciTokenUnlocked, ciActivePods, ciTiersSummary) = await ResolveCiRunnerObservatoryAsync(ct);
        var nextSnapshot = new AspireObservatorySnapshot(
            System1OffloadPercent: s1,
            FractalDimension: fractalDimension,
            PromotedRuleCount: rules,
            KnotCount: knots,
            MeanGateLatencyMs: gateLatencyMs,
            PinVaultStatus: pinVaultStatus,
            PinVaultUnlockedCount: pinUnlocked,
            PinVaultTotalCount: pinTotal,
            ActiveCompartments: activeCompartments,
            ParkedCompartments: parkedCompartments,
            PoolRamUsedMb: poolRamUsedMb,
            PoolRamLimitMb: poolRamLimitMb,
            PoolCpuLimitCores: poolCpuLimitCores,
            PoolConnected: poolConnected,
            ActiveReplica: activeReplica,
            ReplicaStatus: replicaStatus,
            UpdatedAtUtc: Clock.GetUtcNow(),
            CompiledVennHeadCount: compiledVennHeads,
            AutoRecompileCount: autoRecompileCount,
            LatestAutoCompileVersion: latestAutoCompileVersion,
            RecentGiReceipts: recentReceipts,
            CiRunnersReachable: ciReachable,
            CiRunnersPaused: ciPaused,
            CiRunnersTokenUnlocked: ciTokenUnlocked,
            CiRunnersActivePods: ciActivePods,
            CiRunnersTiersSummary: ciTiersSummary);

        return current.WithObservatory(nextSnapshot);
    }

    private async Task<(int CompiledHeadCount, int AutoRecompileCount, int LatestAutoCompileVersion, GiTurnReceipt[] RecentReceipts)> ResolveBrainGiObservatoryAsync(CancellationToken ct)
    {
        var headCount = 0;
        var latestVersion = 0;
        var receiptsByTurn = new Dictionary<string, GiTurnReceipt>(StringComparer.Ordinal);
        var brainId = TryBrainId() ?? new BrainId("owner");

        if (Context.ClassOf("ai.decision-gate") is not null)
        {
            try
            {
                var heads = await Brain.Get<IDecisionGate>(new NeuronId(brainId, "ai.decision-gate", IDecisionGate.DefaultKey)).ReadHeadsAsync(ct);
                headCount = heads.Length;
                foreach (var h in heads)
                {
                    var idx = h.HeadId.LastIndexOf(":v", StringComparison.OrdinalIgnoreCase);
                    if (idx >= 0 && int.TryParse(h.HeadId[(idx + 2)..], out var v) && v > latestVersion)
                    {
                        latestVersion = v;
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Debug_ObservatoryReadOptional(Log, "decision-gate", ex);
            }
        }

        if (Context.ClassOf("codebase.session") is not null)
        {
            try
            {
                var sessionInfo = await Brain.Get<ICodebaseSession>(ICodebaseSession.Key(brainId)).State(ct);
                foreach (var r in sessionInfo.RecentGiReceipts ?? [])
                {
                    receiptsByTurn[r.TurnId] = r;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Debug_ObservatoryReadOptional(Log, "codebase.session", ex);
            }
        }

        if (Context.ClassOf(IConversation.Type) is not null)
        {
            try
            {
                var view = await Brain.Get<IConversation>(new NeuronId(brainId, IConversation.Type, "conversations/main")).Read();
                foreach (var said in view.Entries.OfType<Said>())
                {
                    if (said.GiReceipt is { } r && !receiptsByTurn.ContainsKey(r.TurnId))
                    {
                        receiptsByTurn[r.TurnId] = r;
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Debug_ObservatoryReadOptional(Log, "conversation", ex);
            }
        }

        var ordered = receiptsByTurn.Values
            .OrderBy(static r => r.TimestampUtc)
            .TakeLast(12)
            .ToArray();
        var recompileCount = ordered.Count(static r => r.TriggeredRecompile);
        foreach (var r in ordered)
        {
            if (r.AutoCompileVersion > latestVersion)
            {
                latestVersion = r.AutoCompileVersion;
            }
        }

        return (headCount, recompileCount, latestVersion, ordered);
    }

    private async Task<(string ActiveReplica, string ReplicaStatus)> ResolveReplicaTelemetryAsync()
    {
        var rawActive = Configuration?["IntoChatOS:Kernel:ReplicaId"]
            ?? Configuration?["IntoChatOS:Kernel:Instance"]
            ?? Environment.GetEnvironmentVariable("IntoChatOS__Kernel__Instance");
        var configuredStatus = Configuration?["IntoChatOS:Kernel:ReplicaStatus"];
        if (!string.IsNullOrWhiteSpace(configuredStatus))
        {
            var configuredActive = string.IsNullOrWhiteSpace(rawActive) ? "os-a" : rawActive.Trim().ToLowerInvariant();
            return (configuredActive, configuredStatus.Trim());
        }

        var aspire = OptionalAspire();
        if (aspire is not null)
        {
            try
            {
                var resources = await aspire.Resources();
                if (resources.Connected && resources.Items.Length > 0)
                {
                    var parts = new List<string>(2);
                    foreach (var r in resources.Items)
                    {
                        if (string.Equals(r.Name, "os-a", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(r.Name, "os-b", StringComparison.OrdinalIgnoreCase))
                        {
                            var inst = r.Instances.FirstOrDefault();
                            var label = inst?.Health ?? inst?.State ?? "Unknown";
                            parts.Add($"{r.Name.ToLowerInvariant()}:{label}");
                        }
                    }

                    if (parts.Count > 0)
                    {
                        var liveActive = string.IsNullOrWhiteSpace(rawActive) ? "os-a" : rawActive.Trim().ToLowerInvariant();
                        return (liveActive, string.Join(',', parts));
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Debug_ObservatoryReadOptional(Log, "aspire-resources", ex);
            }
        }

        return ("Unavailable", "Unavailable");
    }

    private IAspire? OptionalAspire()
    {
        try
        {
            if (Context.ClassOf("aspire") is null)
            {
                return null;
            }

            return Brain.Get<IAspire>(IAspire.KeyPattern);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Debug_ObservatoryReadOptional(Log, "IAspire", ex);
            return null;
        }
    }

    private ICiRunnerPool? OptionalCiRunners()
    {
        try
        {
            if (Context.ClassOf(ICiRunnerPool.ModuleId) is null)
            {
                return null;
            }

            return Brain.Get<ICiRunnerPool>(ICiRunnerPool.DefaultKey);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Debug_ObservatoryReadOptional(Log, "ICiRunnerPool", ex);
            return null;
        }
    }

    private async Task<(bool Reachable, bool Paused, bool TokenUnlocked, int ActivePods, string TiersSummary)> ResolveCiRunnerObservatoryAsync(CancellationToken ct)
    {
        if (OptionalCiRunners() is not { } pool)
        {
            return (false, false, false, 0, "little:0/2 · big:0/1 · mega:0/1");
        }

        try
        {
            var snap = await pool.Status(ct);
            var activePods = snap.Pods.Count(static p => p.State is CiRunnerPodState.RunningJob or CiRunnerPodState.Booting);
            var tierParts = snap.Tiers.Select(static t =>
                string.Create(CultureInfo.InvariantCulture, $"{t.Tier.ToString().ToLowerInvariant()}:{t.ActivePods}/{t.ConfiguredSlots}"));
            return (snap.DaemonReachable, snap.Paused, snap.TokenUnlockedInRam, activePods, string.Join(" · ", tierParts));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Debug_ObservatoryReadOptional(Log, "ci-runners", ex);
            return (false, false, false, 0, "little:0/2 · big:0/1 · mega:0/1");
        }
    }

    private BrainId? TryBrainId()
    {
        try
        {
            return Id.Brain;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private bool IsOwnerAuthorized()
    {
        try
        {
            return Context.Caller is { Standing: Standing.Owner };
        }
        catch (InvalidOperationException ex)
        {
            Debug_ObservatoryReadOptional(Log, "Caller", ex);
            return false;
        }
    }

    private static StatusKind ReplicaStatusKind(string state)
    {
        return state.Trim().ToLowerInvariant() switch
        {
            "healthy" or "running" or "active" => StatusKind.Done,
            "standby" or "starting" or "rolling" => StatusKind.Working,
            "unhealthy" or "failed" or "degraded" => StatusKind.Error,
            _ => StatusKind.Idle,
        };
    }

    private static StatusKind PinVaultStatusKind(string status) => status switch
    {
        "Unlocked" => StatusKind.Done,
        "Locked" => StatusKind.NeedsYou,
        "Empty" => StatusKind.Idle,
        _ => StatusKind.Idle,
    };

    [LoggerMessage(Level = LogLevel.Debug, Message = "Activated AspireApp screen ({Alias}).")]
    private static partial void Debug_ActivatedScreen(ILogger logger, string alias);

    [LoggerMessage(Level = LogLevel.Debug, Message = "AspireApp neuron ID unavailable during standalone activation.")]
    private static partial void Debug_NeuronIdUnavailable(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Optional Sovereign Observatory source '{Source}' unavailable.")]
    private static partial void Debug_ObservatoryReadOptional(ILogger logger, string source, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed executing roll-kernel against resource '{Resource}'.")]
    private static partial void Warn_RollKernelFailed(ILogger logger, string resource, Exception exception);
}
