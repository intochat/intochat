using DigitalBrain;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Catalog;
using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Capabilities.Connections.Requests;
using DigitalBrain.Rules;
using DigitalBrain.UI.Commands;
using IntoChat.OS.Apps.Settings.Fields;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Identity.Contracts.Connections;
using IntoChat.OS.Modules.Mcp;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Apps.Settings.Sections;

public sealed class ConnectionsSettingsDomain(
    IBrainOwners? brainOwners = null,
    IConnectionCommands? commands = null,
    IOAuthDeviceFlow? deviceFlow = null,
    IConnectionSecretBinder? secretBinder = null,
    IReadOnlyList<ConnectorDefinition>? connectorDefinitions = null,
    IHostHardwareStatusPort? hostPort = null)
{
    internal IConnectionCommands? Commands => commands;
    internal IConnectionSecretBinder? SecretBinder => secretBinder;
    public async Task<ConnectionsSettingsState> HydrateAsync(
        SettingsTurn turn, ConnectionsSettingsState current, string[]? managedControls = null)
    {
        var view = await ProjectAsync(turn);
        var tunnel = hostPort?.GetWebhooksTunnelStatus();
        return current with
        {
            ManagedControls = managedControls ?? [],
            Rows = view.Rows,
            Offers = view.Offers,
            WebhooksTunnelOn = tunnel?.IsOn,
            WebhooksTunnelManaged = tunnel?.IsManaged ?? false,
            WebhooksTunnelOwner = tunnel is not null && await CallerOwnsMachineAsync(turn, tunnel.HomeBrain),
        };
    }

    public async Task<SettingsAppState?> HandleWebhooksTunnelToggledAsync(SettingsTurn turn, SettingsAppState state, bool isOn)
    {
        if (hostPort?.GetWebhooksTunnelStatus() is not { } tunnel || tunnel.IsOn == isOn) { return null; }
        var owner = await CallerOwnsMachineAsync(turn, tunnel.HomeBrain);
        if (tunnel.IsManaged || await IsManagedControlAsync(turn, state.Connections, SettingsControls.WebhooksTunnel) || !owner)
        {
            return state with { Connections = state.Connections with { WebhooksTunnelOn = tunnel.IsOn, WebhooksTunnelManaged = tunnel.IsManaged, WebhooksTunnelOwner = owner } };
        }

        await hostPort.SetWebhooksTunnelAsync(isOn);
        var refreshed = hostPort.GetWebhooksTunnelStatus();
        return state with { Connections = state.Connections with { WebhooksTunnelOn = refreshed?.IsOn ?? isOn, WebhooksTunnelOwner = true } };
    }

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> RefreshConnectionsAsync(
        SettingsTurn turn, SettingsAppState state, SettingsRefreshConnections _)
        => (state with { Connections = await HydrateAsync(turn, state.Connections, state.Connections.ManagedControls) }, new SettingsActionResult("Connections refreshed."));

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> StartDeviceFlowAsync(
        SettingsTurn turn, SettingsAppState state, SettingsStartDeviceFlow request)
    {
        if (turn.BrainId is not { Value.Length: > 0 } brain)
        {
            return (state with { Connections = state.Connections with { DeviceFlowStatus = "Brain context is unavailable." } }, new SettingsActionResult("Brain context is unavailable."));
        }

        var connectorId = string.IsNullOrWhiteSpace(request.ConnectorId) ? "github" : request.ConnectorId.Trim().ToLowerInvariant();
        var connectionId = SettingsRules.NormalizeConnectionSlug(request.ConnectionId, fallback: "main");
        var authMethodId = !string.IsNullOrWhiteSpace(request.AuthMethodId)
            ? request.AuthMethodId
            : connectorDefinitions?.FirstOrDefault(c => string.Equals(c.Id, connectorId, StringComparison.Ordinal))?.DeviceMethods.FirstOrDefault()?.Id ?? "device";
        if (commands is not null)
        {
            return Challenge(state, await commands.ConnectAsync(new ConnectAccount(brain, connectorId, connectionId, authMethodId, request.Target)));
        }

        if (deviceFlow is null)
        {
            return (state with { Connections = state.Connections with { DeviceFlowStatus = "OAuth Device Flow is unavailable." } }, new SettingsActionResult("OAuth Device Flow is unavailable."));
        }

        try
        {
            var started = await deviceFlow.StartAsync(brain, ConnectionKeys.For(brain.Value, connectorId, connectionId), authMethodId, request.Target);
            var verify = !string.IsNullOrWhiteSpace(started.VerificationUriComplete) ? started.VerificationUriComplete : started.VerificationUri;
            return (state with { Connections = state.Connections with { DeviceFlowId = started.FlowId, DeviceFlowUserCode = started.UserCode, DeviceFlowVerificationUri = verify, DeviceFlowStatus = $"Enter code {started.UserCode} at {started.VerificationUri}, then click Complete Sign-In." } },
                new SettingsActionResult($"Device Flow started · Code: {started.UserCode}", NavigateSection: "connections"));
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            turn.Log.LogDebug(error, "IOAuthDeviceFlow.StartAsync failed.");
            var msg = $"Could not start Device Flow: {error.Message}";
            return (state with { Connections = state.Connections with { DeviceFlowStatus = msg } }, new SettingsActionResult(msg));
        }
    }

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
            var result = await commands.CompleteAsync(brain, "github", state.SubPage, flowId);
            var refreshed = result.Connection is not null ? await HydrateAsync(turn, state.Connections.ClearDeviceFlow(), state.Connections.ManagedControls) : state.Connections with { DeviceFlowStatus = result.Message };
            return (state with { Connections = refreshed }, new SettingsActionResult(result.Message));
        }

        return await PollDirectDeviceFlowAsync(turn, state, brain, flowId);
    }

    private async Task<(SettingsAppState Next, SettingsActionResult Outcome)> PollDirectDeviceFlowAsync(
        SettingsTurn turn, SettingsAppState state, BrainId brain, string flowId)
    {
        if (deviceFlow is null) { return (state, new SettingsActionResult("No active Device Flow to complete.")); }
        try
        {
            var poll = await deviceFlow.PollOnceAsync(brain, flowId);
            if (poll.Status == OAuthDevicePollStatus.Connected)
            {
                return (state with { Connections = await HydrateAsync(turn, state.Connections.ClearDeviceFlow(), state.Connections.ManagedControls) }, new SettingsActionResult("Connected via OAuth Device Flow."));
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
            var msg = $"Device Flow poll failed: {error.Message}";
            return (state with { Connections = state.Connections with { DeviceFlowStatus = msg } }, new SettingsActionResult(msg));
        }
    }

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> ProbeConnectionAsync(SettingsTurn turn, SettingsAppState state, SettingsProbeConnection request)
    {
        if (Decision.Check("probe-connection", SettingsRules.ValidateConnectionKey(request.ConnectorId), SettingsRules.ValidateConnectionKey(request.ConnectionId)) is { } refused)
        {
            return (state, SettingsActionResult.Refused(refused.Rejection));
        }

        var (connectorId, connectionId) = (request.ConnectorId.Trim().ToLowerInvariant(), request.ConnectionId.Trim());
        var status = await ProbeCoreAsync(turn, connectorId, connectionId);
        return (state with { Connections = await HydrateAsync(turn, state.Connections, state.Connections.ManagedControls) }, new SettingsActionResult(status));
    }

    private async Task<string> ProbeCoreAsync(SettingsTurn turn, string connectorId, string connectionId)
    {
        if (turn.BrainId is not { Value.Length: > 0 } brain) { return $"Brain context is unavailable for {connectorId}/{connectionId}."; }
        if (commands is not null)
        {
            var view = await commands.ProbeAsync(brain, connectorId, connectionId);
            return view is null ? $"Probe failed for {connectorId}/{connectionId}." : $"Probed {connectorId}/{connectionId}: {view.Status}.";
        }

        try
        {
            var probed = await turn.Brain.Get<IConnection>(new NeuronId(brain, connectorId, $"connection/{connectorId}/{connectionId}")).Probe();
            return $"Probed {connectorId}/{connectionId}: {probed.Status}.";
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            turn.Log.LogDebug(error, "IConnection.Probe failed for {ConnectionKey}.", connectorId);
            return $"Probe failed for {connectorId}/{connectionId}: {error.Message}";
        }
    }

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> DisconnectConnectionAsync(SettingsTurn turn, SettingsAppState state, SettingsDisconnectConnection request)
    {
        if (Decision.Check("disconnect-connection", SettingsRules.ValidateConnectionKey(request.ConnectorId), SettingsRules.ValidateConnectionKey(request.ConnectionId)) is { } refused)
        {
            return (state, SettingsActionResult.Refused(refused.Rejection));
        }

        var (connectorId, connectionId) = (request.ConnectorId.Trim().ToLowerInvariant(), request.ConnectionId.Trim());
        await DisconnectCoreAsync(turn, connectorId, connectionId);
        return (state with { Connections = await HydrateAsync(turn, state.Connections, state.Connections.ManagedControls) }, new SettingsActionResult($"Disconnected {connectorId}/{connectionId}."));
    }

    private async Task DisconnectCoreAsync(SettingsTurn turn, string connectorId, string connectionId)
    {
        if (turn.BrainId is not { Value.Length: > 0 } brain) { return; }
        if (commands is not null) { await commands.DisconnectAsync(brain, connectorId, connectionId); return; }
        try { await turn.Brain.Get<IConnection>(new NeuronId(brain, connectorId, $"connection/{connectorId}/{connectionId}")).Disconnect(); }
        catch (Exception error) when (error is not OperationCanceledException) { turn.Log.LogDebug(error, "IConnection.Disconnect failed for {ConnectionKey}.", connectorId); }
    }

    private static (SettingsAppState Next, SettingsActionResult Outcome) Challenge(SettingsAppState state, ConnectResult result)
        => result.Challenge is { } ch
            ? (state with { Connections = state.Connections with { DeviceFlowId = ch.FlowId, DeviceFlowUserCode = ch.UserCode, DeviceFlowVerificationUri = ch.VerificationUri?.AbsoluteUri, DeviceFlowStatus = ch.Status } },
                new SettingsActionResult(result.Message, NavigateSection: "connections"))
            : (state with { Connections = state.Connections with { DeviceFlowStatus = result.Message } }, new SettingsActionResult(result.Message));

    private Task<bool> CallerOwnsMachineAsync(SettingsTurn turn, string homeBrain)
        => WebhooksTunnelOwner.IsOwner(turn.Caller, new BrainId(string.IsNullOrWhiteSpace(homeBrain) ? IntoChatOSNames.DefaultOwnerBrainId : homeBrain), brainOwners, turn.Log);

    private static async Task<bool> IsManagedControlAsync(SettingsTurn turn, ConnectionsSettingsState connections, string control)
    {
        var managed = connections.ManagedControls ?? SettingsRules.ManagedControls((await turn.TryReadUserSettingsAsync())?.Variables);
        return managed.Contains(control, StringComparer.Ordinal);
    }

    internal static async Task<ConnectionsView> ProjectAsync(SettingsTurn turn)
        => turn.BrainId is { Value.Length: > 0 }
            ? await turn.ReadOptionalAsync<IConnectionCatalog, ConnectionsView>("main", static c => c.Project(), "IConnectionCatalog.Project", new ConnectionsView([], [])) ?? new ConnectionsView([], [])
            : new ConnectionsView([], []);
}
