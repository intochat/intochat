/*
# SettingsApp.Connections
Bounded Connections (Catalog, GitHub Device Flow & PAT, Muncly CRM, OAuth connectors, MCP servers, Webhook Tunnel) and Files slice of System Settings.
*/
using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Catalog;
using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Webhooks;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Identity.Contracts.Connections;
using IntoChat.OS.Modules.Mcp;
using IntoChat.OS.UI;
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

public sealed partial class SettingsApp
{
    private static readonly SettingsConnectorOffer[] DefaultConnectorOffers =
    [
        new("github", "GitHub", ["device", "oauth", "pat"], "GitHub"),
        new("muncly", "Muncly CRM", ["bearer-token"], "Muncly CRM"),
        new("google-drive", "Google Drive", ["oauth"], "Google Drive"),
        new("gmail", "Gmail", ["oauth"], "Gmail"),
        new("salesforce", "Salesforce", ["oauth"], "Salesforce"),
        new("mcp", "MCP Servers", ["bearer-token"], "MCP"),
    ];

    private IConnectionCatalog? ConnectionCatalog => OptionalNeuron<IConnectionCatalog>("main");

    private Node RenderConnectionsSlice(ConnectionsSettingsState state) => state.Section == "files"
        ? SettingsConnectionsAndKeysView.RenderFilesSection(state)
        : SettingsConnectionsAndKeysView.RenderConnectionsSection(state, state.SubPage, ChildBuilders);

    private async Task<ConnectionsSettingsState> HydrateConnectionsSliceAsync(
        ConnectionsSettingsState current, string section, string? subPage, string[]? managedControls = null)
    {
        var tunnel = Service<TunnelSwitch>();
        var next = await RefreshConnectionsProjectionAsync(current with { Section = section, SubPage = subPage, ManagedControls = managedControls ?? [] });
        return next with
        {
            WebhooksTunnelOn = tunnel?.IsOn,
            WebhooksTunnelManaged = tunnel?.IsManaged ?? false,
            WebhooksTunnelOwner = tunnel is not null && await CallerOwnsMachineAsync(),
        };
    }

    private async Task HandleWebhooksTunnelToggledAsync(bool isOn)
    {
        if (Service<TunnelSwitch>() is not { } tunnel || tunnel.IsOn == isOn) { return; }
        var owner = await CallerOwnsMachineAsync();
        if (tunnel.IsManaged || await IsManagedConnectionControlAsync(SettingsControls.WebhooksTunnel) || !owner)
        {
            await Show(State with { Connections = State.Connections with { WebhooksTunnelOn = tunnel.IsOn, WebhooksTunnelManaged = tunnel.IsManaged, WebhooksTunnelOwner = owner } });
            return;
        }

        tunnel.Set(isOn);
        await Show(State with { Connections = State.Connections with { WebhooksTunnelOn = tunnel.IsOn, WebhooksTunnelOwner = true } });
    }

    private Task<bool> CallerOwnsMachineAsync()
    {
        var tunnel = Service<TunnelSwitch>();
        return WebhooksTunnelOwner.IsOwner(Context.Caller, new BrainId(tunnel?.HomeBrain ?? IntoChatOSNames.DefaultOwnerBrainId), Service<IBrainOwners>(), Log);
    }

    private async Task<bool> IsManagedConnectionControlAsync(string control)
    {
        var managed = State.Connections.ManagedControls ?? SettingsRules.ManagedControls((await TryReadUserSettingsAsync())?.Variables);
        return managed.Contains(control, StringComparer.Ordinal);
    }

    [On]
    public async Task RefreshConnections(SettingsRefreshConnections request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var (next, outcome) = await RefreshConnectionsCoreAsync(request);
        await ApplyOutcomeAsync(next, outcome);
    }

