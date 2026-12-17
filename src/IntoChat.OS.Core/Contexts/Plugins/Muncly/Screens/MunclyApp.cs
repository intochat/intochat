/*
# Muncly CRM
Role: Operator
Shipped: true
Operations: open, connect, reload, ui.navigate-to, ui.navigate-from

Built-in Muncly CRM workspace app (`app.muncly`) bound directly to `{brain}/connection/mcp/muncly-crm`
with server-side FormControl onboarding. Once connected the window is the embedded CRM alone; its connection, MCP tools,
re-probe, disconnect and Ino access live in Settings > Apps > Muncly CRM (`MunclySettings`) and Settings > Connections.
*/
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Identity.Contracts.Connections;
using IntoChat.OS.Modules.Mcp;
using IntoChat.OS.UI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.Muncly.Screens;

[Neuron("app.muncly")]
[Screen("app.muncly", Title = "Muncly CRM", Icon = "muncly", Category = "Business", Launch = AppLaunch.Maximized)]
public sealed class MunclyApp : EmbeddedWebApp<MunclyAppState>, INavigatedTo<BrowserNavArgs>, INavigatedFrom
{
    public const string AppName = "muncly";
    public const string ConnectFormKey = "muncly-connect";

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
        await FollowChild<IMunclyFormControl, Submitted>(ConnectFormKey);
        _logger.LogDebug("Activated MunclyApp screen.");
        var hydrated = await CheckEmbedAsync(await HydrateFromConnectionAsync(State, cancellationToken), cancellationToken);
        if (hydrated != State)
        {
            await Show(hydrated);
        }
    }

    public async Task OnNavigatedTo(NavigationArrival<BrowserNavArgs> arrival, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(arrival);
        var basis = await HydrateFromConnectionAsync(State, cancellationToken);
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
        return departure.Force && State.NavigationLocked
            ? Store(State with { NavigationLocked = false })
            : Task.CompletedTask;
    }

    [On]
    public async Task OnSubmitted(Submitted submitted)
    {
        ArgumentNullException.ThrowIfNull(submitted);
        if (!string.Equals(SignalChild, ConnectFormKey, StringComparison.Ordinal))
        {
            return;
        }

        var rawUrl = submitted.Values.TryGetValue("url", out var u) && !string.IsNullOrWhiteSpace(u)
            ? u.Trim()
            : MunclyAppState.DefaultBaseUrl;
        var tokenRef = submitted.SecretRefs is not null && submitted.SecretRefs.TryGetValue("token", out var tRef)
            ? tRef
            : null;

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
    public Task Reload(MunclyReload _)
        => ApplyDecisionAsync(State.Reload());

    protected override Node Render(MunclyAppState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        const string settingsIntent = "os://window/settings?section=apps/muncly";
        const string connectionsIntent = "os://window/settings?section=connections";

        if (!state.IsConfiguredEndpoint)
        {
            var disconnectedToolbar = AdaptiveToolbar(
                "Muncly CRM",
                subtitle: "Disconnected — enter your CRM URL and sealed MCP Bearer token",
                actions:
                [
                    StatusPill(
                        state.ConnectionStatus is ConnectionStatus.Failing or ConnectionStatus.Expired ? StatusKind.Error : StatusKind.Idle,
                        state.ConnectionStatus == ConnectionStatus.Disconnected ? "Not connected" : state.ConnectionStatus.ToString()),
                    GhostButton("App settings", "settings")
                        .Key("muncly:settings")
                        .Small()
                        .WithIntent(IntentKind.OpenWindow, settingsIntent)
                        .ToNode(),
                ],
                maxVisibleActions: 2,
                automationName: "Muncly CRM toolbar");

            var form = Child<IMunclyFormControl, FormProps>(ConnectFormKey, new FormProps(
                [
                    new FormInput("url", "CRM URL", Value: MunclyAppState.DefaultBaseUrl, Placeholder: MunclyAppState.DefaultBaseUrl, MaxLength: 512),
                    new FormInput("token", "MCP Bearer Token", FormFieldKind.Secret, Placeholder: "crm_…"),
                ],
                "Connect Muncly CRM",
                AutomationName: "Connect Muncly CRM"));

            var setupCard = Card(
                "Connect Muncly CRM",
                "Bring your Muncly CRM workspace and its tools into your brain. Your token is sealed in your vault; apps only see a reference.")
                .Style(OsMixStyles.Card())[
                VStack(Space.Md)[
                    !string.IsNullOrWhiteSpace(state.ConnectionDetail)
                        ? ErrorBoundaryCard(
                            "Could not connect to Muncly CRM",
                            state.ConnectionDetail!,
                            detail: $"Endpoint: {state.BaseUrl}",
                            retryLabel: "Retry Connect",
                            retryCommand: Sends(new MunclyConnect(state.BaseUrl)))
                        : Empty(
                            "Muncly CRM workspace disconnected",
                            "Enter your CRM endpoint and Bearer token below, or manage MCP permissions in App settings."),
                    form,
                    OverflowSafeActionRow(
                        [
                            GhostButton("App settings", "settings")
                                .Key("muncly:connect-settings")
                                .Small()
                                .WithIntent(IntentKind.OpenWindow, settingsIntent)
                                .ToNode(),
                            GhostButton("Connections", "plug")
                                .Key("muncly:connections")
                                .Small()
                                .WithIntent(IntentKind.OpenWindow, connectionsIntent)
                                .ToNode(),
                        ],
                        maxVisible: 2,
                        automationName: "Muncly CRM settings links")
                ]
            ];

            // A centred 520px card, not a full-width bar.
            var centred = new Column([new Row([FlexSpacer(), setupCard, FlexSpacer()]) { Extents = [0, ConnectCardWidth, 0] }])
            {
                Padding = 32,
            };

            return AppShell(
                "muncly-shell",
                sidebar: null,
                body: centred,
                toolbar: disconnectedToolbar,
                inspector: null,
                automationName: "Muncly CRM",
                transition: state.LastTransition);
        }

        var (windowStatus, windowStatusLabel) = state.ConnectionStatus switch
        {
            ConnectionStatus.Connected => ("ok", $"Connected · {state.ToolCount} MCP tool(s)"),
            ConnectionStatus.Expired => ("error", "Sign-in expired · open App settings"),
            ConnectionStatus.Failing => ("error", string.IsNullOrWhiteSpace(state.ConnectionDetail) ? "Unreachable · open App settings" : $"Unreachable: {state.ConnectionDetail}"),
            _ => ("working", "Connecting…"),
        };

        var browser = WebBrowser(
            state.CurrentUrl,
            "Muncly CRM",
            key: "muncly-browser",
            height: 920,
            executionMode: "wasm-ui",
            automationName: "Muncly CRM",
            chrome: "frameless",
            embedBlocked: state.EmbedBlocked);

        var hasFault = state.ConnectionStatus is ConnectionStatus.Failing or ConnectionStatus.Expired;
        Node? toolbar = hasFault
            ? AdaptiveToolbar(
                "Muncly CRM",
                subtitle: windowStatusLabel,
                actions:
                [
                    Button("Reload", Icons.RefreshCw).Key("muncly:reload").Small().Sends(new MunclyReload()).ToNode(),
                    GhostButton("App settings", "settings").Key("muncly:fault-settings").Small().WithIntent(IntentKind.OpenWindow, settingsIntent).ToNode(),
                ],
                maxVisibleActions: 2,
                automationName: "Muncly CRM recovery toolbar")
            : null;

        Node body = hasFault
            ? VStack(Space.Sm)[
                ErrorBoundaryCard(
                    state.ConnectionStatus == ConnectionStatus.Expired ? "Muncly CRM sign-in expired" : "Muncly CRM unreachable",
                    state.ConnectionDetail ?? windowStatusLabel,
                    detail: $"Endpoint: {state.CurrentUrl}",
                    retryLabel: "Reload",
                    retryCommand: Sends(new MunclyReload())),
                browser
            ]
            : browser;

        return AppShell(
            "muncly-shell",
            sidebar: null,
            body: body,
            toolbar: toolbar,
            inspector: null,
            automationName: "Muncly CRM",
            transition: state.LastTransition,
            edgeToEdge: !hasFault,
            windowStatus: windowStatus,
            windowStatusLabel: windowStatusLabel,
            externalUrl: state.CurrentUrl);
    }

    public const double ConnectCardWidth = 520;
    private async Task ConnectViaMcpConnectionAsync(string? rawUrl, string? tokenRef, CancellationToken ct)
    {
        var decision = State.ConnectEndpoint(rawUrl);
        if (!decision.IsAccepted)
        {
            await ApplyDecisionAsync(decision);
            return;
        }

        var next = decision.Next!;
        var mcpUrl = MunclyAppState.BuildMcpEndpointUrl(rawUrl!);
        var connStatus = ConnectionStatus.Connected;
        var toolCount = next.ToolCount;
        string? detail = null;

        if (TryConnectionId() is { } connId)
        {
            try
            {
                // A reconnect keeps what the person chose in Settings > Apps > Muncly CRM: the tool selection (none while Ino is
                // off) and "Ask before changes". Disconnect leaves both on the connection; only a first connection gets defaults.
                var prior = await ReadPriorConfigurationAsync(connId, ct);
                McpServerState? serverState = null;
                if (ConnectionSecretBinder is { } binder && !string.IsNullOrWhiteSpace(tokenRef))
                {
                    var fullConnectionKey = ConnectionKeys.For(connId.Brain.Value, IMcpToolConnection.TypeName, MunclyOptions.DefaultMcpServerName);
                    var connView = await binder.BindAsync(
                        connId.Brain,
                        IMcpToolConnection.TypeName,
                        fullConnectionKey,
                        "bearer-token",
                        tokenRef,
                        formatValue: token => SerializeMcpBearerPayload(mcpUrl, token),
                        probe: true,
                        ct);
                    connStatus = connView.Status;
                    detail = connView.Detail;
                    try
                    {
                        serverState = await Brain.Get<IMcpToolConnection>(connId).ReadState(ct);
                    }
                    catch (Exception readError) when (readError is not OperationCanceledException)
                    {
                        _logger.LogDebug(readError, "IMcpToolConnection.ReadState after Muncly binder BindAsync failed.");
                    }
                }
                else if (!string.IsNullOrWhiteSpace(tokenRef))
                {
                    var bearerToken = await TryResolveSecretRefAsync(tokenRef, ct);
                    if (string.IsNullOrWhiteSpace(bearerToken))
                    {
                        throw new InvalidOperationException("Failed to unseal Muncly Bearer token from vault.");
                    }

                    var payload = SerializeMcpBearerPayload(mcpUrl, bearerToken);
                    var connView = await Brain.Get<IConnection>(connId).Connect("bearer-token", payload);
                    try
                    {
                        connView = await Brain.Get<IConnection>(connId).Probe();
                    }
                    catch (Exception probeError) when (probeError is not OperationCanceledException)
                    {
                        _logger.LogDebug(probeError, "IConnection.Probe after Muncly Connect failed.");
                    }

                    connStatus = connView.Status;
                    detail = connView.Detail;
                    try
                    {
                        serverState = await Brain.Get<IMcpToolConnection>(connId).ReadState(ct);
                    }
                    catch (Exception readError) when (readError is not OperationCanceledException)
                    {
                        _logger.LogDebug(readError, "IMcpToolConnection.ReadState after Muncly Connect failed.");
                    }
                }
                else
                {
                    serverState = await Brain.Get<IMcpToolConnection>(connId).ConnectServer(
                        new McpConnectionConfig(
                            mcpUrl,
                            "Muncly CRM",
                            AllowedTools: prior?.AllowedTools,
                            ConfirmationMode: prior?.ConfirmationMode ?? McpConfirmationMode.Changes),
                        ct);
                    connStatus = serverState.Connected ? ConnectionStatus.Connected : ConnectionStatus.Failing;
                    detail = serverState.Error;
                }

                // A new connection starts with "Ask before changes" on: Ino asks before every call that creates, updates or deletes.
                if (prior is null && serverState is { Connected: true, ConfirmationMode: McpConfirmationMode.None })
                {
                    serverState = await Brain.Get<IMcpToolConnection>(connId).Configure(
                        new McpConnectionConfig(serverState.Url, serverState.Title, serverState.HeaderName, serverState.HeaderPrefix, serverState.AllowedTools, McpConfirmationMode.Changes),
                        ct);
                }

                if (serverState is not null)
                {
                    toolCount = CountTools(serverState);
                    if (serverState.Connected)
                    {
                        connStatus = ConnectionStatus.Connected;
                    }
                }
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                _logger.LogDebug(error, "Connecting Muncly MCP connection neuron failed; keeping endpoint state.");
                connStatus = ConnectionStatus.Failing;
                detail = error.Message;
            }
        }

        next = await CheckEmbedAsync(next, ct);
        await Show(next with
        {
            ConnectionStatus = connStatus,
            ToolCount = toolCount,
            ConnectionDetail = detail,
            Status = connStatus == ConnectionStatus.Connected
                ? $"Muncly CRM · Connected ({toolCount} tool(s))"
                : $"Muncly CRM · {connStatus}",
        });
    }

    private async Task<MunclyAppState> HydrateFromConnectionAsync(MunclyAppState state, CancellationToken ct)
    {
        if (TryConnectionId() is { } connId)
        {
            try
            {
                var mcpState = await Brain.Get<IMcpToolConnection>(connId).ReadState(ct);
                if (!string.IsNullOrWhiteSpace(mcpState.Url) && MunclyAppState.IsValidEndpoint(mcpState.Url))
                {
                    var normalizedOrigin = MunclyAppState.NormalizeBaseUrlOrFallback(mcpState.Url);
                    var toolCount = CountTools(mcpState);
                    var status = mcpState.Connected
                        ? ConnectionStatus.Connected
                        : !string.IsNullOrWhiteSpace(mcpState.Error)
                            ? ConnectionStatus.Failing
                            : ConnectionStatus.Disconnected;

                    return state with
                    {
                        BaseUrl = normalizedOrigin,
                        IsConfiguredEndpoint = mcpState.Connected || state.IsConfiguredEndpoint,
                        ConnectionStatus = status,
                        ToolCount = toolCount,
                        ConnectionDetail = mcpState.Error,
                        Status = mcpState.Connected
                            ? $"Muncly CRM · Connected ({toolCount} tool(s))"
                            : $"Muncly CRM · {new Uri(normalizedOrigin).Host}",
                    };
                }
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                _logger.LogDebug(error, "IMcpToolConnection.ReadState is optional when hydrating MunclyApp.");
            }
        }

        if (!state.IsConfiguredEndpoint)
        {
            var configured = Configuration?[MunclyAppState.ConfiguredUrlKey];
            if (MunclyAppState.IsValidEndpoint(configured))
            {
                var normalized = MunclyAppState.NormalizeBaseUrlOrFallback(configured);
                return state with
                {
                    BaseUrl = normalized,
                    IsConfiguredEndpoint = true,
                    Status = $"Muncly CRM · {new Uri(normalized).Host}",
                };
            }
        }

        return state;
    }

    private static int CountTools(McpServerState state)
        => (state.Tools ?? []).Count(static t => !string.IsNullOrWhiteSpace(t.Name));

    private async Task<string?> TryResolveSecretRefAsync(string? secretRef, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(secretRef) || SecretVaultPort is null)
        {
            return null;
        }

        try
        {
            var resolved = await SecretVaultPort.Resolve(
                new SecretRef { Reference = secretRef.Trim(), Label = "MCP Bearer Token", Status = SecretStatus.Set },
                ct);
            return resolved.Status == SecretVaultStatus.Ok && !string.IsNullOrWhiteSpace(resolved.Value)
                ? resolved.Value.Trim()
                : null;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _logger.LogDebug(error, "ISecretVaultPort.Resolve failed for Muncly Bearer token.");
            return null;
        }
    }

    private static string SerializeMcpBearerPayload(string mcpUrl, string token)
        => JsonSerializer.Serialize(
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["url"] = mcpUrl,
                ["title"] = "Muncly CRM",
                ["header"] = "Authorization",
                ["prefix"] = "Bearer ",
                ["token"] = token,
            },
            IntoChat.OS.Modules.Plugins.PluginsPascalJsonContext.Default.DictionaryStringString);

    // Asks the CRM once per address whether it lets IntoChat frame it; the answer decides between the frame and the card.
    private async Task<MunclyAppState> CheckEmbedAsync(MunclyAppState state, CancellationToken ct)
    {
        if (!state.IsConfiguredEndpoint || Egress is null || string.Equals(state.EmbedCheckedFor, state.BaseUrl, StringComparison.Ordinal))
        {
            return state;
        }

        var blocked = await EmbedPolicy.CheckAsync(Egress.Client(EmbedPolicy.HttpClientName), state.BaseUrl, _logger, ct);
        _logger.LogDebug("Muncly CRM at {Url} {Verdict} framing.", state.BaseUrl, blocked ? "refuses" : "allows");
        return state with { EmbedBlocked = blocked, EmbedCheckedFor = state.BaseUrl };
    }

    // The connection's configuration from before this connect, or null when Muncly CRM was never connected in this brain. A
    // failed read fails the connect rather than falling back to defaults that would hand Ino every tool.
    private async Task<McpServerState?> ReadPriorConfigurationAsync(NeuronId connId, CancellationToken ct)
    {
        var state = await Brain.Get<IMcpToolConnection>(connId).ReadState(ct);
        return string.IsNullOrWhiteSpace(state.Url) ? null : state;
    }

    private NeuronId? TryConnectionId()
    {
        var brain = ResolveBrainId(error => _logger.LogDebug(error, "Muncly brain id is unavailable during detached preview."));
        return brain is { Value.Length: > 0 } b
            ? IMcpToolConnection.NeuronIdOf(b, MunclyOptions.DefaultMcpServerName)
            : null;
    }
}
