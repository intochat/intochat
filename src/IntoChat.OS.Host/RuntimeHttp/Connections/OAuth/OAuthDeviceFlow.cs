using System.Net.Http.Headers;
using System.Text.Json;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Capabilities.Connections.Integrations;
using DigitalBrain.Neurons;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DigitalBrain.Runtime.Http.Connections.OAuth;

public interface IOAuthDeviceGrantAcceptor
{
    Task<ConnectionView> AcceptGrantAsync(string connectionKey, OAuthGrant grant, CancellationToken ct = default);
}

public interface IOAuthDeviceAuthorizationGate
{
    ValueTask AuthorizeAsync(BrainId brainId, string connectorId, CancellationToken ct = default);
}

internal sealed class NeuronProxiesOAuthDeviceGrantAcceptor(INeuronProxies proxies) : IOAuthDeviceGrantAcceptor
{
    public Task<ConnectionView> AcceptGrantAsync(string connectionKey, OAuthGrant grant, CancellationToken ct = default)
        => proxies.Get<IConnectionInbound>(ConnectionKeys.IdFor(connectionKey)).AcceptGrant(grant);
}

public sealed partial class OAuthDeviceFlow(
    IReadOnlyList<ConnectorDefinition> connectors,
    IOAuthIntegrationResolver integrations,
    OAuthDeviceRequests requests,
    IOptions<OAuthConnectionsOptions> options,
    TimeProvider clock,
    IHttpClientFactory clients,
    IOAuthDeviceGrantAcceptor grantAcceptor,
    IOAuthDeviceAuthorizationGate? authorizationGate = null,
    ILogger<OAuthDeviceFlow>? logger = null) : IOAuthDeviceFlow
{
    public const string DeviceCodeGrantType = "urn:ietf:params:oauth:grant-type:device_code";
    private const int SlowDownIncrementSeconds = 5;

    private static readonly Action<HttpRequestMessage> AcceptJson =
        static request => request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

    public async Task<OAuthDeviceStartResult> StartAsync(BrainId brainId, string connectionKey, string authMethodId, string? target = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId.Value);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(authMethodId);
        var (keyBrain, connectorId, _) = ConnectionKeys.Parse(connectionKey);
        if (!string.Equals(keyBrain, brainId.Value, StringComparison.Ordinal)) { throw new UnauthorizedAccessException("The connection must belong to the owning brain."); }
        if (authorizationGate is not null) { await authorizationGate.AuthorizeAsync(brainId, connectorId, ct).ConfigureAwait(false); }

        var method = ResolveMethod(connectorId, authMethodId);
        var clientId = await ResolveClientIdAsync(connectorId, method, ct).ConfigureAwait(false);
        var deviceAuthEndpoint = ValidateEndpoint(ResolveDeviceAuthorizationEndpoint(connectorId, method));
        var tokenEndpoint = ValidateEndpoint(ResolveTokenEndpoint(connectorId, method));
        var form = BuildStartForm(method, clientId);

        var (response, json) = await OAuthHttpProtocol.PostFormJsonDocumentAsync(clients, options.Value.ResolvedDeviceHttpClientName, deviceAuthEndpoint, form, clock, AcceptJson, ct).ConfigureAwait(false);
        using (json)
        {
            if (!response.IsSuccessStatusCode)
            {
                if (logger is not null) { LogStartFailed(logger, connectorId, (int)response.StatusCode); }
                throw new OAuthTokenExchangeException(OAuthTokenFailure.Unavailable);
            }
            var parsed = OAuthDeviceProtocol.ParseStartPayload(json.RootElement);
            var flowId = requests.Begin(brainId.Value, connectionKey, authMethodId, target, parsed.DeviceCode, clientId, tokenEndpoint.AbsoluteUri, method.Scopes, parsed.Interval, clock.GetUtcNow().AddSeconds(parsed.ExpiresIn));
            return new OAuthDeviceStartResult(flowId, parsed.UserCode, parsed.VerificationUri, parsed.VerificationUriComplete, parsed.ExpiresIn, parsed.Interval);
        }
    }

    public Task<OAuthDevicePollResult> PollOnceAsync(BrainId brainId, string flowId, CancellationToken ct = default)
        => PollOnceAsync(brainId, flowId, expectedConnectionId: null, ct);

    public async Task<OAuthDevicePollResult> PollOnceAsync(BrainId brainId, string flowId, string? expectedConnectionId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId.Value);
        ArgumentException.ThrowIfNullOrWhiteSpace(flowId);
        var (flow, earlyResult) = await ReserveFlowForPollAsync(brainId, flowId, expectedConnectionId, ct).ConfigureAwait(false);
        if (earlyResult is not null) { return earlyResult; }

        var (_, connectorId, _) = ConnectionKeys.Parse(flow!.ConnectionKey);
        var form = new Dictionary<string, string>(StringComparer.Ordinal) { ["client_id"] = flow.ClientId, ["device_code"] = flow.DeviceCode, ["grant_type"] = DeviceCodeGrantType };
        var (response, json) = await OAuthHttpProtocol.PostFormJsonDocumentAsync(clients, options.Value.ResolvedDeviceHttpClientName, ValidateEndpoint(flow.TokenEndpoint), form, clock, AcceptJson, ct).ConfigureAwait(false);
        using (json)
        {
            return await CompletePollAsync(brainId, flowId, connectorId, flow, response, json.RootElement, ct).ConfigureAwait(false);
        }
    }

    public static Uri ValidateEndpoint(string url) => OAuthDeviceProtocol.ValidateEndpoint(url);
    public static bool IsAllowedVerificationUri(Uri uri) => OAuthDeviceProtocol.IsAllowedVerificationUri(uri);
    public static bool MatchesConnectionId(string flowConnectionKey, string brainId, string expectedConnectionId) => OAuthDeviceProtocol.MatchesConnectionId(flowConnectionKey, brainId, expectedConnectionId);

    private static Dictionary<string, string> BuildStartForm(OAuthDeviceMethod method, string clientId)
    {
        var form = new Dictionary<string, string>(method.AuthorizationParameters, StringComparer.Ordinal) { ["client_id"] = clientId };
        var scope = string.Join(' ', method.Scopes);
        if (!string.IsNullOrWhiteSpace(scope)) { form["scope"] = scope; }
        return form;
    }

    private async Task<(PendingDeviceFlow? Flow, OAuthDevicePollResult? Early)> ReserveFlowForPollAsync(BrainId brainId, string flowId, string? expectedConnectionId, CancellationToken ct)
    {
        if (!requests.TryGet(flowId, brainId.Value, out var flow, out var expired, out var wrongBrain))
        {
            if (wrongBrain) { throw new UnauthorizedAccessException("Device authorization flow belongs to another brain."); }
            if (expired) { return (null, new OAuthDevicePollResult(OAuthDevicePollStatus.Expired, 0, null, "The device authorization code has expired. Start again.")); }
            throw new KeyNotFoundException("Device authorization flow was not found.");
        }
        if (!string.IsNullOrWhiteSpace(expectedConnectionId) && !MatchesConnectionId(flow!.ConnectionKey, brainId.Value, expectedConnectionId))
        {
            throw new KeyNotFoundException("Device authorization flow does not match the specified connection.");
        }
        var (_, connectorId, _) = ConnectionKeys.Parse(flow!.ConnectionKey);
        if (authorizationGate is not null) { await authorizationGate.AuthorizeAsync(brainId, connectorId, ct).ConfigureAwait(false); }
        if (requests.TryReservePoll(flowId, brainId.Value, out var reserved, out var expiredAfterCheck)) { return (reserved, null); }
        if (expiredAfterCheck) { return (null, new OAuthDevicePollResult(OAuthDevicePollStatus.Expired, 0, null, "The device authorization code has expired. Start again.")); }
        if (reserved is null) { throw new KeyNotFoundException("Device authorization flow was not found."); }
        return (null, new OAuthDevicePollResult(OAuthDevicePollStatus.Pending, reserved.IntervalSeconds, null, null));
    }

    private async Task<OAuthDevicePollResult> CompletePollAsync(BrainId brainId, string flowId, string connectorId, PendingDeviceFlow flow, OAuthHttpResponse response, JsonElement root, CancellationToken ct)
    {
        if (root.TryGetProperty("error", out var errorProp) && errorProp.ValueKind == JsonValueKind.String)
        {
            return HandlePollError(brainId, flowId, connectorId, flow, errorProp.GetString());
        }
        if (!response.IsSuccessStatusCode) { throw new OAuthTokenExchangeException(OAuthTokenFailure.Unavailable); }
        var grant = OAuthHttpProtocol.ParseTokenGrant(root, response.Body, flow.AuthMethodId, flow.Scopes, flow.Target, clock);
        if (!requests.TryConsume(flowId, brainId.Value, out _))
        {
            return new OAuthDevicePollResult(OAuthDevicePollStatus.Expired, 0, null, "The device authorization flow has already been completed or expired.");
        }
        var view = await grantAcceptor.AcceptGrantAsync(flow.ConnectionKey, grant, ct).ConfigureAwait(false);
        return new OAuthDevicePollResult(OAuthDevicePollStatus.Connected, flow.IntervalSeconds, view, null);
    }

    private OAuthDevicePollResult HandlePollError(BrainId brainId, string flowId, string connectorId, PendingDeviceFlow flow, string? errorCode)
    {
        switch (errorCode)
        {
            case "authorization_pending":
                requests.UpdatePollSchedule(flowId, brainId.Value, flow.IntervalSeconds, clock.GetUtcNow().AddSeconds(flow.IntervalSeconds));
                return new OAuthDevicePollResult(OAuthDevicePollStatus.Pending, flow.IntervalSeconds, null, null);
            case "slow_down":
                var bumped = Math.Min(flow.IntervalSeconds + SlowDownIncrementSeconds, OAuthDeviceProtocol.MaxIntervalSeconds);
                requests.UpdatePollSchedule(flowId, brainId.Value, bumped, clock.GetUtcNow().AddSeconds(bumped));
                return new OAuthDevicePollResult(OAuthDevicePollStatus.Pending, bumped, null, null);
            case "expired_token":
                requests.Remove(flowId, brainId.Value);
                return new OAuthDevicePollResult(OAuthDevicePollStatus.Expired, 0, null, "The device authorization code has expired. Start again.");
            case "access_denied":
                requests.Remove(flowId, brainId.Value);
                return new OAuthDevicePollResult(OAuthDevicePollStatus.Denied, 0, null, "Authorization was denied.");
            default:
                requests.Remove(flowId, brainId.Value);
                if (logger is not null) { LogPollError(logger, connectorId, errorCode); }
                throw new OAuthTokenExchangeException(OAuthTokenFailure.Unavailable);
        }
    }

    private OAuthDeviceMethod ResolveMethod(string connectorId, string authMethodId)
        => connectors.FirstOrDefault(c => string.Equals(c.Id, connectorId, StringComparison.Ordinal))?.DeviceMethods.FirstOrDefault(m => string.Equals(m.Id, authMethodId, StringComparison.Ordinal))
            ?? throw new ArgumentException($"Connector '{connectorId}' has no OAuth device method '{authMethodId}'.", nameof(authMethodId));

    private string ResolveDeviceAuthorizationEndpoint(string connectorId, OAuthDeviceMethod method)
        => options.Value.DeviceAuthorizationEndpoints.TryGetValue(connectorId, out var endpoint) && !string.IsNullOrWhiteSpace(endpoint) ? endpoint : method.DeviceAuthorizationEndpoint;

    private string ResolveTokenEndpoint(string connectorId, OAuthDeviceMethod method)
        => options.Value.TokenEndpoints.TryGetValue(connectorId, out var endpoint) && !string.IsNullOrWhiteSpace(endpoint) ? endpoint : method.TokenEndpoint;

    private async Task<string> ResolveClientIdAsync(string connectorId, OAuthDeviceMethod method, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(method.IntegrationId))
        {
            var integration = integrations.Get(method.IntegrationId);
            var snapshot = await integration.ReadAsync(ct).ConfigureAwait(false);
            if (snapshot.Settings.TryGetValue(method.ClientIdField, out var settingId) && !string.IsNullOrWhiteSpace(settingId)) { return settingId.Trim(); }
            if (snapshot.Status == IntegrationStatus.Ready)
            {
                var released = await integration.ReleaseAsync(ct).ConfigureAwait(false);
                if (released.Values.TryGetValue(method.ClientIdField, out var overrideId) && !string.IsNullOrWhiteSpace(overrideId)) { return overrideId.Trim(); }
            }
        }
        if (!string.IsNullOrWhiteSpace(method.DefaultClientId)) { return method.DefaultClientId.Trim(); }
        throw new InvalidOperationException($"OAuth device method '{method.Id}' on connector '{connectorId}' has no client_id configured.");
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "OAuth device authorization start for {ConnectorId} failed with HTTP {StatusCode}.")]
    private static partial void LogStartFailed(ILogger logger, string connectorId, int statusCode);

    [LoggerMessage(Level = LogLevel.Warning, Message = "OAuth device poll for {ConnectorId} returned error code '{ErrorCode}'.")]
    private static partial void LogPollError(ILogger logger, string connectorId, string? errorCode);
}