    private async Task<(SettingsAppState Next, SettingsActionResult Outcome)> RefreshConnectionsCoreAsync(SettingsRefreshConnections request)
    {
        if (request.ConnectionKey is not null && string.IsNullOrWhiteSpace(request.ConnectionKey) && string.IsNullOrWhiteSpace(request.FriendApp))
        {
            var refused = Decision.Check("register-connection", SettingsRules.ValidateConnectionKey(request.ConnectionKey))!;
            return (State, SettingsActionResult.Refused(refused.Rejection));
        }

        var refreshed = await RefreshConnectionsProjectionAsync(State.Connections);
        if (!string.IsNullOrWhiteSpace(request.ConnectionKey) || !string.IsNullOrWhiteSpace(request.FriendApp))
        {
            refreshed = ApplyManualConnectionRegistration(refreshed, request.ConnectionKey, request.FriendApp);
        }

        return (State with { Connections = refreshed }, new SettingsActionResult("Connections refreshed."));
    }

    [On]
    public async Task StartDeviceFlow(SettingsStartDeviceFlow request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Service<IOAuthDeviceFlow>() is not { } flow)
        {
            const string msg = "OAuth Device Flow is unavailable in this host.";
            await ApplyOutcomeAsync(State with { Connections = State.Connections with { DeviceFlowStatus = msg } }, new SettingsActionResult(msg));
            return;
        }
        if (TryBrainOrNull() is not { Value.Length: > 0 } brain)
        {
            await ApplyOutcomeAsync(State, new SettingsActionResult("Brain context is unavailable for Device Flow."));
            return;
        }

        var connectorId = string.IsNullOrWhiteSpace(request.ConnectorId) ? "github" : request.ConnectorId.Trim().ToLowerInvariant();
        var connectionId = SettingsRules.NormalizeConnectionSlug(request.ConnectionId, fallback: "main");
        var connectionKey = ConnectionKeys.For(brain.Value, connectorId, connectionId);

