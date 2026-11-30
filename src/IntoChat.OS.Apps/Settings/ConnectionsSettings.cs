using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Host.Webhooks;
using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Catalog;
using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Components;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using IntoChat.OS.Modules.Identity.Contracts.Connections;
using IntoChat.OS.Modules.Mcp;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.UI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Apps.Settings;

public sealed record ConnectionsSettingsState(
    string Section = "connections",
    string? SubPage = null,
    SettingsConnectionRow[]? ActiveConnections = null,
    SettingsConnectorOffer[]? AvailableConnectors = null,
    McpServerRow[]? McpServers = null,
    IReadOnlyList<string>? FriendGrants = null,
    string[]? ManagedControls = null,
    bool? WebhooksTunnelOn = null,
    bool WebhooksTunnelManaged = false,
    bool WebhooksTunnelOwner = false)
{
    // A control the brain admin listed in SETTINGS_MANAGED is drawn disabled and refused here.
    public bool IsManaged(string control) => (ManagedControls ?? []).Contains(control, StringComparer.Ordinal);

    public ConnectionsSettingsState() : this("connections") { }

    [JsonIgnore] public string? DeviceFlowId { get; init; }
    [JsonIgnore] public string? DeviceFlowUserCode { get; init; }
    [JsonIgnore] public string? DeviceFlowVerificationUri { get; init; }
    [JsonIgnore] public string? DeviceFlowStatus { get; init; }

    [Invariant("Active connection keys are non-empty and unique."), JsonIgnore]
    public bool ValidConnectionsInvariant =>
        (ActiveConnections ?? []).All(static c => !string.IsNullOrWhiteSpace(c.Key))
        && (ActiveConnections ?? []).Select(static c => c.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count() == (ActiveConnections ?? []).Length;
}

/// <summary>
/// Bounded-context Settings sub-screen for Connections (Catalog, GitHub Device Flow &amp; PAT,
/// Muncly CRM, OAuth connectors, MCP servers) and Files mounts.
/// </summary>
[Neuron("settings.connections")]
public sealed partial class ConnectionsSettings : AggregateScreen<ConnectionsSettingsState>
{
    [Slot(Key = "main", Required = false)] private partial IConnectionCatalog? ConnectionCatalog { get; }
    [Slot(Required = false)] private partial SlotCollection<IConnection> Connections { get; }
    [Slot(Required = false)] private partial SlotCollection<IConnectionInbound> ConnectionInbounds { get; }
    [Slot(Required = false)] private partial SlotCollection<IMcpToolConnection> McpServers { get; }

    public ISecretVaultPort? SecretVaultPort { get; }
    public IOAuthDeviceFlow? OAuthDeviceFlow { get; }
    public IConnectionSecretBinder? ConnectionSecretBinder { get; }
    public IReadOnlyList<ConnectorDefinition>? Connectors { get; }
    public IBrainObserver? Observer { get; }
    public IOptions<McpModuleOptions>? McpOptions { get; }
    public IConfiguration? Configuration { get; }
    public TunnelSwitch? TunnelSwitch { get; }
    public IIdentityClient? Identity { get; }

    public ConnectionsSettings() : this(null, null, null, null, null, null, null, null, null) { }

    [ActivatorUtilitiesConstructor]
    public ConnectionsSettings(
        ISecretVaultPort? secretVaultPort = null,
        IOAuthDeviceFlow? oauthDeviceFlow = null,
        IConnectionSecretBinder? connectionSecretBinder = null,
        IReadOnlyList<ConnectorDefinition>? connectors = null,
        IBrainObserver? observer = null,
        IOptions<McpModuleOptions>? mcpOptions = null,
        IConfiguration? configuration = null,
        TunnelSwitch? tunnelSwitch = null,
        IIdentityClient? identity = null)
    {
        SecretVaultPort = secretVaultPort;
        OAuthDeviceFlow = oauthDeviceFlow;
        ConnectionSecretBinder = connectionSecretBinder;
        Connectors = connectors;
        Observer = observer;
        McpOptions = mcpOptions;
        Configuration = configuration;
        TunnelSwitch = tunnelSwitch;
        Identity = identity;
    }

    private static readonly SettingsConnectorOffer[] DefaultConnectorOffers =
    [
        new("github", "GitHub", ["device", "oauth", "pat"], "GitHub"),
        new("muncly", "Muncly CRM", ["bearer-token"], "Muncly CRM"),
        new("google-drive", "Google Drive", ["oauth"], "Google Drive"),
        new("gmail", "Gmail", ["oauth"], "Gmail"),
        new("salesforce", "Salesforce", ["oauth"], "Salesforce"),
        new("mcp", "MCP Servers", ["bearer-token"], "MCP"),
    ];

    protected override string Title => State.Section == "files" ? "Files" : "Connections";

    private ILogger Log => GetLogger();

    private SettingsChildren ChildBuilders => new(
        Child<IToggleSwitchControl, ToggleSwitchProps>,
        Child<IComboBoxControl, ComboBoxProps>,
        Child<IFormControl, FormProps>);

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken);
        await FollowChild<IFormControl, Submitted>(SettingsControls.GitHubPat);
        await FollowChild<IFormControl, Submitted>(SettingsControls.MunclyConnect);
        await FollowChild<IFormControl, Submitted>(SettingsControls.McpAddForm);
        await FollowChild<IToggleSwitchControl, Toggled>(SettingsControls.WebhooksTunnel);
    }

    // The webhooks tunnel switch is machine-wide: only on a machine that can run one, only for the install's owner (the verified
    // owner of its home brain, read from the directory), and refused when configuration or the brain admin fixes it.
    [On]
    public async Task OnToggled(Toggled toggled)
    {
        ArgumentNullException.ThrowIfNull(toggled);
        if (SignalChild != SettingsControls.WebhooksTunnel || TunnelSwitch is not { } tunnel || tunnel.IsOn == toggled.IsOn) { return; }
        var owner = await CallerOwnsMachineAsync();
        if (tunnel.IsManaged || State.IsManaged(SettingsControls.WebhooksTunnel) || !owner)
        {
            await Show(State with { WebhooksTunnelOn = tunnel.IsOn, WebhooksTunnelManaged = tunnel.IsManaged, WebhooksTunnelOwner = owner });
            return;
        }

        tunnel.Set(toggled.IsOn);
        await Show(State with { WebhooksTunnelOn = tunnel.IsOn, WebhooksTunnelOwner = true });
    }

    private async Task<bool> CallerOwnsMachineAsync()
    {
        if (Identity is not { } identity || Context.Caller?.For is not { } person) { return false; }
        try
        {
            var owner = await BrainOwners.VerifiedOwnerAsync(identity, IntoChatOSNames.DefaultOwnerBrainId);
            return owner is not null && owner.OwnerPrincipalId == person.Principal && owner.AccountId == person.Account;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Log.LogDebug(error, "The install owner could not be read; the tunnel switch stays read-only.");
            return false;
        }
    }

    public Task<ConnectionsSettingsState> ReadState() => Task.FromResult(State);

    public async Task<SettingsActionResult> Sync(string section, string? subPage, string[]? managedControls = null)
    {
        var next = await RefreshProjectionAsync(State with { Section = section, SubPage = subPage, ManagedControls = managedControls ?? [] });
        next = next with
        {
            WebhooksTunnelOn = TunnelSwitch?.IsOn,
            WebhooksTunnelManaged = TunnelSwitch?.IsManaged ?? false,
            WebhooksTunnelOwner = TunnelSwitch is not null && await CallerOwnsMachineAsync(),
        };
        await Show(next);
        return new SettingsActionResult($"Settings · {section}");
    }

    [On] public Task OnSync(SettingsSubScreenSync sync) => Sync(sync.Section, sync.SubPage, sync.ManagedControls);
    [On] public Task OnNavigate(SettingsNavigate nav) => Publish(new SettingsSubScreenNavRequested(nav.Section, nav.SubPage, nav.Sheet));
    [On] public Task OnGoBack(SettingsGoBack _) => Publish(new SettingsSubScreenNavRequested(GoBack: true));
    [On] public Task OnRefreshConnections(SettingsRefreshConnections req) => Report(RefreshConnections(req));
    [On] public Task OnProbeConnection(SettingsProbeConnection req) => Report(ProbeConnection(req));
    [On] public Task OnDisconnectConnection(SettingsDisconnectConnection req) => Report(DisconnectConnection(req));
    [On] public Task OnStartDeviceFlow(SettingsStartDeviceFlow req) => Report(StartDeviceFlow(req));
    [On] public Task OnCompleteDeviceFlow(SettingsCompleteDeviceFlow req) => Report(CompleteDeviceFlow(req));
    [On] public Task OnMcpAdd(SettingsMcpAdd req) => Report(McpAdd(req));
    [On] public Task OnMcpRemove(SettingsMcpRemove req) => Report(McpRemove(req));

    // Settings hears every action's outcome: it shows the status, or the rejection banner and the Rejected an operation caller reads.
    private async Task Report(Task<SettingsActionResult> action) => await Publish((await action).ToOutcome());

    public async Task<SettingsActionResult> RefreshConnections(SettingsRefreshConnections request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.ConnectionKey is not null && string.IsNullOrWhiteSpace(request.ConnectionKey) && string.IsNullOrWhiteSpace(request.FriendApp))
        {
            var refused = Decision.Check("register-connection", SettingsRules.ValidateConnectionKey(request.ConnectionKey))!;
            return SettingsActionResult.Refused(refused.Rejection);
        }

        var refreshed = await RefreshProjectionAsync(State);
        if (!string.IsNullOrWhiteSpace(request.ConnectionKey) || !string.IsNullOrWhiteSpace(request.FriendApp))
        {
            refreshed = ApplyManualConnectionRegistration(refreshed, request.ConnectionKey, request.FriendApp);
        }

        await Show(refreshed);
        return new SettingsActionResult("Connections refreshed.");
    }

    public async Task<SettingsActionResult> StartDeviceFlow(SettingsStartDeviceFlow request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (OAuthDeviceFlow is not { } flow)
        {
            const string msg = "OAuth Device Flow is unavailable in this host.";
            await Show(State with { DeviceFlowStatus = msg });
            return new SettingsActionResult(msg);
        }

        if (TryBrainOrNull() is not { Value.Length: > 0 } brain)
        {
            return new SettingsActionResult("Brain context is unavailable for Device Flow.");
        }

        var connectorId = string.IsNullOrWhiteSpace(request.ConnectorId) ? "github" : request.ConnectorId.Trim().ToLowerInvariant();
        var connectionId = SettingsRules.NormalizeConnectionSlug(request.ConnectionId, fallback: "main");
        var authMethodId = ResolveDeviceFlowMethodId(connectorId, request.AuthMethodId);
        var connectionKey = ConnectionKeys.For(brain.Value, connectorId, connectionId);

        try
        {
            var started = await flow.StartAsync(brain, connectionKey, authMethodId, request.Target);
            var verifyUrl = !string.IsNullOrWhiteSpace(started.VerificationUriComplete) ? started.VerificationUriComplete : started.VerificationUri;
            await Show(State with
            {
                Section = "connections",
                DeviceFlowId = started.FlowId,
                DeviceFlowUserCode = started.UserCode,
                DeviceFlowVerificationUri = verifyUrl,
                DeviceFlowStatus = $"Enter code {started.UserCode} at {started.VerificationUri}, then click Complete Sign-In.",
            });
            return new SettingsActionResult($"Device Flow started · Code: {started.UserCode}", NavigateSection: "connections");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogDebug(ex, "IOAuthDeviceFlow.StartAsync failed for {ConnectionKey}.", connectionKey);
            var msg = $"Could not start Device Flow: {ex.Message}";
            await Show(State with { DeviceFlowStatus = msg });
            return new SettingsActionResult(msg);
        }
    }

    public async Task<SettingsActionResult> CompleteDeviceFlow(SettingsCompleteDeviceFlow request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var flowId = !string.IsNullOrWhiteSpace(request.FlowId) ? request.FlowId.Trim() : State.DeviceFlowId;
        if (OAuthDeviceFlow is not { } flow || string.IsNullOrWhiteSpace(flowId))
        {
            return new SettingsActionResult("No active Device Flow to complete.");
        }

        if (TryBrainOrNull() is not { Value.Length: > 0 } brain)
        {
            return new SettingsActionResult("Brain context is unavailable for Device Flow.");
        }

        try
        {
            var poll = await flow.PollOnceAsync(brain, flowId);
            if (poll.Status == OAuthDevicePollStatus.Connected)
            {
                var refreshed = await RefreshProjectionAsync(State with
                {
                    DeviceFlowId = null,
                    DeviceFlowUserCode = null,
                    DeviceFlowVerificationUri = null,
                    DeviceFlowStatus = null,
                });
                if (poll.Connection is { } conn)
                {
                    var key = $"connection/{conn.ConnectorId}/{conn.ConnectionId}";
                    var row = new SettingsConnectionRow(key, conn.ConnectorId, conn.ConnectionId, ResolveConnectorDisplayName(conn.ConnectorId, conn.ConnectionId), conn.Status, conn.Account, LastProbedAt: conn.LastProbedAt, Detail: conn.Detail);
                    refreshed = refreshed with { ActiveConnections = UpsertConnectionRow(refreshed.ActiveConnections, row) };
                }

                await Show(refreshed);
                return new SettingsActionResult("Connected via OAuth Device Flow.");
            }

            if (poll.Status == OAuthDevicePollStatus.Pending)
            {
                await Show(State with { DeviceFlowStatus = "Authorization still pending — complete sign-in in your browser, then click Complete Sign-In." });
                return new SettingsActionResult("Device Flow authorization still pending.");
            }

            var msg = poll.Error ?? $"Device Flow {poll.Status.ToString().ToLowerInvariant()}.";
            await Show(State with { DeviceFlowId = null, DeviceFlowUserCode = null, DeviceFlowVerificationUri = null, DeviceFlowStatus = msg });
            return new SettingsActionResult(msg);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogDebug(ex, "IOAuthDeviceFlow.PollOnceAsync failed for flow {FlowId}.", flowId);
            var msg = $"Device Flow poll failed: {ex.Message}";
            await Show(State with { DeviceFlowStatus = msg });
            return new SettingsActionResult(msg);
        }
    }

    public async Task<SettingsActionResult> ProbeConnection(SettingsProbeConnection request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Decision.Check("probe-connection", SettingsRules.ValidateConnectionKey(request.ConnectorId), SettingsRules.ValidateConnectionKey(request.ConnectionId)) is { } refused)
        {
            return SettingsActionResult.Refused(refused.Rejection);
        }

        var connectorId = request.ConnectorId.Trim().ToLowerInvariant();
        var connectionId = request.ConnectionId.Trim();
        var key = $"connection/{connectorId}/{connectionId}";
        ConnectionView? probed = null;
        string status;

        if (TryBrainOrNull() is { Value.Length: > 0 } brain)
        {
            try
            {
                probed = await Connections[new NeuronId(brain, connectorId, key)].Probe();
                status = $"Probed {connectorId}/{connectionId}: {probed.Status}.";
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Log.LogDebug(ex, "IConnection.Probe failed for {ConnectionKey}.", key);
                status = $"Probe failed for {connectorId}/{connectionId}: {ex.Message}";
            }
        }
        else
        {
            status = $"Brain context is unavailable for {connectorId}/{connectionId}.";
        }

        var next = await RefreshProjectionAsync(State);
        if (probed is not null)
        {
            var prev = (next.ActiveConnections ?? []).FirstOrDefault(r => string.Equals(r.Key, key, StringComparison.OrdinalIgnoreCase));
            var updated = new SettingsConnectionRow(key, connectorId, connectionId, ResolveConnectorDisplayName(connectorId, connectionId), probed.Status, probed.Account, prev?.ToolCount ?? 0, prev?.Endpoint, probed.LastProbedAt, probed.Detail);
            next = next with { ActiveConnections = UpsertConnectionRow(next.ActiveConnections, updated) };
        }

        await Show(next);
        return new SettingsActionResult(status);
    }

    public async Task<SettingsActionResult> DisconnectConnection(SettingsDisconnectConnection request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Decision.Check("disconnect-connection", SettingsRules.ValidateConnectionKey(request.ConnectorId), SettingsRules.ValidateConnectionKey(request.ConnectionId)) is { } refused)
        {
            return SettingsActionResult.Refused(refused.Rejection);
        }

        var connectorId = request.ConnectorId.Trim().ToLowerInvariant();
        var connectionId = request.ConnectionId.Trim();
        var key = $"connection/{connectorId}/{connectionId}";

        if (TryBrainOrNull() is { Value.Length: > 0 } brain)
        {
            try { await Connections[new NeuronId(brain, connectorId, key)].Disconnect(); }
            catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "IConnection.Disconnect failed for {ConnectionKey}.", key); }

            if (string.Equals(connectorId, IMcpToolConnection.TypeName, StringComparison.OrdinalIgnoreCase))
            {
                try { await McpServers[IMcpToolConnection.NeuronIdOf(brain, connectionId)].DisconnectServer(); }
                catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "IMcpToolConnection.DisconnectServer failed."); }
            }
        }

        var remaining = (State.ActiveConnections ?? []).Where(r => !string.Equals(r.Key, key, StringComparison.OrdinalIgnoreCase)).ToArray();
        var mcpRows = string.Equals(connectorId, IMcpToolConnection.TypeName, StringComparison.OrdinalIgnoreCase)
            ? (State.McpServers ?? []).Select(row => string.Equals(row.Name, connectionId, StringComparison.OrdinalIgnoreCase) ? row with { Connected = false, ToolCount = 0 } : row).ToArray()
            : State.McpServers;

        var refreshed = await RefreshProjectionAsync(State with { ActiveConnections = remaining, McpServers = mcpRows });
        await Show(refreshed with
        {
            ActiveConnections = (refreshed.ActiveConnections ?? []).Where(r => !string.Equals(r.Key, key, StringComparison.OrdinalIgnoreCase) || r.Status != ConnectionStatus.Disconnected).ToArray(),
        });
        return new SettingsActionResult($"Disconnected {connectorId}/{connectionId}.");
    }

    public Task<SettingsActionResult> McpAdd(SettingsMcpAdd request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return State.IsManaged(SettingsControls.McpAddForm)
            ? Task.FromResult(SettingsActionResult.Refused(SettingsRules.ManagedRejection("mcp-add")))
            : McpAddAsync(request.Name, request.Url, secretRefs: null, rawTitle: request.Title);
    }

    public async Task<SettingsActionResult> McpRemove(SettingsMcpRemove request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Decision.Check("mcp-remove", SettingsRules.ValidateMcpServerNameRule(request.Name)) is { } refused)
        {
            return SettingsActionResult.Refused(refused.Rejection);
        }

        var name = request.Name!.Trim().ToLowerInvariant();
        if (TryBrainOrNull() is { Value.Length: > 0 } brain)
        {
            try { await McpServers[IMcpToolConnection.NeuronIdOf(brain, name)].DisconnectServer(); }
            catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "IMcpToolConnection.DisconnectServer failed."); }
        }

        var mcpKey = $"connection/mcp/{name}";
        await Show(State with
        {
            McpServers = (State.McpServers ?? []).Select(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase) ? r with { Connected = false } : r).OrderBy(static r => r.Name, StringComparer.Ordinal).ToArray(),
            ActiveConnections = (State.ActiveConnections ?? []).Where(r => !string.Equals(r.Key, mcpKey, StringComparison.OrdinalIgnoreCase)).ToArray(),
        });
        return new SettingsActionResult($"Disconnected MCP server '{name}'.");
    }

    [On]
    public Task OnSubmitted(Submitted submitted)
    {
        ArgumentNullException.ThrowIfNull(submitted);
        string? Val(string f) => submitted.Values.TryGetValue(f, out var v) && !string.IsNullOrWhiteSpace(v) ? v.Trim() : null;
        var form = SignalChild;
        if (form is SettingsControls.GitHubPat or SettingsControls.MunclyConnect or SettingsControls.McpAddForm && State.IsManaged(form))
        {
            return Report(Task.FromResult(SettingsActionResult.Refused(SettingsRules.ManagedRejection(form))));
        }

        return form switch
        {
            SettingsControls.GitHubPat => Report(ConnectGitHubAsync(Val("Repository"), Val("ConnectionSlug"), submitted.SecretRefs)),
            SettingsControls.MunclyConnect => Report(ConnectMunclyAsync(Val("Url"), submitted.SecretRefs)),
            SettingsControls.McpAddForm => Report(McpAddAsync(Val("name"), Val("url"), submitted.SecretRefs)),
            _ => Task.CompletedTask,
        };
    }

    protected override Node Render(ConnectionsSettingsState state) => state.Section == "files"
        ? SettingsConnectionsAndKeysView.RenderFilesSection(state)
        : SettingsConnectionsAndKeysView.RenderConnectionsSection(state, state.SubPage, ChildBuilders);

    private async Task<SettingsActionResult> ConnectGitHubAsync(string? rawRepository, string? rawSlug, IReadOnlyDictionary<string, string>? secretRefs)
    {
        if (Decision.Check("connect-github-pat", SettingsRules.ValidateGitHubRepositoryRule(rawRepository)) is { } refused)
        {
            return SettingsActionResult.Refused(refused.Rejection);
        }

        var normalizedRepo = SettingsRules.NormalizeGitHubRepository(rawRepository)!;
        var slug = SettingsRules.NormalizeConnectionSlug(rawSlug, fallback: "main");
        var connectionKey = $"connection/github/{slug}";
        var patRef = secretRefs?.GetValueOrDefault("PersonalAccessToken");

        var unsealedPat = await TryOpenSecretRefAsync(patRef, "PersonalAccessToken");
        if (string.IsNullOrWhiteSpace(unsealedPat))
        {
            var reason = string.IsNullOrWhiteSpace(patRef) ? "Personal Access Token is required to connect GitHub." : "Failed to unseal GitHub Personal Access Token from vault.";
            return await RecordGitHubOutcomeAsync(connectionKey, slug, normalizedRepo, ConnectionStatus.Failing, reason);
        }

        var payload = new Dictionary<string, string>(StringComparer.Ordinal) { ["auth_kind"] = "pat", ["repository"] = normalizedRepo };

        ConnectionStatus status;
        string? detail = null;
        if (TryBrainOrNull() is { Value.Length: > 0 } brain)
        {
            var connId = new NeuronId(brain, "github", connectionKey);
            try
            {
                var view = await ConnectionInbounds[connId].AcceptGrant(new OAuthGrant("pat", unsealedPat, null, null, "issues:write,pull_requests:write,contents:write,metadata:read", normalizedRepo, JsonSerializer.Serialize(payload, SettingsJson.Default.DictionaryStringString)));
                status = view.Status;
                detail = view.Detail ?? detail;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Log.LogDebug(ex, "AcceptGrant failed; falling back to IConnection.Connect.");
                try
                {
                    var cp = new Dictionary<string, string>(StringComparer.Ordinal) { ["repository"] = normalizedRepo, ["token"] = unsealedPat };
                    var view = await Connections[connId].Connect("pat", JsonSerializer.Serialize(cp, SettingsJson.Default.DictionaryStringString));
                    status = view.Status;
                    detail = view.Detail ?? detail;
                }
                catch (Exception inner) when (inner is not OperationCanceledException)
                {
                    Log.LogWarning(inner, "Failed to connect GitHub {Repo}.", normalizedRepo);
                    status = ConnectionStatus.Failing;
                    detail = inner.Message;
                }
            }
        }
        else
        {
            status = ConnectionStatus.Failing;
            detail = "Brain context is unavailable for GitHub connection.";
        }

        return await RecordGitHubOutcomeAsync(connectionKey, slug, normalizedRepo, status, detail);
    }

    private async Task<SettingsActionResult> RecordGitHubOutcomeAsync(string key, string slug, string repo, ConnectionStatus status, string? detail)
    {
        var row = new SettingsConnectionRow(key, "github", slug, $"GitHub · {slug}", status, repo, Detail: detail);
        var refreshed = await RefreshProjectionAsync(State with { Section = "connections", SubPage = null, ActiveConnections = UpsertConnectionRow(State.ActiveConnections, row) });
        await Show(refreshed);
        var outcome = status == ConnectionStatus.Connected ? $"Connected GitHub {repo}." : $"GitHub {repo} is {status.ToString().ToLowerInvariant()}";
        return new SettingsActionResult(string.IsNullOrWhiteSpace(detail) ? outcome : $"{outcome}: {detail}", NavigateSection: "connections");
    }

    private Task<SettingsActionResult> ConnectMunclyAsync(string? rawUrl, IReadOnlyDictionary<string, string>? secretRefs)
    {
        var candidate = string.IsNullOrWhiteSpace(rawUrl) ? SettingsRules.DefaultMunclyCrmUrl : rawUrl.Trim();
        if (Decision.Check("connect-muncly", SettingsRules.ValidateMcpServerUrlRule(candidate)) is { } refused)
        {
            return Task.FromResult(SettingsActionResult.Refused(refused.Rejection));
        }

        var trimmed = candidate.TrimEnd('/');
        var mcpUrl = trimmed.EndsWith("/api/mcp", StringComparison.OrdinalIgnoreCase) ? trimmed : $"{trimmed}/api/mcp";
        return ConnectMcpServerCoreAsync(SettingsRules.MunclyMcpServerName, mcpUrl, "Muncly CRM", secretRefs?.GetValueOrDefault("BearerToken"), navigateToConnections: true);
    }

    private async Task<SettingsActionResult> McpAddAsync(string? rawName, string? rawUrl, IReadOnlyDictionary<string, string>? secretRefs, string? rawTitle = null)
    {
        if (Decision.Check("mcp-add", SettingsRules.ValidateMcpServerNameRule(rawName), SettingsRules.ValidateMcpServerUrlRule(rawUrl)) is { } refused)
        {
            return SettingsActionResult.Refused(refused.Rejection);
        }

        var name = rawName!.Trim().ToLowerInvariant();
        var url = rawUrl!.Trim();
        var title = string.IsNullOrWhiteSpace(rawTitle) ? name : rawTitle.Trim();
        return await ConnectMcpServerCoreAsync(name, url, title, secretRefs?.GetValueOrDefault("token"), navigateToConnections: false);
    }

    private async Task<SettingsActionResult> ConnectMcpServerCoreAsync(string name, string url, string title, string? tokenRef, bool navigateToConnections)
    {
        McpServerRow mcpRow;
        var connStatus = ConnectionStatus.Disconnected;
        string? connDetail = null;
        string statusMessage;

        if (TryBrainOrNull() is { Value.Length: > 0 } brain)
        {
            var serverId = IMcpToolConnection.NeuronIdOf(brain, name);
            try
            {
                McpServerState? serverState = null;
                if (ConnectionSecretBinder is { } binder && !string.IsNullOrWhiteSpace(tokenRef))
                {
                    var fullKey = ConnectionKeys.For(brain.Value, IMcpToolConnection.TypeName, name);
                    var view = await binder.BindAsync(brain, IMcpToolConnection.TypeName, fullKey, "bearer-token", tokenRef, token => SerializeMcpBearerPayload(url, title, token), probe: true);
                    connStatus = view.Status;
                    connDetail = view.Detail;
                    try { serverState = await McpServers[serverId].ReadState(); }
                    catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "ReadState after bind failed."); }
                }
                else if (!string.IsNullOrWhiteSpace(tokenRef))
                {
                    var bearer = await TryOpenSecretRefAsync(tokenRef, "token") ?? throw new InvalidOperationException("Failed to unseal MCP Bearer token from vault.");
                    var view = await Connections[serverId].Connect("bearer-token", SerializeMcpBearerPayload(url, title, bearer));
                    try { view = await Connections[serverId].Probe(); }
                    catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "Probe after MCP connect failed."); }
                    connStatus = view.Status;
                    connDetail = view.Detail;
                    try { serverState = await McpServers[serverId].ReadState(); }
                    catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "ReadState after MCP connect failed."); }
                }
                else
                {
                    serverState = await McpServers[serverId].ConnectServer(new McpConnectionConfig(url, title));
                    connStatus = serverState.Connected ? ConnectionStatus.Connected : ConnectionStatus.Failing;
                    connDetail = serverState.Error;
                }

                var connected = (serverState?.Connected ?? false) || connStatus == ConnectionStatus.Connected;
                var toolCount = serverState?.Tools?.Length ?? 0;
                var effTitle = !string.IsNullOrWhiteSpace(serverState?.Title) ? serverState!.Title : title;
                var effUrl = !string.IsNullOrWhiteSpace(serverState?.Url) ? serverState!.Url : url;
                var effErr = serverState?.Error ?? (connected ? null : connDetail);
                mcpRow = new McpServerRow(name, effTitle, effUrl, connected, toolCount, effErr);
                connStatus = connected ? ConnectionStatus.Connected : (connStatus == ConnectionStatus.Expired ? ConnectionStatus.Expired : ConnectionStatus.Failing);
                statusMessage = connected ? $"Connected MCP server '{effTitle}' ({toolCount} tool(s))." : $"MCP server '{effTitle}' is disconnected.";
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Log.LogWarning(ex, "Failed to connect MCP server '{Name}'.", name);
                mcpRow = new McpServerRow(name, title, url, false, 0, ex.Message);
                connStatus = ConnectionStatus.Failing;
                connDetail = ex.Message;
                statusMessage = $"Failed to connect MCP server '{name}': {ex.Message}";
            }
        }
        else
        {
            mcpRow = new McpServerRow(name, title, url, false, 0, "Brain context is unavailable.");
            statusMessage = $"Brain context is unavailable for MCP server '{name}'.";
        }

        var connRow = new SettingsConnectionRow($"connection/mcp/{name}", IMcpToolConnection.TypeName, name, mcpRow.Title, connStatus, mcpRow.Url, mcpRow.ToolCount, mcpRow.Url, Detail: connDetail ?? mcpRow.Error);
        await Show(State with
        {
            Section = navigateToConnections ? "connections" : State.Section,
            McpServers = UpsertMcpRow(State.McpServers, mcpRow),
            ActiveConnections = UpsertConnectionRow(State.ActiveConnections, connRow),
            AvailableConnectors = ResolveAvailableConnectors(),
        });
        return new SettingsActionResult(statusMessage, NavigateSection: navigateToConnections ? "connections" : null);
    }

    private async Task<ConnectionsSettingsState> RefreshProjectionAsync(ConnectionsSettingsState baseline)
    {
        var byKey = (baseline.ActiveConnections ?? []).Where(static r => !string.IsNullOrWhiteSpace(r.Key)).ToDictionary(static r => r.Key, StringComparer.OrdinalIgnoreCase);
        if (TryBrainOrNull() is { Value.Length: > 0 } && ConnectionCatalog is { } catalog)
        {
            try
            {
                var snapshot = await catalog.Read();
                foreach (var row in snapshot.Rows)
                {
                    if (string.IsNullOrWhiteSpace(row.Key) && (string.IsNullOrWhiteSpace(row.ConnectorId) || string.IsNullOrWhiteSpace(row.ConnectionId))) { continue; }
                    var key = NormalizeRelativeConnectionKey(row.ConnectorId, row.ConnectionId, row.Key);
                    byKey.TryGetValue(key, out var prev);
                    byKey[key] = new SettingsConnectionRow(key, row.ConnectorId, row.ConnectionId, ResolveConnectorDisplayName(row.ConnectorId, row.ConnectionId), row.Status, row.Account ?? prev?.Account, prev?.ToolCount ?? 0, prev?.Endpoint, row.LastProbedAt ?? prev?.LastProbedAt, prev?.Detail);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "IConnectionCatalog.Read optional."); }
        }

        var mcpServers = await TryReadMcpServersAsync(baseline.McpServers);
        foreach (var mcp in mcpServers)
        {
            var key = $"connection/mcp/{mcp.Name}";
            byKey.TryGetValue(key, out var prev);
            var mcpStatus = mcp.Connected ? ConnectionStatus.Connected : !string.IsNullOrWhiteSpace(mcp.Error) ? ConnectionStatus.Failing : prev?.Status ?? ConnectionStatus.Disconnected;
            byKey[key] = new SettingsConnectionRow(key, IMcpToolConnection.TypeName, mcp.Name, string.IsNullOrWhiteSpace(mcp.Title) ? ResolveConnectorDisplayName("mcp", mcp.Name) : mcp.Title, mcpStatus, !string.IsNullOrWhiteSpace(mcp.Url) ? mcp.Url : prev?.Account, mcp.ToolCount, !string.IsNullOrWhiteSpace(mcp.Url) ? mcp.Url : prev?.Endpoint, prev?.LastProbedAt, mcp.Error ?? prev?.Detail);
        }

        return baseline with
        {
            ActiveConnections = [.. byKey.Values.OrderBy(static r => r.Key, StringComparer.OrdinalIgnoreCase)],
            AvailableConnectors = ResolveAvailableConnectors(),
            McpServers = mcpServers,
        };
    }

    private async Task<McpServerRow[]> TryReadMcpServersAsync(McpServerRow[]? existing)
    {
        var existingByName = (existing ?? []).Where(static r => !string.IsNullOrWhiteSpace(r.Name)).GroupBy(static r => r.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(static g => g.Key, static g => g.First(), StringComparer.OrdinalIgnoreCase);
        if (TryBrainOrNull() is not { Value.Length: > 0 } brain) { return [.. existingByName.Values.OrderBy(static r => r.Name, StringComparer.Ordinal)]; }

        var candidates = new Dictionary<string, NeuronId>(StringComparer.OrdinalIgnoreCase);
        if (Observer is not null)
        {
            try
            {
                await foreach (var inst in Observer.Instances(IMcpToolConnection.TypeName))
                {
                    if (TryExtractMcpServer(brain, inst.Key, out var id, out var name)) { candidates[name] = id; }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "IBrainObserver.Instances failed."); }
        }

        foreach (var name in (McpOptions?.Value?.Servers?.Keys ?? Enumerable.Empty<string>()).Concat(existingByName.Keys))
        {
            if (!string.IsNullOrWhiteSpace(name) && !candidates.ContainsKey(name))
            {
                candidates[name] = IMcpToolConnection.NeuronIdOf(brain, name.Trim().ToLowerInvariant());
            }
        }

        var rows = new Dictionary<string, McpServerRow>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, neuronId) in candidates)
        {
            try
            {
                var snap = await McpServers[neuronId].ReadState();
                if (!string.IsNullOrWhiteSpace(snap.Url) || !string.IsNullOrWhiteSpace(snap.Title) || snap.Connected || !string.IsNullOrWhiteSpace(snap.Error) || snap.RefreshedAt is not null)
                {
                    rows[name] = new McpServerRow(name, string.IsNullOrWhiteSpace(snap.Title) ? name : snap.Title, snap.Url, snap.Connected, snap.Tools?.Length ?? 0, snap.Error);
                }
                else if (existingByName.TryGetValue(name, out var preserved)) { rows[name] = preserved; }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Log.LogDebug(ex, "IMcpToolConnection.ReadState optional.");
                if (existingByName.TryGetValue(name, out var preserved)) { rows[name] = preserved; }
            }
        }

        return [.. rows.Values.OrderBy(static r => r.Name, StringComparer.Ordinal)];
    }

    private async Task<string?> TryOpenSecretRefAsync(string? secretRef, string fieldName)
    {
        if (string.IsNullOrWhiteSpace(secretRef)) { return null; }
        var trimmed = secretRef.Trim();
        if (SecretVaultPort is { } port)
        {
            try
            {
                var resolved = await port.Resolve(new SecretRef { Reference = trimmed, Label = fieldName, Status = SecretStatus.Set }, CancellationToken.None);
                if (resolved.Status == SecretVaultStatus.Ok && !string.IsNullOrWhiteSpace(resolved.Value)) { return resolved.Value.Trim(); }
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "ISecretVaultPort.Resolve failed for {Field}.", fieldName); }
        }

        return null;
    }

    private SettingsConnectorOffer[] ResolveAvailableConnectors()
    {
        if (Connectors is not { Count: > 0 }) { return DefaultConnectorOffers; }
        var offers = Connectors.Where(static c => !string.IsNullOrWhiteSpace(c.Id)).Select(static c => new SettingsConnectorOffer(c.Id, string.IsNullOrWhiteSpace(c.DisplayName) ? c.Id : c.DisplayName, [.. (c.AuthMethods ?? []).Concat((c.DeviceMethods ?? []).Select(static d => d.Id)).Distinct(StringComparer.OrdinalIgnoreCase)], string.IsNullOrWhiteSpace(c.ExternalSystem) ? c.DisplayName : c.ExternalSystem)).ToArray();
        return offers.Length > 0 ? offers : DefaultConnectorOffers;
    }

    private string ResolveDeviceFlowMethodId(string connectorId, string? requestedMethodId)
    {
        if (!string.IsNullOrWhiteSpace(requestedMethodId)) { return requestedMethodId.Trim(); }
        return Connectors?.FirstOrDefault(c => string.Equals(c.Id, connectorId, StringComparison.OrdinalIgnoreCase))?.DeviceMethods?.FirstOrDefault()?.Id ?? "device";
    }

    private string ResolveConnectorDisplayName(string connectorId, string connectionId)
    {
        var offer = ResolveAvailableConnectors().FirstOrDefault(c => string.Equals(c.Id, connectorId, StringComparison.OrdinalIgnoreCase));
        var baseName = offer?.DisplayName ?? connectorId;
        return string.IsNullOrWhiteSpace(connectionId) || string.Equals(connectionId, "main", StringComparison.OrdinalIgnoreCase) ? baseName : $"{baseName} · {connectionId}";
    }

    private static ConnectionsSettingsState ApplyManualConnectionRegistration(ConnectionsSettingsState state, string? connectionKey, string? friendApp)
    {
        var active = (state.ActiveConnections ?? []).ToList();
        if (!string.IsNullOrWhiteSpace(connectionKey))
        {
            var trimmedKey = connectionKey.Trim();
            if (!active.Any(c => string.Equals(c.Key, trimmedKey, StringComparison.OrdinalIgnoreCase)))
            {
                var norm = trimmedKey.Trim('/');
                var idx = norm.IndexOf("/connection/", StringComparison.OrdinalIgnoreCase);
                if (idx >= 0) { norm = norm[(idx + "/connection/".Length)..]; }
                else if (norm.StartsWith("connection/", StringComparison.OrdinalIgnoreCase)) { norm = norm["connection/".Length..]; }
                var parts = norm.Split('/', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                var (cid, connId) = parts.Length == 2 ? (parts[0], parts[1]) : (norm, "main");
                active.Add(new SettingsConnectionRow(trimmedKey, cid, connId, trimmedKey, ConnectionStatus.Connected));
            }
        }

        var grants = (state.FriendGrants ?? []).ToList();
        if (!string.IsNullOrWhiteSpace(friendApp))
        {
            var entry = $"sdk -> {friendApp.Trim()} ({(string.IsNullOrWhiteSpace(connectionKey) ? "storage@1" : connectionKey.Trim())})";
            if (!grants.Contains(entry, StringComparer.Ordinal)) { grants.Add(entry); }
        }

        return state with { ActiveConnections = [.. active.OrderBy(static c => c.Key, StringComparer.OrdinalIgnoreCase)], FriendGrants = grants };
    }

    private static string NormalizeRelativeConnectionKey(string connectorId, string connectionId, string rawKey)
    {
        if (!string.IsNullOrWhiteSpace(connectorId) && !string.IsNullOrWhiteSpace(connectionId))
        {
            return $"connection/{connectorId.Trim().ToLowerInvariant()}/{connectionId.Trim()}";
        }
        var trimmed = (rawKey ?? "").Trim().Trim('/');
        var idx = trimmed.IndexOf("/connection/", StringComparison.OrdinalIgnoreCase);
        return idx >= 0 ? trimmed[(idx + 1)..] : trimmed;
    }

    private static string SerializeMcpBearerPayload(string url, string title, string bearerToken)
        => JsonSerializer.Serialize(new Dictionary<string, string>(StringComparer.Ordinal) { ["url"] = url, ["title"] = title, ["bearerToken"] = bearerToken }, SettingsJson.Default.DictionaryStringString);

    private static SettingsConnectionRow[] UpsertConnectionRow(SettingsConnectionRow[]? existing, SettingsConnectionRow row)
    {
        var map = (existing ?? []).Where(static r => !string.IsNullOrWhiteSpace(r.Key)).ToDictionary(static r => r.Key, StringComparer.OrdinalIgnoreCase);
        map[row.Key] = row;
        return [.. map.Values.OrderBy(static r => r.Key, StringComparer.OrdinalIgnoreCase)];
    }

    private static McpServerRow[] UpsertMcpRow(McpServerRow[]? existing, McpServerRow row)
    {
        var map = (existing ?? []).Where(static r => !string.IsNullOrWhiteSpace(r.Name)).ToDictionary(static r => r.Name, StringComparer.OrdinalIgnoreCase);
        map[row.Name] = row;
        return [.. map.Values.OrderBy(static r => r.Name, StringComparer.Ordinal)];
    }

    private static bool TryExtractMcpServer(BrainId brain, string instanceKey, out NeuronId neuronId, out string name)
    {
        if (NeuronId.TryParse(instanceKey, out var parsed) && string.Equals(parsed.Type, IMcpToolConnection.TypeName, StringComparison.Ordinal) && parsed.Brain == brain)
        {
            neuronId = parsed;
            name = ExtractMcpName(parsed.Key);
            return !string.IsNullOrWhiteSpace(name);
        }
        var prefix = brain.Value + "/";
        if (instanceKey.StartsWith(prefix, StringComparison.Ordinal))
        {
            var localKey = instanceKey[prefix.Length..];
            neuronId = new NeuronId(brain, IMcpToolConnection.TypeName, localKey);
            name = ExtractMcpName(localKey);
            return !string.IsNullOrWhiteSpace(name);
        }
        neuronId = default;
        name = string.Empty;
        return false;
    }

    private static string ExtractMcpName(string localKey)
    {
        var trimmed = localKey.Trim('/');
        if (trimmed.StartsWith("connection/mcp/", StringComparison.Ordinal)) { return trimmed["connection/mcp/".Length..]; }
        if (trimmed.StartsWith("mcp/", StringComparison.Ordinal)) { return trimmed["mcp/".Length..]; }
        var slash = trimmed.LastIndexOf('/');
        return slash >= 0 ? trimmed[(slash + 1)..] : trimmed;
    }

    private BrainId? TryBrainOrNull()
        => ResolveBrainId(err => Log.LogDebug(err, "Brain id unavailable in ConnectionsSettings."));
}
