using DigitalBrain.Brains;

namespace DigitalBrain.Capabilities.Connections.Requests;

// The single write path for an account: Settings, the HTTP edge and the shell all call this.
// It owns auth-method dispatch (credential, device flow, browser login) and never returns a token.
public sealed record ConnectAccount(
    BrainId Brain,
    string ConnectorId,
    string ConnectionId,
    string AuthMethodId,
    string? Target = null,
    string? SecretRef = null,
    string? Plaintext = null);

public sealed record ConnectResult(
    ConnectionView? Connection,
    AuthorizationChallenge? Challenge,
    string Message);

public enum AuthorizationChallengeKind
{
    DeviceCode = 0,
    BrowserLogin = 1,
}

public sealed record AuthorizationChallenge(
    AuthorizationChallengeKind Kind,
    string? FlowId,
    string? UserCode,
    Uri? VerificationUri,
    string? Status);

public interface IConnectionCommands
{
    Task<ConnectResult> ConnectAsync(ConnectAccount account, CancellationToken ct = default);

    Task<ConnectResult> CompleteAsync(BrainId brain, string connectorId, string? connectionId, string flowId, CancellationToken ct = default);

    Task<ConnectionView?> ProbeAsync(BrainId brain, string connectorId, string connectionId, CancellationToken ct = default);

    Task DisconnectAsync(BrainId brain, string connectorId, string connectionId, CancellationToken ct = default);

    Task ReorderAsync(BrainId brain, string[] keys, CancellationToken ct = default);
}
