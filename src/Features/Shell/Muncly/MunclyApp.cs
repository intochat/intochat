using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Neurons;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using IntoChat.OS.Apps;
using IntoChat.OS.Modules.Identity.Contracts.Connections;
using IntoChat.OS.Modules.Mcp;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.UI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.Muncly.Screens;

[Neuron("app.muncly")]
[Screen("app.muncly", Title = "Muncly CRM", Icon = "muncly", Category = "Business", Launch = AppLaunch.Maximized)]
public sealed class MunclyApp : EmbeddedWebConsoleBase<MunclyAppState>, INavigatedTo<BrowserNavArgs>, INavigatedFrom
{
    public const string AppName = "muncly";
    public const string ConnectFormKey = "muncly-connect";
    public const string DefaultMcpServerName = "muncly-crm";
    public const double ConnectCardWidth = 520;

    private IConfiguration? Configuration { get; }
    private ISecretVaultPort? SecretVaultPort { get; }
    private IConnectionSecretBinder? ConnectionSecretBinder { get; }
    private readonly ILogger _logger;
    private IEgress? Egress { get; }

    public MunclyApp() : this(null, null, null, null, null) { }

    [ActivatorUtilitiesConstructor]
    public MunclyApp(
        IConfiguration? configuration = null,
        ISecretVaultPort? secretVaultPort = null,
        ILogger<MunclyApp>? logger = null,
        IConnectionSecretBinder? connectionSecretBinder = null,
        IEgress? egress = null)
    {
        Egress = egress;
        Configuration = configuration;
        SecretVaultPort = secretVaultPort;
        _logger = (ILogger?)logger ?? NullLogger<MunclyApp>.Instance;
        ConnectionSecretBinder = connectionSecretBinder;
    }

    public static AppBundle Bundle => AppBundle.FromScreen<MunclyApp>(
        AppName,
        "2.0.0",
        description: "Muncly CRM workspace with embedded web app and authenticated MCP access for agents.",
        operations:
        [
            new("open", "Open Muncly CRM at the root or a specific object/record deep-link."),
            new("connect", "Connect to a Muncly CRM https endpoint."),
            new("reload", "Reload the active Muncly CRM frame."),
            new(UiNavigateTo.SignalAlias, "Navigate into Muncly CRM with typed BrowserNavArgs."),
            new(UiNavigateFrom.SignalAlias, "Evaluate departure rules before leaving Muncly CRM."),
        ]);

    public new MunclyAppState State => base.State;

