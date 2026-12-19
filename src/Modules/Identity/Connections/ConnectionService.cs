using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Brains;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Capabilities.Connections.Requests;
using IntoChat.OS.Modules.Identity.Contracts.Connections;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Identity.Connections;

internal sealed class ConnectionService(
    AuthorityNeurons neurons,
    IConnectionSecretBinder binder,
    IReadOnlyList<ConnectorDefinition> connectors,
    IOAuthDeviceFlow? deviceFlow = null,
    IServiceProvider? services = null,
    ILogger<ConnectionService>? logger = null) : IConnectionCommands
{
    private const string BearerToken = "bearer-token";

    public async Task<ConnectResult> ConnectAsync(ConnectAccount account, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(account);
        var connector = Connector(account.ConnectorId, account.AuthMethodId);
        var key = ConnectionKeys.For(account.Brain.Value, account.ConnectorId, account.ConnectionId);

        if (connector.DeviceMethods.Any(m => string.Equals(m.Id, account.AuthMethodId, StringComparison.Ordinal)))
        {
            return await StartDeviceConnectAsync(account, key, ct).ConfigureAwait(false);
        }

        if (connector.OAuthMethods.Any(m => string.Equals(m.Id, account.AuthMethodId, StringComparison.Ordinal)))
        {
            return await StartOAuthConnectAsync(account, ct).ConfigureAwait(false);
        }

        var view = await BindAsync(account, key, connector, ct).ConfigureAwait(false);
        return new(view, null, $"Connected {account.ConnectorId}/{account.ConnectionId}.");
    }

    private async Task<ConnectResult> StartDeviceConnectAsync(ConnectAccount account, string key, CancellationToken ct)
    {
        if (deviceFlow is null) { return new(null, null, "OAuth Device Flow is unavailable in this host."); }
        var started = await deviceFlow.StartAsync(account.Brain, key, account.AuthMethodId, account.Target, ct).ConfigureAwait(false);
        var verify = !string.IsNullOrWhiteSpace(started.VerificationUriComplete) ? started.VerificationUriComplete : started.VerificationUri;
        return new(null, new AuthorizationChallenge(
            AuthorizationChallengeKind.DeviceCode,
            started.FlowId,
            started.UserCode,
            Uri.TryCreate(verify, UriKind.Absolute, out var uri) ? uri : null,
            $"Enter code {started.UserCode}, then complete sign-in."), $"Device Flow started · Code: {started.UserCode}");
    }

    private async Task<ConnectResult> StartOAuthConnectAsync(ConnectAccount account, CancellationToken ct)
    {
        if (services is null) { return new(null, null, "Browser sign-in is unavailable in this host."); }
        var start = await ConnectionLogin.StartAsync(services, account.Brain.Value, account.ConnectionId, account.ConnectorId, account.AuthMethodId, account.Target, ct).ConfigureAwait(false);
        return start.Url is { } url
            ? new(null, new AuthorizationChallenge(AuthorizationChallengeKind.BrowserLogin, null, null, url, null), "Complete sign-in in your browser.")
            : new(null, null, start.Error ?? "Sign-in could not start.");
    }

    public async Task<ConnectResult> CompleteAsync(BrainId brain, string connectorId, string? connectionId, string flowId, CancellationToken ct = default)
    {
        if (deviceFlow is null) { return new(null, null, "OAuth Device Flow is unavailable in this host."); }
        var poll = string.IsNullOrWhiteSpace(connectionId)
            ? await deviceFlow.PollOnceAsync(brain, flowId, ct).ConfigureAwait(false)
            : await deviceFlow.PollOnceAsync(brain, flowId, connectionId, ct).ConfigureAwait(false);
        return poll.Status switch
        {
            OAuthDevicePollStatus.Connected => new(poll.Connection, null, "Connected via OAuth Device Flow."),
            OAuthDevicePollStatus.Pending => new(null, new AuthorizationChallenge(
                AuthorizationChallengeKind.DeviceCode, flowId, null, null, "Authorization still pending — complete sign-in in your browser."),
                "Device Flow authorization still pending."),
            _ => new(null, null, poll.Error ?? $"Device Flow {poll.Status.ToString().ToLowerInvariant()}."),
        };
    }

    public async Task<ConnectionView?> ProbeAsync(BrainId brain, string connectorId, string connectionId, CancellationToken ct = default)
    {
        var key = ConnectionKeys.For(brain.Value, connectorId, connectionId);
        try { return await Neuron(key).Probe().WaitAsync(ct).ConfigureAwait(false); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger?.LogDebug(error, "Probing {ConnectionKey} failed.", key);
            return null;
        }
    }

    public Task DisconnectAsync(BrainId brain, string connectorId, string connectionId, CancellationToken ct = default)
        => Neuron(ConnectionKeys.For(brain.Value, connectorId, connectionId)).Disconnect().WaitAsync(ct);

    public Task ReorderAsync(BrainId brain, string[] keys, CancellationToken ct = default)
        => neurons.ConnectionRequests(brain.Value).Reorder(keys).WaitAsync(ct);

    private Task<ConnectionView> BindAsync(ConnectAccount account, string key, ConnectorDefinition connector, CancellationToken ct)
    {
        if (string.Equals(connector.Id, "github", StringComparison.Ordinal) && string.Equals(account.AuthMethodId, "pat", StringComparison.Ordinal))
        {
            return BindGithubPatAsync(account, connector.Id, key, ct);
        }

        if (string.Equals(connector.Id, "mcp", StringComparison.Ordinal))
        {
            return BindMcpAsync(account, connector.Id, key, ct);
        }

        if (!string.IsNullOrWhiteSpace(account.SecretRef))
        {
            var formatted = string.Equals(account.AuthMethodId, BearerToken, StringComparison.Ordinal) && account.Target is { Length: > 0 } target
                ? token => FormatBearerEndpointJson(target, connector.DisplayName, token)
                : (Func<string, string>?)null;
            return binder.BindAsync(account.Brain, connector.Id, key, account.AuthMethodId, account.SecretRef, formatted, probe: true, ct);
        }

        if (string.IsNullOrWhiteSpace(account.Plaintext)) { throw new InvalidOperationException("A credential value is required."); }
        return Neuron(key).Connect(account.AuthMethodId, account.Plaintext).WaitAsync(ct);
    }

    private Task<ConnectionView> BindGithubPatAsync(ConnectAccount account, string connectorId, string key, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(account.SecretRef)) { throw new InvalidOperationException("The Personal Access Token is required."); }
        var metadata = new Dictionary<string, string>(StringComparer.Ordinal) { ["auth_kind"] = "pat", ["repository"] = account.Target ?? "" };
        return binder.BindGrantAsync(account.Brain, connectorId, key, account.AuthMethodId, account.SecretRef, account.Target,
            "issues:write,pull_requests:write,contents:write,metadata:read", metadata, probe: false, ct);
    }

    private Task<ConnectionView> BindMcpAsync(ConnectAccount account, string connectorId, string key, CancellationToken ct)
    {
        var url = account.Target ?? throw new InvalidOperationException("A Streamable HTTP MCP server URL is required.");
        var title = string.Equals(account.ConnectionId, "muncly-crm", StringComparison.OrdinalIgnoreCase) ? "Muncly CRM" : account.ConnectionId;
        if (!string.IsNullOrWhiteSpace(account.SecretRef))
        {
            return binder.BindBearerEndpointAsync(account.Brain, connectorId, key, url, title, account.SecretRef, probe: true, ct);
        }

        var config = JsonSerializer.Serialize(new Dictionary<string, string>(StringComparer.Ordinal) { ["url"] = url, ["title"] = title },
            IdentityJsonContext.Default.DictionaryStringString);
        return Neuron(key).Connect(account.AuthMethodId, config).WaitAsync(ct);
    }

    private IConnection Neuron(string key) => services is not null ? neurons.CallerConnection<IConnection>(services, key) : neurons.Connection(key);

    private ConnectorDefinition Connector(string connectorId, string authMethodId)
    {
        var connector = connectors.FirstOrDefault(c => string.Equals(c.Id, connectorId, StringComparison.Ordinal))
            ?? throw new ArgumentException($"No composed module declares connector '{connectorId}'.", nameof(connectorId));
        if (!connector.AuthMethods.Contains(authMethodId, StringComparer.Ordinal))
        {
            throw new ArgumentException($"Connector '{connectorId}' does not offer authentication method '{authMethodId}'.", nameof(authMethodId));
        }

        return connector;
    }

    private static string FormatBearerEndpointJson(string url, string title, string token)
        => JsonSerializer.Serialize(new Dictionary<string, string>(StringComparer.Ordinal) { ["url"] = url, ["title"] = title, ["token"] = token },
            IdentityJsonContext.Default.DictionaryStringString);
}
