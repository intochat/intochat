using DigitalBrain;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Catalog;
using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Capabilities.Connections.Requests;
using DigitalBrain.Neurons;
using DigitalBrain.Rules;
using DigitalBrain.UI.Commands;
using IntoChat.OS.Apps.Settings.Fields;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Webhooks;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Identity.Contracts.Connections;
using IntoChat.OS.Modules.Mcp;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.UI;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Apps.Settings.Sections;

public sealed class ConnectionsSettingsDomain(
    TunnelSwitch? tunnel = null,
    IBrainOwners? brainOwners = null,
    IConnectionCommands? commands = null,
    IOAuthDeviceFlow? deviceFlow = null,
    IConnectionSecretBinder? secretBinder = null,
    IReadOnlyList<ConnectorDefinition>? connectorDefinitions = null)
{
    public async Task<ConnectionsSettingsState> HydrateAsync(
        SettingsTurn turn, ConnectionsSettingsState current, string section, string? subPage, string[]? managedControls = null)
    {
        var view = await ProjectAsync(turn);
        return current with
        {
            Section = section,
            SubPage = subPage,
            ManagedControls = managedControls ?? [],
            Rows = view.Rows,
            Offers = view.Offers,
            WebhooksTunnelOn = tunnel?.IsOn,
            WebhooksTunnelManaged = tunnel?.IsManaged ?? false,
            WebhooksTunnelOwner = tunnel is not null && await CallerOwnsMachineAsync(turn),
        };
    }

    public async Task<SettingsAppState?> HandleWebhooksTunnelToggledAsync(SettingsTurn turn, SettingsAppState state, bool isOn)
    {
        if (tunnel is null || tunnel.IsOn == isOn) { return null; }
        var owner = await CallerOwnsMachineAsync(turn);
        if (tunnel.IsManaged || await IsManagedControlAsync(turn, state.Connections, SettingsControls.WebhooksTunnel) || !owner)
        {
            return state with { Connections = state.Connections with { WebhooksTunnelOn = tunnel.IsOn, WebhooksTunnelManaged = tunnel.IsManaged, WebhooksTunnelOwner = owner } };
        }

        tunnel.Set(isOn);
        return state with { Connections = state.Connections with { WebhooksTunnelOn = tunnel.IsOn, WebhooksTunnelOwner = true } };
    }

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> RefreshConnectionsAsync(
        SettingsTurn turn, SettingsAppState state, SettingsRefreshConnections _)
    {
        var refreshed = await HydrateAsync(turn, state.Connections, state.Connections.Section, state.Connections.SubPage, state.Connections.ManagedControls);
        return (state with { Connections = refreshed }, new SettingsActionResult("Connections refreshed."));
    }

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> StartDeviceFlowAsync(
        SettingsTurn turn, SettingsAppState state, SettingsStartDeviceFlow request)
    {
        if (turn.BrainId is not { Value.Length: > 0 } brain)
        {
            return (state with { Connections = state.Connections with { DeviceFlowStatus = "Brain context is unavailable." } },
                new SettingsActionResult("Brain context is unavailable."));
        }

        var connectorId = string.IsNullOrWhiteSpace(request.ConnectorId) ? "github" : request.ConnectorId.Trim().ToLowerInvariant();
        var connectionId = SettingsRules.NormalizeConnectionSlug(request.ConnectionId, fallback: "main");
        var authMethodId = !string.IsNullOrWhiteSpace(request.AuthMethodId)
            ? request.AuthMethodId
            : connectorDefinitions?.FirstOrDefault(c => string.Equals(c.Id, connectorId, StringComparison.Ordinal))?.DeviceMethods.FirstOrDefault()?.Id ?? "device";
        if (commands is not null)
        {
            var result = await commands.ConnectAsync(new ConnectAccount(brain, connectorId, connectionId, authMethodId, request.Target));
            return Challenge(state, result);
        }

        if (deviceFlow is null)
        {
            return (state with { Connections = state.Connections with { DeviceFlowStatus = "OAuth Device Flow is unavailable." } },
                new SettingsActionResult("OAuth Device Flow is unavailable."));
        }

        try
        {
            var started = await deviceFlow.StartAsync(brain, ConnectionKeys.For(brain.Value, connectorId, connectionId), authMethodId, request.Target);
            var verify = !string.IsNullOrWhiteSpace(started.VerificationUriComplete) ? started.VerificationUriComplete : started.VerificationUri;
            return (state with
            {
                Connections = state.Connections with
                {
                    DeviceFlowId = started.FlowId,
                    DeviceFlowUserCode = started.UserCode,
                    DeviceFlowVerificationUri = verify,
                    DeviceFlowStatus = $"Enter code {started.UserCode} at {started.VerificationUri}, then click Complete Sign-In.",
                },
            }, new SettingsActionResult($"Device Flow started · Code: {started.UserCode}", NavigateSection: "connections"));
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            turn.Log.LogDebug(error, "IOAuthDeviceFlow.StartAsync failed.");
            var message = $"Could not start Device Flow: {error.Message}";
            return (state with { Connections = state.Connections with { DeviceFlowStatus = message } }, new SettingsActionResult(message));
        }
    }

    private static (SettingsAppState Next, SettingsActionResult Outcome) Challenge(SettingsAppState state, ConnectResult result)
        => result.Challenge is { } challenge
            ? (state with
            {
                Connections = state.Connections with
                {
                    DeviceFlowId = challenge.FlowId,
                    DeviceFlowUserCode = challenge.UserCode,
                    DeviceFlowVerificationUri = challenge.VerificationUri?.AbsoluteUri,
                    DeviceFlowStatus = challenge.Status,
                },
            }, new SettingsActionResult(result.Message, NavigateSection: "connections"))
            : (state with { Connections = state.Connections with { DeviceFlowStatus = result.Message } }, new SettingsActionResult(result.Message));

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> CompleteDeviceFlowAsync(
        SettingsTurn turn, SettingsAppState state, SettingsCompleteDeviceFlow request)
    {
        var flowId = !string.IsNullOrWhiteSpace(request.FlowId) ? request.FlowId.Trim() : state.Connections.DeviceFlowId;
        if (string.IsNullOrWhiteSpace(flowId) || turn.BrainId is not { Value.Length: > 0 } brain)
        {
            return (state, new SettingsActionResult("No active Device Flow to complete."));
        }

        if (commands is not null)
        {
            var result = await commands.CompleteAsync(brain, "github", state.Connections.SubPage, flowId);
            var refreshed = result.Connection is not null
                ? await HydrateAsync(turn, state.Connections.ClearDeviceFlow(), "connections", null, state.Connections.ManagedControls)
                : state.Connections with { DeviceFlowStatus = result.Message };
            return (state with { Connections = refreshed }, new SettingsActionResult(result.Message));
        }

        if (deviceFlow is null)
        {
            return (state, new SettingsActionResult("No active Device Flow to complete."));
        }

        try
        {
            var poll = await deviceFlow.PollOnceAsync(brain, flowId);
            if (poll.Status == OAuthDevicePollStatus.Connected)
            {
                var refreshed = await HydrateAsync(turn, state.Connections.ClearDeviceFlow(), "connections", null, state.Connections.ManagedControls);
                return (state with { Connections = refreshed }, new SettingsActionResult("Connected via OAuth Device Flow."));
            }
            if (poll.Status == OAuthDevicePollStatus.Pending)
            {
                const string pending = "Authorization still pending — complete sign-in in your browser, then click Complete Sign-In.";
                return (state with { Connections = state.Connections with { DeviceFlowStatus = pending } }, new SettingsActionResult("Device Flow authorization still pending."));
            }

            var message = poll.Error ?? $"Device Flow {poll.Status.ToString().ToLowerInvariant()}.";
            return (state with { Connections = state.Connections.ClearDeviceFlow(message) }, new SettingsActionResult(message));
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            turn.Log.LogDebug(error, "IOAuthDeviceFlow.PollOnceAsync failed for {FlowId}.", flowId);
            var message = $"Device Flow poll failed: {error.Message}";
            return (state with { Connections = state.Connections with { DeviceFlowStatus = message } }, new SettingsActionResult(message));
        }
    }

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> ProbeConnectionAsync(
        SettingsTurn turn, SettingsAppState state, SettingsProbeConnection request)
    {
        if (Decision.Check("probe-connection", SettingsRules.ValidateConnectionKey(request.ConnectorId), SettingsRules.ValidateConnectionKey(request.ConnectionId)) is { } refused)
        {
            return (state, SettingsActionResult.Refused(refused.Rejection));
        }

        var connectorId = request.ConnectorId.Trim().ToLowerInvariant();
        var connectionId = request.ConnectionId.Trim();
        var status = $"Brain context is unavailable for {connectorId}/{connectionId}.";
        if (turn.BrainId is { Value.Length: > 0 } brain)
        {
            if (commands is not null)
            {
                var view = await commands.ProbeAsync(brain, connectorId, connectionId);
                status = view is null
                    ? $"Probe failed for {connectorId}/{connectionId}."
                    : $"Probed {connectorId}/{connectionId}: {view.Status}.";
            }
            else
            {
                try
                {
                    var key = $"connection/{connectorId}/{connectionId}";
                    var probed = await turn.Brain.Get<IConnection>(new NeuronId(brain, connectorId, key)).Probe();
                    status = $"Probed {connectorId}/{connectionId}: {probed.Status}.";
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    turn.Log.LogDebug(error, "IConnection.Probe failed for {ConnectionKey}.", connectorId);
                    status = $"Probe failed for {connectorId}/{connectionId}: {error.Message}";
                }
            }
        }

        var refreshed = await HydrateAsync(turn, state.Connections, state.Connections.Section, state.Connections.SubPage, state.Connections.ManagedControls);
        return (state with { Connections = refreshed }, new SettingsActionResult(status));
    }

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> DisconnectConnectionAsync(
        SettingsTurn turn, SettingsAppState state, SettingsDisconnectConnection request)
    {
        if (Decision.Check("disconnect-connection", SettingsRules.ValidateConnectionKey(request.ConnectorId), SettingsRules.ValidateConnectionKey(request.ConnectionId)) is { } refused)
        {
            return (state, SettingsActionResult.Refused(refused.Rejection));
        }

        var connectorId = request.ConnectorId.Trim().ToLowerInvariant();
        var connectionId = request.ConnectionId.Trim();
        if (turn.BrainId is { Value.Length: > 0 } brain)
        {
            if (commands is not null)
            {
                await commands.DisconnectAsync(brain, connectorId, connectionId);
            }
            else
            {
                try
                {
                    var key = $"connection/{connectorId}/{connectionId}";
                    await turn.Brain.Get<IConnection>(new NeuronId(brain, connectorId, key)).Disconnect();
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    turn.Log.LogDebug(error, "IConnection.Disconnect failed for {ConnectionKey}.", connectorId);
                }
            }
        }

        var refreshed = await HydrateAsync(turn, state.Connections, state.Connections.Section, state.Connections.SubPage, state.Connections.ManagedControls);
        return (state with { Connections = refreshed }, new SettingsActionResult($"Disconnected {connectorId}/{connectionId}."));
    }

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> McpAddAsync(
        SettingsTurn turn, SettingsAppState state, SettingsMcpAdd request)
    {
        if (await IsManagedControlAsync(turn, state.Connections, SettingsControls.McpAddForm))
        {
            return (state, SettingsActionResult.Refused(SettingsRules.ManagedRejection("mcp-add")));
        }
        return await ConnectAsync(turn, state, "mcp", request.Name, "bearer-token", request.Url, secretRef: null);
    }

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> McpRemoveAsync(
        SettingsTurn turn, SettingsAppState state, SettingsMcpRemove request)
    {
        if (Decision.Check("mcp-remove", SettingsRules.ValidateMcpServerNameRule(request.Name)) is { } refused)
        {
            return (state, SettingsActionResult.Refused(refused.Rejection));
        }

        var name = request.Name!.Trim().ToLowerInvariant();
        if (turn.BrainId is { Value.Length: > 0 } brain)
        {
            if (commands is not null)
            {
                await commands.DisconnectAsync(brain, "mcp", name);
            }
            else
            {
                try { await turn.Brain.Get<IMcpToolConnection>(IMcpToolConnection.NeuronIdOf(brain, name)).DisconnectServer(); }
                catch (Exception error) when (error is not OperationCanceledException) { turn.Log.LogDebug(error, "IMcpToolConnection.DisconnectServer failed."); }
            }
        }

        var refreshed = await HydrateAsync(turn, state.Connections, state.Connections.Section, state.Connections.SubPage, state.Connections.ManagedControls);
        return (state with { Connections = refreshed }, new SettingsActionResult($"Disconnected MCP server '{name}'."));
    }

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> HandleSubmittedAsync(
        SettingsTurn turn, SettingsAppState state, string form, Submitted submitted)
    {
        string? Value(string field) => submitted.Values.TryGetValue(field, out var value) && !string.IsNullOrWhiteSpace(value) ? value.Trim() : null;
        if (await IsManagedControlAsync(turn, state.Connections, form))
        {
            return (state, SettingsActionResult.Refused(SettingsRules.ManagedRejection(form)));
        }

        return form switch
        {
            SettingsControls.GitHubPat => await ConnectGitHubAsync(turn, state, Value("Repository"), Value("ConnectionSlug"), submitted.SecretRefs),
            SettingsControls.MunclyConnect => await ConnectMunclyAsync(turn, state, Value("Url"), submitted.SecretRefs),
            SettingsControls.McpAddForm => await ConnectAsync(turn, state, "mcp", Value("name"), "bearer-token", Value("url"), submitted.SecretRefs?.GetValueOrDefault("token")),
            _ => (state, new SettingsActionResult(state.Status)),
        };
    }

    private Task<bool> CallerOwnsMachineAsync(SettingsTurn turn)
        => WebhooksTunnelOwner.IsOwner(turn.Caller, new BrainId(tunnel?.HomeBrain ?? IntoChatOSNames.DefaultOwnerBrainId), brainOwners, turn.Log);

    private static async Task<bool> IsManagedControlAsync(SettingsTurn turn, ConnectionsSettingsState connections, string control)
    {
        var managed = connections.ManagedControls ?? SettingsRules.ManagedControls((await turn.TryReadUserSettingsAsync())?.Variables);
        return managed.Contains(control, StringComparer.Ordinal);
    }

    private async Task<(SettingsAppState Next, SettingsActionResult Outcome)> ConnectGitHubAsync(
        SettingsTurn turn, SettingsAppState state, string? rawRepository, string? rawSlug, IReadOnlyDictionary<string, string>? secretRefs)
    {
        if (Decision.Check("connect-github-pat", SettingsRules.ValidateGitHubRepositoryRule(rawRepository)) is { } refused)
        {
            return (state, SettingsActionResult.Refused(refused.Rejection));
        }

        return await ConnectAsync(
            turn, state, "github", SettingsRules.NormalizeConnectionSlug(rawSlug, fallback: "main"), "pat",
            SettingsRules.NormalizeGitHubRepository(rawRepository), secretRefs?.GetValueOrDefault("PersonalAccessToken"));
    }

    private async Task<(SettingsAppState Next, SettingsActionResult Outcome)> ConnectMunclyAsync(
        SettingsTurn turn, SettingsAppState state, string? rawUrl, IReadOnlyDictionary<string, string>? secretRefs)
    {
        var candidate = string.IsNullOrWhiteSpace(rawUrl) ? SettingsRules.DefaultMunclyCrmUrl : rawUrl.Trim();
        if (Decision.Check("connect-muncly", SettingsRules.ValidateMcpServerUrlRule(candidate)) is { } refused)
        {
            return (state, SettingsActionResult.Refused(refused.Rejection));
        }

        var trimmed = candidate.TrimEnd('/');
        var mcpUrl = trimmed.EndsWith("/api/mcp", StringComparison.OrdinalIgnoreCase) ? trimmed : $"{trimmed}/api/mcp";
        return await ConnectAsync(
            turn, state, "mcp", SettingsRules.MunclyMcpServerName, "bearer-token", mcpUrl,
            secretRefs?.GetValueOrDefault("BearerToken"));
    }

    private async Task<(SettingsAppState Next, SettingsActionResult Outcome)> ConnectAsync(
        SettingsTurn turn, SettingsAppState state, string connectorId, string? rawConnectionId, string authMethodId,
        string? target, string? secretRef)
    {
        if (turn.BrainId is not { Value.Length: > 0 } brain)
        {
            return (state, new SettingsActionResult("Brain context is unavailable."));
        }

        if (string.IsNullOrWhiteSpace(rawConnectionId))
        {
            return (state, new SettingsActionResult("A connection name is required."));
        }

        var connectionId = string.Equals(connectorId, "mcp", StringComparison.Ordinal)
            ? rawConnectionId.Trim().ToLowerInvariant()
            : SettingsRules.NormalizeConnectionSlug(rawConnectionId, fallback: "main");
        if (string.Equals(connectorId, "mcp", StringComparison.Ordinal)
            && Decision.Check("mcp-add", SettingsRules.ValidateMcpServerNameRule(connectionId), SettingsRules.ValidateMcpServerUrlRule(target)) is { } refused)
        {
            return (state, SettingsActionResult.Refused(refused.Rejection));
        }

        try
        {
            if (commands is not null && !(string.Equals(connectorId, "mcp", StringComparison.Ordinal) && string.IsNullOrWhiteSpace(secretRef)))
            {
                var result = await commands.ConnectAsync(new ConnectAccount(brain, connectorId, connectionId, authMethodId, target, secretRef));
                var refreshed = await HydrateAsync(turn, state.Connections.ClearDeviceFlow(), "connections", null, state.Connections.ManagedControls);
                return (state with { Connections = refreshed }, new SettingsActionResult(result.Message, NavigateSection: "connections"));
            }

            await ConnectDirectAsync(turn, brain, connectorId, connectionId, authMethodId, target, secretRef);
            var now = await HydrateAsync(turn, state.Connections.ClearDeviceFlow(), "connections", null, state.Connections.ManagedControls);
            var message = string.Equals(connectorId, "mcp", StringComparison.Ordinal)
                ? $"Connected MCP server '{connectionId}'."
                : $"Connected {connectorId}/{connectionId}.";
            return (state with { Connections = now }, new SettingsActionResult(message, NavigateSection: "connections"));
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            turn.Log.LogWarning(error, "Connecting {Connector}/{Connection} failed.", connectorId, connectionId);
            var msg = $"Could not connect {connectorId}/{connectionId}: {error.Message}";
            var refreshed = await HydrateAsync(turn, state.Connections, state.Connections.Section, state.Connections.SubPage, state.Connections.ManagedControls);
            return (state with { Connections = refreshed with { DeviceFlowStatus = msg } }, new SettingsActionResult(msg, NavigateSection: "connections"));
        }
    }

    // Hosts and tests that do not compose the identity module's command service still connect
    // through the same binder and neuron contracts. Production uses IConnectionCommands.
    private async Task ConnectDirectAsync(
        SettingsTurn turn, BrainId brain, string connectorId, string connectionId, string authMethodId, string? target, string? secretRef)
    {
        var key = ConnectionKeys.For(brain.Value, connectorId, connectionId);
        if (string.Equals(connectorId, "github", StringComparison.Ordinal) && string.Equals(authMethodId, "pat", StringComparison.Ordinal))
        {
            if (secretBinder is null) { throw new InvalidOperationException("Connection secret binder is unavailable."); }
            if (string.IsNullOrWhiteSpace(secretRef)) { throw new InvalidOperationException("The Personal Access Token is required."); }
            var metadata = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["auth_kind"] = "pat",
                ["repository"] = target ?? "",
            };
            await secretBinder.BindGrantAsync(brain, connectorId, key, authMethodId, secretRef, target,
                "issues:write,pull_requests:write,contents:write,metadata:read", metadata, probe: false);
            return;
        }

        if (string.Equals(connectorId, "mcp", StringComparison.Ordinal))
        {
            var url = target ?? throw new InvalidOperationException("A Streamable HTTP MCP server URL is required.");
            if (!string.IsNullOrWhiteSpace(secretRef))
            {
                if (secretBinder is null) { throw new InvalidOperationException("Connection secret binder is unavailable."); }
                await secretBinder.BindBearerEndpointAsync(brain, connectorId, key, url, connectionId, secretRef, probe: true);
                return;
            }

            await turn.Brain.Get<IMcpToolConnection>(IMcpToolConnection.NeuronIdOf(brain, connectionId))
                .ConnectServer(new McpConnectionConfig(url, connectionId));
            return;
        }

        if (secretBinder is null) { throw new InvalidOperationException("Connection secret binder is unavailable."); }
        if (string.IsNullOrWhiteSpace(secretRef)) { throw new InvalidOperationException("A credential value is required."); }
        await secretBinder.BindAsync(brain, connectorId, key, authMethodId, secretRef);
    }

    private static async Task<ConnectionsView> ProjectAsync(SettingsTurn turn)
    {
        if (turn.BrainId is not { Value.Length: > 0 } || turn.OptionalNeuron<IConnectionCatalog>("main") is not { } catalog)
        {
            return new ConnectionsView([], []);
        }

        try { return await catalog.Project(); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            turn.Log.LogDebug(error, "IConnectionCatalog.Project optional.");
            return new ConnectionsView([], []);
        }
    }
}