    public View Render() => PreviewView(State);

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken);
        await FollowChild<IFormControl, Submitted>(ConnectFormKey);
        var hydrated = await CheckEmbedAsync(await HydrateFromConnectionAsync(State, cancellationToken), cancellationToken);
        if (hydrated != State) { await Show(hydrated); }
    }

    public async Task OnNavigatedTo(NavigationArrival<BrowserNavArgs> arrival, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(arrival);
        var basis = await HydrateFromConnectionAsync(State, cancellationToken);
        var decision = basis.ApplyNavigation(arrival.Args, arrival.Transition);
        if (decision.IsAccepted && basis != State && decision.Next == basis) { await Show(basis); return; }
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
        return departure.Force && State.NavigationLocked ? Store(State with { NavigationLocked = false }) : Task.CompletedTask;
    }

    [On]
    public async Task OnSubmitted(Submitted submitted)
    {
        ArgumentNullException.ThrowIfNull(submitted);
        if (!string.Equals(SignalChild, ConnectFormKey, StringComparison.Ordinal)) { return; }
        var rawUrl = submitted.Values.TryGetValue("url", out var u) && !string.IsNullOrWhiteSpace(u) ? u.Trim() : MunclyAppState.DefaultBaseUrl;
        var tokenRef = submitted.SecretRefs is not null && submitted.SecretRefs.TryGetValue("token", out var tRef) ? tRef : null;
        await ConnectViaMcpConnectionAsync(rawUrl, tokenRef, CancellationToken.None);
    }

    [On]
    public async Task Open(MunclyOpen request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var basis = await HydrateFromConnectionAsync(State, CancellationToken.None);
        var path = !string.IsNullOrWhiteSpace(request.Path) ? request.Path : request.Input;
        await ApplyDecisionAsync(basis.OpenPath(path, request.ObjectName, request.RecordId, request.BaseUrl));
    }

    [On]
    public Task Connect(MunclyConnect request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return ConnectViaMcpConnectionAsync(request.BaseUrl ?? request.Value, tokenRef: null, CancellationToken.None);
    }

    [On]
    public Task Reload(MunclyReload _) => ApplyDecisionAsync(State.Reload());

    protected override Node Render(MunclyAppState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (!state.IsConfiguredEndpoint) { return RenderDisconnected(state); }
        var (windowStatus, windowLabel) = StatusDisplay(state);
        var hasFault = state.ConnectionStatus is ConnectionStatus.Failing or ConnectionStatus.Expired;
        var browser = WebBrowser(state.CurrentUrl, "Muncly CRM", key: "muncly-browser", height: 920, executionMode: "wasm-ui", automationName: "Muncly CRM", chrome: "frameless", embedBlocked: state.EmbedBlocked);
        Node? toolbar = hasFault ? FaultToolbar(windowLabel) : null;
        Node body = hasFault ? VStack(Space.Sm)[FaultCard(state, windowLabel), browser] : browser;
        return AppShell("muncly-shell", null, body, toolbar, null, "Muncly CRM", state.LastTransition, !hasFault, windowStatus, windowLabel, state.CurrentUrl);
    }

    private Node RenderDisconnected(MunclyAppState state)
    {
        const string settingsIntent = "os://window/settings?section=apps/muncly";
        const string connectionsIntent = "os://window/settings?section=connections";
        var toolbar = AdaptiveToolbar("Muncly CRM", subtitle: "Disconnected — enter your CRM URL and sealed MCP Bearer token", actions:
        [
            StatusPill(state.ConnectionStatus is ConnectionStatus.Failing or ConnectionStatus.Expired ? StatusKind.Error : StatusKind.Idle, state.ConnectionStatus == ConnectionStatus.Disconnected ? "Not connected" : state.ConnectionStatus.ToString()),
            GhostButton("App settings", "settings").Key("muncly:settings").Small().WithIntent(IntentKind.OpenWindow, settingsIntent).ToNode(),
        ], maxVisibleActions: 2, automationName: "Muncly CRM toolbar");
        var form = Child<IFormControl, FormProps>(ConnectFormKey, new FormProps([new FormInput("url", "CRM URL", Value: MunclyAppState.DefaultBaseUrl, Placeholder: MunclyAppState.DefaultBaseUrl, MaxLength: 512), new FormInput("token", "MCP Bearer Token", FormFieldKind.Secret, Placeholder: "crm_…")], "Connect Muncly CRM", AutomationName: "Connect Muncly CRM"));
        var card = Card("Connect Muncly CRM", "Bring your Muncly CRM workspace and its tools into your brain. Your token is sealed in your vault; apps only see a reference.").Style(OsMixStyles.Card())[
            VStack(Space.Md)[
                !string.IsNullOrWhiteSpace(state.ConnectionDetail)
                    ? ErrorBoundaryCard("Could not connect to Muncly CRM", state.ConnectionDetail!, detail: $"Endpoint: {state.BaseUrl}", retryLabel: "Retry Connect", retryCommand: Sends(new MunclyConnect(state.BaseUrl)))
                    : Empty("Muncly CRM workspace disconnected", "Enter your CRM endpoint and Bearer token below, or manage MCP permissions in App settings."),
                form,
                OverflowSafeActionRow([
                    GhostButton("App settings", "settings").Key("muncly:connect-settings").Small().WithIntent(IntentKind.OpenWindow, settingsIntent).ToNode(),
                    GhostButton("Connections", "plug").Key("muncly:connections").Small().WithIntent(IntentKind.OpenWindow, connectionsIntent).ToNode(),
                ], maxVisible: 2, automationName: "Muncly CRM settings links")
            ]
        ];
        return BuildCenteredCardShell("muncly-shell", "Muncly CRM", toolbar, card, ConnectCardWidth, state.LastTransition);
    }

    private static Node FaultToolbar(string windowLabel) => AdaptiveToolbar("Muncly CRM", subtitle: windowLabel, actions:
    [
        Button("Reload", Icons.RefreshCw).Key("muncly:reload").Small().Sends(new MunclyReload()).ToNode(),
        GhostButton("App settings", "settings").Key("muncly:fault-settings").Small().WithIntent(IntentKind.OpenWindow, "os://window/settings?section=apps/muncly").ToNode(),
    ], maxVisibleActions: 2, automationName: "Muncly CRM recovery toolbar");

    private static Node FaultCard(MunclyAppState state, string windowLabel) => ErrorBoundaryCard(
        state.ConnectionStatus == ConnectionStatus.Expired ? "Muncly CRM sign-in expired" : "Muncly CRM unreachable",
        state.ConnectionDetail ?? windowLabel,
        detail: $"Endpoint: {state.CurrentUrl}",
        retryLabel: "Reload",
        retryCommand: Sends(new MunclyReload()));

    private static (string Status, string Label) StatusDisplay(MunclyAppState state) => state.ConnectionStatus switch
    {
        ConnectionStatus.Connected => ("ok", $"Connected · {state.ToolCount} MCP tool(s)"),
        ConnectionStatus.Expired => ("error", "Sign-in expired · open App settings"),
        ConnectionStatus.Failing => ("error", string.IsNullOrWhiteSpace(state.ConnectionDetail) ? "Unreachable · open App settings" : $"Unreachable: {state.ConnectionDetail}"),
        _ => ("working", "Connecting…"),
    };

    private async Task ConnectViaMcpConnectionAsync(string? rawUrl, string? tokenRef, CancellationToken ct)
    {
        var decision = State.ConnectEndpoint(rawUrl);
        if (!decision.IsAccepted) { await ApplyDecisionAsync(decision); return; }
        var next = decision.Next!;
        var (status, toolCount, detail) = await BindEndpointAsync(MunclyAppState.BuildMcpEndpointUrl(rawUrl!), tokenRef, next.ToolCount, ct);
        next = await CheckEmbedAsync(next, ct);
        await Show(next with { ConnectionStatus = status, ToolCount = toolCount, ConnectionDetail = detail, Status = status == ConnectionStatus.Connected ? $"Muncly CRM · Connected ({toolCount} tool(s))" : $"Muncly CRM · {status}" });
    }

    private async Task<(ConnectionStatus Status, int ToolCount, string? Detail)> BindEndpointAsync(string mcpUrl, string? tokenRef, int defaultToolCount, CancellationToken ct)
    {
        if (TryConnectionId() is not { } connId) { return (ConnectionStatus.Connected, defaultToolCount, null); }
        try
        {
            var prior = await ReadServerStateOptionalAsync(connId, ct);
            var (status, detail, serverState) = await ConnectWithTokenOrServerAsync(connId, mcpUrl, tokenRef, prior, ct);
            if (prior is null && serverState is { Connected: true, ConfirmationMode: McpConfirmationMode.None })
            {
                serverState = await Brain.Get<IMcpToolConnection>(connId).Configure(new McpConnectionConfig(serverState.Url, serverState.Title, serverState.HeaderName, serverState.HeaderPrefix, serverState.AllowedTools, McpConfirmationMode.Changes), ct);
            }

            return (serverState?.Connected == true ? ConnectionStatus.Connected : status, serverState is not null ? CountTools(serverState) : defaultToolCount, detail);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _logger.LogDebug(error, "Connecting Muncly MCP connection neuron failed; keeping endpoint state.");
            return (ConnectionStatus.Failing, defaultToolCount, error.Message);
        }
    }

    private async Task<(ConnectionStatus Status, string? Detail, McpServerState? Server)> ConnectWithTokenOrServerAsync(
        NeuronId connId, string mcpUrl, string? tokenRef, McpServerState? prior, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(tokenRef))
        {
            var connView = await BindBearerAsync(connId, mcpUrl, tokenRef, ct);
            var server = await ReadServerStateOptionalAsync(connId, ct);
            return (connView.Status, connView.Detail, server);
        }

        var connected = await Brain.Get<IMcpToolConnection>(connId).ConnectServer(new McpConnectionConfig(mcpUrl, "Muncly CRM", AllowedTools: prior?.AllowedTools, ConfirmationMode: prior?.ConfirmationMode ?? McpConfirmationMode.Changes), ct);
        return (connected.Connected ? ConnectionStatus.Connected : ConnectionStatus.Failing, connected.Error, connected);
    }

    private async Task<ConnectionView> BindBearerAsync(NeuronId connId, string mcpUrl, string tokenRef, CancellationToken ct)
    {
        if (ConnectionSecretBinder is not null)
        {
            var fullKey = ConnectionKeys.For(connId.Brain.Value, IMcpToolConnection.TypeName, DefaultMcpServerName);
            return await ConnectionSecretBinder.BindAsync(connId.Brain, IMcpToolConnection.TypeName, fullKey, "bearer-token", tokenRef, token => SerializeMcpBearerPayload(mcpUrl, token), probe: true, ct);
        }

        var bearerToken = await ResolveSecretRefAsync(tokenRef, ct) ?? throw new InvalidOperationException("Failed to unseal Muncly Bearer token from vault.");
        var connView = await Brain.Get<IConnection>(connId).Connect("bearer-token", SerializeMcpBearerPayload(mcpUrl, bearerToken));
        try { return await Brain.Get<IConnection>(connId).Probe(); }
        catch (Exception error) when (error is not OperationCanceledException) { _logger.LogDebug(error, "IConnection.Probe after Muncly Connect failed."); return connView; }
    }

    private async Task<McpServerState?> ReadServerStateOptionalAsync(NeuronId connId, CancellationToken ct)
    {
        try { var state = await Brain.Get<IMcpToolConnection>(connId).ReadState(ct); return string.IsNullOrWhiteSpace(state.Url) ? null : state; }
        catch (Exception error) when (error is not OperationCanceledException) { _logger.LogDebug(error, "IMcpToolConnection.ReadState optional."); return null; }
    }

    private async Task<MunclyAppState> HydrateFromConnectionAsync(MunclyAppState state, CancellationToken ct)
    {
        if (TryConnectionId() is { } connId && await ReadServerStateOptionalAsync(connId, ct) is { } mcp && MunclyAppState.IsValidEndpoint(mcp.Url))
        {
            var origin = MunclyAppState.NormalizeBaseUrlOrFallback(mcp.Url);
            var toolCount = CountTools(mcp);
            var status = mcp.Connected ? ConnectionStatus.Connected : !string.IsNullOrWhiteSpace(mcp.Error) ? ConnectionStatus.Failing : ConnectionStatus.Disconnected;
            return state with { BaseUrl = origin, IsConfiguredEndpoint = mcp.Connected || state.IsConfiguredEndpoint, ConnectionStatus = status, ToolCount = toolCount, ConnectionDetail = mcp.Error, Status = mcp.Connected ? $"Muncly CRM · Connected ({toolCount} tool(s))" : $"Muncly CRM · {new Uri(origin).Host}" };
        }

        if (!state.IsConfiguredEndpoint && Configuration?[MunclyAppState.ConfiguredUrlKey] is { } cfg && MunclyAppState.IsValidEndpoint(cfg))
        {
            var normalized = MunclyAppState.NormalizeBaseUrlOrFallback(cfg);
            return state with { BaseUrl = normalized, IsConfiguredEndpoint = true, Status = $"Muncly CRM · {new Uri(normalized).Host}" };
        }

        return state;
    }

    private async Task<string?> ResolveSecretRefAsync(string secretRef, CancellationToken ct)
    {
        if (SecretVaultPort is null) { return null; }
        try
        {
            var resolved = await SecretVaultPort.Resolve(new SecretRef { Reference = secretRef.Trim(), Label = "MCP Bearer Token", Status = SecretStatus.Set }, ct);
            return resolved.Status == SecretVaultStatus.Ok && !string.IsNullOrWhiteSpace(resolved.Value) ? resolved.Value.Trim() : null;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _logger.LogDebug(error, "ISecretVaultPort.Resolve failed for Muncly Bearer token.");
            return null;
        }
    }

    private static int CountTools(McpServerState state) => (state.Tools ?? []).Count(static t => !string.IsNullOrWhiteSpace(t.Name));

    private static string SerializeMcpBearerPayload(string mcpUrl, string token) => JsonSerializer.Serialize(
        new Dictionary<string, string>(StringComparer.Ordinal) { ["url"] = mcpUrl, ["title"] = "Muncly CRM", ["header"] = "Authorization", ["prefix"] = "Bearer ", ["token"] = token },
        MunclyJsonContext.Default.DictionaryStringString);

    private async Task<MunclyAppState> CheckEmbedAsync(MunclyAppState state, CancellationToken ct)
    {
        if (!state.IsConfiguredEndpoint || Egress is null || string.Equals(state.EmbedCheckedFor, state.BaseUrl, StringComparison.Ordinal)) { return state; }
        var blocked = await EmbedPolicy.CheckAsync(Egress.Client(EmbedPolicy.HttpClientName), state.BaseUrl, _logger, ct);
        return state with { EmbedBlocked = blocked, EmbedCheckedFor = state.BaseUrl };
    }

    private NeuronId? TryConnectionId()
        => ResolveBrainId(error => _logger.LogDebug(error, "Muncly brain id is unavailable during detached preview.")) is { Value.Length: > 0 } b
            ? IMcpToolConnection.NeuronIdOf(b, DefaultMcpServerName)
            : null;
}
