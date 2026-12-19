using System.Text.Json.Serialization;

namespace DigitalBrain.Capabilities.Connections.Connectors;

[JsonConverter(typeof(JsonStringEnumConverter<OAuthDevicePollStatus>))]
public enum OAuthDevicePollStatus
{
    Pending = 0,
    Connected = 1,
    Denied = 2,
    Expired = 3,
}

public sealed record OAuthDeviceStartResult(
    string FlowId,
    string UserCode,
    string VerificationUri,
    string? VerificationUriComplete,
    int ExpiresInSeconds,
    int IntervalSeconds);

public sealed record OAuthDevicePollResult(
    OAuthDevicePollStatus Status,
    int IntervalSeconds,
    ConnectionView? Connection,
    string? Error);

public interface IOAuthDeviceFlow
{
    Task<OAuthDeviceStartResult> StartAsync(
        BrainId brainId,
        string connectionKey,
        string authMethodId,
        string? target = null,
        CancellationToken ct = default);

    Task<OAuthDevicePollResult> PollOnceAsync(
        BrainId brainId,
        string flowId,
        CancellationToken ct = default);

    Task<OAuthDevicePollResult> PollOnceAsync(
        BrainId brainId,
        string flowId,
        string? expectedConnectionId,
        CancellationToken ct = default)
        => PollOnceAsync(brainId, flowId, ct);
}