        try
        {
            var started = await flow.StartAsync(brain, connectionKey, ResolveDeviceFlowMethodId(connectorId, request.AuthMethodId), request.Target);
            var verifyUrl = !string.IsNullOrWhiteSpace(started.VerificationUriComplete) ? started.VerificationUriComplete : started.VerificationUri;
            var nextConnections = State.Connections with
            {
                Section = "connections",
                DeviceFlowId = started.FlowId,
                DeviceFlowUserCode = started.UserCode,
                DeviceFlowVerificationUri = verifyUrl,
                DeviceFlowStatus = $"Enter code {started.UserCode} at {started.VerificationUri}, then click Complete Sign-In.",
            };
            await ApplyOutcomeAsync(State with { Connections = nextConnections }, new SettingsActionResult($"Device Flow started · Code: {started.UserCode}", NavigateSection: "connections"));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogDebug(ex, "IOAuthDeviceFlow.StartAsync failed for {ConnectionKey}.", connectionKey);
            var msg = $"Could not start Device Flow: {ex.Message}";
            await ApplyOutcomeAsync(State with { Connections = State.Connections with { DeviceFlowStatus = msg } }, new SettingsActionResult(msg));
        }
    }

    [On]
    public async Task CompleteDeviceFlow(SettingsCompleteDeviceFlow request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var flowId = !string.IsNullOrWhiteSpace(request.FlowId) ? request.FlowId.Trim() : State.Connections.DeviceFlowId;
        if (Service<IOAuthDeviceFlow>() is not { } flow || string.IsNullOrWhiteSpace(flowId))
        {
            await ApplyOutcomeAsync(State, new SettingsActionResult("No active Device Flow to complete."));
            return;
        }
        if (TryBrainOrNull() is not { Value.Length: > 0 } brain)
        {
            await ApplyOutcomeAsync(State, new SettingsActionResult("Brain context is unavailable for Device Flow."));
            return;
        }

        try
        {
            var poll = await flow.PollOnceAsync(brain, flowId);
            if (poll.Status == OAuthDevicePollStatus.Connected)
            {
                var refreshed = await RefreshConnectionsProjectionAsync(State.Connections with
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
                await ApplyOutcomeAsync(State with { Connections = refreshed }, new SettingsActionResult("Connected via OAuth Device Flow."));
                return;
            }
            if (poll.Status == OAuthDevicePollStatus.Pending)
            {
                await ApplyOutcomeAsync(
                    State with { Connections = State.Connections with { DeviceFlowStatus = "Authorization still pending — complete sign-in in your browser, then click Complete Sign-In." } },
                    new SettingsActionResult("Device Flow authorization still pending."));
                return;
            }

            var msg = poll.Error ?? $"Device Flow {poll.Status.ToString().ToLowerInvariant()}.";
            var failed = State.Connections with { DeviceFlowId = null, DeviceFlowUserCode = null, DeviceFlowVerificationUri = null, DeviceFlowStatus = msg };
            await ApplyOutcomeAsync(State with { Connections = failed }, new SettingsActionResult(msg));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogDebug(ex, "IOAuthDeviceFlow.PollOnceAsync failed for flow {FlowId}.", flowId);
            var msg = $"Device Flow poll failed: {ex.Message}";
            await ApplyOutcomeAsync(State with { Connections = State.Connections with { DeviceFlowStatus = msg } }, new SettingsActionResult(msg));
        }
    }

    [On]
    public async Task ProbeConnection(SettingsProbeConnection request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Decision.Check("probe-connection", SettingsRules.ValidateConnectionKey(request.ConnectorId), SettingsRules.ValidateConnectionKey(request.ConnectionId)) is { } refused)
        {
            await RejectAsync(refused.Rejection);
            return;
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
                probed = await Brain.Get<IConnection>(new NeuronId(brain, connectorId, key)).Probe();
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

        var nextConnections = await RefreshConnectionsProjectionAsync(State.Connections);
        if (probed is not null)
        {
            var prev = (nextConnections.ActiveConnections ?? []).FirstOrDefault(r => string.Equals(r.Key, key, StringComparison.OrdinalIgnoreCase));
            var updated = new SettingsConnectionRow(key, connectorId, connectionId, ResolveConnectorDisplayName(connectorId, connectionId), probed.Status, probed.Account, prev?.ToolCount ?? 0, prev?.Endpoint, probed.LastProbedAt, probed.Detail);
            nextConnections = nextConnections with { ActiveConnections = UpsertConnectionRow(nextConnections.ActiveConnections, updated) };
        }

        await ApplyOutcomeAsync(State with { Connections = nextConnections }, new SettingsActionResult(status));
    }

    [On]
    public async Task DisconnectConnection(SettingsDisconnectConnection request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Decision.Check("disconnect-connection", SettingsRules.ValidateConnectionKey(request.ConnectorId), SettingsRules.ValidateConnectionKey(request.ConnectionId)) is { } refused)
        {
            await RejectAsync(refused.Rejection);
            return;
        }

        var connectorId = request.ConnectorId.Trim().ToLowerInvariant();
        var connectionId = request.ConnectionId.Trim();
        var key = $"connection/{connectorId}/{connectionId}";

        if (TryBrainOrNull() is { Value.Length: > 0 } brain)
        {
            try { await Brain.Get<IConnection>(new NeuronId(brain, connectorId, key)).Disconnect(); }
            catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "IConnection.Disconnect failed for {ConnectionKey}.", key); }

            if (string.Equals(connectorId, IMcpToolConnection.TypeName, StringComparison.OrdinalIgnoreCase))
            {
                try { await Brain.Get<IMcpToolConnection>(IMcpToolConnection.NeuronIdOf(brain, connectionId)).DisconnectServer(); }
                catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "IMcpToolConnection.DisconnectServer failed."); }
            }
        }

        var remaining = (State.Connections.ActiveConnections ?? []).Where(r => !string.Equals(r.Key, key, StringComparison.OrdinalIgnoreCase)).ToArray();
        var mcpRows = string.Equals(connectorId, IMcpToolConnection.TypeName, StringComparison.OrdinalIgnoreCase)
            ? (State.Connections.McpServers ?? []).Select(row => string.Equals(row.Name, connectionId, StringComparison.OrdinalIgnoreCase) ? row with { Connected = false, ToolCount = 0 } : row).ToArray()
            : State.Connections.McpServers;

        var refreshed = await RefreshConnectionsProjectionAsync(State.Connections with { ActiveConnections = remaining, McpServers = mcpRows });
        var nextConnections = refreshed with
        {
            ActiveConnections = (refreshed.ActiveConnections ?? []).Where(r => !string.Equals(r.Key, key, StringComparison.OrdinalIgnoreCase) || r.Status != ConnectionStatus.Disconnected).ToArray(),
        };
        await ApplyOutcomeAsync(State with { Connections = nextConnections }, new SettingsActionResult($"Disconnected {connectorId}/{connectionId}."));
    }

    [On]
    public async Task McpAdd(SettingsMcpAdd request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (await IsManagedConnectionControlAsync(SettingsControls.McpAddForm)) { await RejectAsync(SettingsRules.ManagedRejection("mcp-add")); return; }
        var (next, outcome) = await McpAddCoreAsync(request.Name, request.Url, secretRefs: null, rawTitle: request.Title);
        await ApplyOutcomeAsync(next, outcome);
    }

    [On]
    public async Task McpRemove(SettingsMcpRemove request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Decision.Check("mcp-remove", SettingsRules.ValidateMcpServerNameRule(request.Name)) is { } refused) { await RejectAsync(refused.Rejection); return; }

        var name = request.Name!.Trim().ToLowerInvariant();
        if (TryBrainOrNull() is { Value.Length: > 0 } brain)
        {
            try { await Brain.Get<IMcpToolConnection>(IMcpToolConnection.NeuronIdOf(brain, name)).DisconnectServer(); }
            catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "IMcpToolConnection.DisconnectServer failed."); }
        }

        var mcpKey = $"connection/mcp/{name}";
        var nextConnections = State.Connections with
        {
            McpServers = (State.Connections.McpServers ?? []).Select(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase) ? r with { Connected = false } : r).OrderBy(static r => r.Name, StringComparer.Ordinal).ToArray(),
            ActiveConnections = (State.Connections.ActiveConnections ?? []).Where(r => !string.Equals(r.Key, mcpKey, StringComparison.OrdinalIgnoreCase)).ToArray(),
        };
        await ApplyOutcomeAsync(State with { Connections = nextConnections }, new SettingsActionResult($"Disconnected MCP server '{name}'."));
    }

    private async Task HandleConnectionsSubmittedAsync(string form, Submitted submitted)
    {
        string? Val(string f) => submitted.Values.TryGetValue(f, out var v) && !string.IsNullOrWhiteSpace(v) ? v.Trim() : null;
        if (await IsManagedConnectionControlAsync(form)) { await RejectAsync(SettingsRules.ManagedRejection(form)); return; }

        var (next, outcome) = form switch
        {
            SettingsControls.GitHubPat => await ConnectGitHubCoreAsync(Val("Repository"), Val("ConnectionSlug"), submitted.SecretRefs),
            SettingsControls.MunclyConnect => await ConnectMunclyCoreAsync(Val("Url"), submitted.SecretRefs),
            SettingsControls.McpAddForm => await McpAddCoreAsync(Val("name"), Val("url"), submitted.SecretRefs),
            _ => (State, new SettingsActionResult(State.Status)),
        };
        await ApplyOutcomeAsync(next, outcome);
    }

    private async Task<(SettingsAppState Next, SettingsActionResult Outcome)> ConnectGitHubCoreAsync(
        string? rawRepository, string? rawSlug, IReadOnlyDictionary<string, string>? secretRefs)
    {
        if (Decision.Check("connect-github-pat", SettingsRules.ValidateGitHubRepositoryRule(rawRepository)) is { } refused)
        {
            return (State, SettingsActionResult.Refused(refused.Rejection));
        }

        var normalizedRepo = SettingsRules.NormalizeGitHubRepository(rawRepository)!;
        var slug = SettingsRules.NormalizeConnectionSlug(rawSlug, fallback: "main");
        var connectionKey = $"connection/github/{slug}";
        var patRef = secretRefs?.GetValueOrDefault("PersonalAccessToken");
        if (string.IsNullOrWhiteSpace(patRef))
        {
            return await RecordGitHubOutcomeAsync(connectionKey, slug, normalizedRepo, ConnectionStatus.Failing, "Personal Access Token is required to connect GitHub.");
        }
        if (Service<IConnectionSecretBinder>() is not { } binder)
        {
            return await RecordGitHubOutcomeAsync(connectionKey, slug, normalizedRepo, ConnectionStatus.Failing, "Connection secret binder is unavailable.");
        }

        var metadata = new Dictionary<string, string>(StringComparer.Ordinal) { ["auth_kind"] = "pat", ["repository"] = normalizedRepo };
        ConnectionStatus status;
        string? detail = null;
        if (TryBrainOrNull() is { Value.Length: > 0 } brain)
        {
            try
            {
                var view = await binder.BindGrantAsync(
                    brain, "github", ConnectionKeys.For(brain.Value, "github", slug), "pat", patRef.Trim(),
                    normalizedRepo, "issues:write,pull_requests:write,contents:write,metadata:read", metadata, probe: false);
                status = view.Status;
                detail = view.Detail;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Log.LogWarning(ex, "Failed to connect GitHub {Repo}.", normalizedRepo);
                status = ConnectionStatus.Failing;
                detail = ex.Message;
            }
        }
        else
        {
            status = ConnectionStatus.Failing;
            detail = "Brain context is unavailable for GitHub connection.";
        }

        return await RecordGitHubOutcomeAsync(connectionKey, slug, normalizedRepo, status, detail);
    }

    private async Task<(SettingsAppState Next, SettingsActionResult Outcome)> RecordGitHubOutcomeAsync(
        string key, string slug, string repo, ConnectionStatus status, string? detail)
    {
        var row = new SettingsConnectionRow(key, "github", slug, $"GitHub · {slug}", status, repo, Detail: detail);
        var refreshed = await RefreshConnectionsProjectionAsync(State.Connections with
        {
            Section = "connections",
            SubPage = null,
            ActiveConnections = UpsertConnectionRow(State.Connections.ActiveConnections, row),
        });
        var outcome = status == ConnectionStatus.Connected ? $"Connected GitHub {repo}." : $"GitHub {repo} is {status.ToString().ToLowerInvariant()}";
        return (State with { Connections = refreshed },
            new SettingsActionResult(string.IsNullOrWhiteSpace(detail) ? outcome : $"{outcome}: {detail}", NavigateSection: "connections"));
    }

    private Task<(SettingsAppState Next, SettingsActionResult Outcome)> ConnectMunclyCoreAsync(string? rawUrl, IReadOnlyDictionary<string, string>? secretRefs)
    {
        var candidate = string.IsNullOrWhiteSpace(rawUrl) ? SettingsRules.DefaultMunclyCrmUrl : rawUrl.Trim();
        if (Decision.Check("connect-muncly", SettingsRules.ValidateMcpServerUrlRule(candidate)) is { } refused)
        {
            return Task.FromResult((State, SettingsActionResult.Refused(refused.Rejection)));
        }
        var trimmed = candidate.TrimEnd('/');
        var mcpUrl = trimmed.EndsWith("/api/mcp", StringComparison.OrdinalIgnoreCase) ? trimmed : $"{trimmed}/api/mcp";
        return ConnectMcpServerCoreAsync(SettingsRules.MunclyMcpServerName, mcpUrl, "Muncly CRM", secretRefs?.GetValueOrDefault("BearerToken"), navigateToConnections: true);
    }

    private Task<(SettingsAppState Next, SettingsActionResult Outcome)> McpAddCoreAsync(
        string? rawName, string? rawUrl, IReadOnlyDictionary<string, string>? secretRefs, string? rawTitle = null)
    {
        if (Decision.Check("mcp-add", SettingsRules.ValidateMcpServerNameRule(rawName), SettingsRules.ValidateMcpServerUrlRule(rawUrl)) is { } refused)
        {
            return Task.FromResult((State, SettingsActionResult.Refused(refused.Rejection)));
        }
        var name = rawName!.Trim().ToLowerInvariant();
        return ConnectMcpServerCoreAsync(name, rawUrl!.Trim(), string.IsNullOrWhiteSpace(rawTitle) ? name : rawTitle.Trim(), secretRefs?.GetValueOrDefault("token"), navigateToConnections: false);
    }

    private async Task<(SettingsAppState Next, SettingsActionResult Outcome)> ConnectMcpServerCoreAsync(
        string name, string url, string title, string? tokenRef, bool navigateToConnections)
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
                if (Service<IConnectionSecretBinder>() is { } binder && !string.IsNullOrWhiteSpace(tokenRef))
                {
                    var fullKey = ConnectionKeys.For(brain.Value, IMcpToolConnection.TypeName, name);
                    var view = await binder.BindBearerEndpointAsync(brain, IMcpToolConnection.TypeName, fullKey, url, title, tokenRef.Trim(), probe: true);
                    connStatus = view.Status;
                    connDetail = view.Detail;
                    try { serverState = await Brain.Get<IMcpToolConnection>(serverId).ReadState(); }
                    catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "ReadState after bind failed."); }
                }
                else if (!string.IsNullOrWhiteSpace(tokenRef))
                {
                    throw new InvalidOperationException("Connection secret binder is unavailable.");
                }
                else
                {
                    serverState = await Brain.Get<IMcpToolConnection>(serverId).ConnectServer(new McpConnectionConfig(url, title));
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
        var nextConnections = State.Connections with
        {
            Section = navigateToConnections ? "connections" : State.Connections.Section,
            McpServers = UpsertMcpRow(State.Connections.McpServers, mcpRow),
            ActiveConnections = UpsertConnectionRow(State.Connections.ActiveConnections, connRow),
            AvailableConnectors = ResolveAvailableConnectors(),
        };
        return (State with { Connections = nextConnections }, new SettingsActionResult(statusMessage, NavigateSection: navigateToConnections ? "connections" : null));
    }

    private async Task<ConnectionsSettingsState> RefreshConnectionsProjectionAsync(ConnectionsSettingsState baseline)
    {
        var byKey = (baseline.ActiveConnections ?? []).Where(static r => !string.IsNullOrWhiteSpace(r.Key)).ToDictionary(static r => r.Key, StringComparer.OrdinalIgnoreCase);
        if (TryBrainOrNull() is { Value.Length: > 0 } && ConnectionCatalog is { } catalog)
        {
            try
            {
                foreach (var row in (await catalog.Read()).Rows)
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
        if (Service<IBrainObserver>() is { } observer)
        {
            try
            {
                await foreach (var inst in observer.Instances(IMcpToolConnection.TypeName))
                {
                    if (TryExtractMcpServer(brain, inst.Key, out var id, out var name)) { candidates[name] = id; }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "IBrainObserver.Instances failed."); }
        }

        var configuredServers = Service<IOptions<McpModuleOptions>>()?.Value?.Servers?.Keys ?? Enumerable.Empty<string>();
        foreach (var name in configuredServers.Concat(existingByName.Keys))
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
                var snap = await Brain.Get<IMcpToolConnection>(neuronId).ReadState();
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

    private SettingsConnectorOffer[] ResolveAvailableConnectors()
    {
        if (Service<IReadOnlyList<ConnectorDefinition>>() is not { Count: > 0 } connectors) { return DefaultConnectorOffers; }
        var offers = connectors.Where(static c => !string.IsNullOrWhiteSpace(c.Id)).Select(static c => new SettingsConnectorOffer(
            c.Id, string.IsNullOrWhiteSpace(c.DisplayName) ? c.Id : c.DisplayName,
            [.. (c.AuthMethods ?? []).Concat((c.DeviceMethods ?? []).Select(static d => d.Id)).Distinct(StringComparer.OrdinalIgnoreCase)],
            string.IsNullOrWhiteSpace(c.ExternalSystem) ? c.DisplayName : c.ExternalSystem)).ToArray();
        return offers.Length > 0 ? offers : DefaultConnectorOffers;
    }

    private string ResolveDeviceFlowMethodId(string connectorId, string? requestedMethodId)
        => !string.IsNullOrWhiteSpace(requestedMethodId)
            ? requestedMethodId.Trim()
            : Service<IReadOnlyList<ConnectorDefinition>>()?.FirstOrDefault(c => string.Equals(c.Id, connectorId, StringComparison.OrdinalIgnoreCase))?.DeviceMethods?.FirstOrDefault()?.Id ?? "device";

    private string ResolveConnectorDisplayName(string connectorId, string connectionId)
    {
        var baseName = ResolveAvailableConnectors().FirstOrDefault(c => string.Equals(c.Id, connectorId, StringComparison.OrdinalIgnoreCase))?.DisplayName ?? connectorId;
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
}
