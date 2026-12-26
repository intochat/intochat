using IntoChat.Sdk.Identity.Keys;
using IntoChat.Invocation;
using System.Net.WebSockets;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace IntoChat.Sdk.Identity.Relay;

public static class BrainBlobLimits
{
    public const long MaxBodyBytes = 25L * 1024 * 1024;

    public const int MaxRecipients = 64;

    public const int MaxRecipientBrainIdLength = 256;

    public const int MaxBlobIdLength = 128;

    public static bool IsValidBlobId(string? blobId)
    {
        if (string.IsNullOrEmpty(blobId) || blobId.Length > MaxBlobIdLength)
        {
            return false;
        }

        foreach (var c in blobId)
        {
            if (c is not (>= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '-' or '_'))
            {
                return false;
            }
        }

        return true;
    }
}

public sealed record BrainBlobUploadResult(
    string BlobId,
    string Sha256,
    long SizeBytes,
    DateTimeOffset ExpiresAt);

public sealed record BrainBlobDownloadResult(
    byte[] Ciphertext,
    string Sha256);

public sealed record BrainStreamFrame(
    string Type,
    BrainEnvelope? Envelope = null,
    string? LeaseId = null,
    DateTimeOffset? LeaseExpiresAt = null,
    string? MessageId = null,
    string? AccessToken = null,
    string? MachineProof = null,
    DateTimeOffset? ExpiresAt = null,
    string? Code = null,
    string? Message = null,
    string? ServiceAssertion = null);

public static class BrainStreamFrameTypes
{
    public const string Send = "send";
    public const string Reply = "reply";
    public const string Ack = "ack";
    public const string AuthRefresh = "auth-refresh";
    public const string Ping = "ping";
    public const string Deliver = "deliver";
    public const string Acked = "acked";
    public const string AuthOk = "auth-ok";
    public const string Pong = "pong";
    public const string Error = "error";
}

public sealed class BrainRelayClientOptions
{
    public string RecipientsHeaderName { get; set; } = "X-Brain-Recipients";

    public string ContentSha256HeaderName { get; set; } = "X-Brain-Content-Sha256";

    public TimeSpan InitialReconnectDelay { get; set; } = TimeSpan.FromSeconds(1);

    public TimeSpan MaxReconnectDelay { get; set; } = TimeSpan.FromSeconds(30);

    public TimeSpan HttpFallbackDuration { get; set; } = TimeSpan.FromSeconds(30);

    public TimeSpan KeepAliveInterval { get; set; } = TimeSpan.FromSeconds(25);

    public int MaxInboundFrameBytes { get; set; } = 2 * 1024 * 1024;

    public double JitterFactor { get; set; } = 0.25;

    public Func<Uri, IDictionary<string, string>, CancellationToken, ValueTask>? AuthorizeWebSocketAsync { get; set; }

    public Func<Uri, CancellationToken, ValueTask<BrainStreamFrame?>>? CreateAuthRefreshFrameAsync { get; set; }

    public Func<Uri, CancellationToken, ValueTask>? RefreshAuthOnHandshakeFailureAsync { get; set; }

    public Func<Uri, IReadOnlyDictionary<string, string>, CancellationToken, Task<WebSocket>>? WebSocketConnectAsync { get; set; }

    public Func<double>? NextRandomDouble { get; set; }

    public Action<string>? OnStreamDiagnostic { get; set; }
}

public interface IBrainRelayClient
{
    Task SendOneWayAsync(BrainEnvelope envelope, CancellationToken ct = default);

    Task<BrainEnvelope> SendAndWaitReplyAsync(BrainEnvelope envelope, CancellationToken ct = default);

    Task AckAsync(string messageId, string? leaseId = null, CancellationToken ct = default);

    Task<bool> PollOnceAsync(BrainEnvelopeReceiver receiver, CancellationToken ct = default);

    Task RunPollLoopAsync(BrainEnvelopeReceiver receiver, CancellationToken ct);

    Task RunStreamLoopAsync(BrainEnvelopeReceiver receiver, CancellationToken ct);

    Task PublishFriendCodeAsync(FriendCodeBundle bundle, CancellationToken ct = default);

    Task<FriendCodeBundle?> ResolveFriendCodeAsync(string codeHash, CancellationToken ct = default);

    Task RevokeFriendCodeAsync(string codeHash, CancellationToken ct = default);

    Task<BrainBlobUploadResult> UploadBlobAsync(
        ReadOnlyMemory<byte> ciphertext,
        IReadOnlyList<BrainId> recipients,
        CancellationToken ct = default);

    Task<BrainBlobDownloadResult?> DownloadBlobAsync(
        string blobId,
        string? expectedSha256 = null,
        CancellationToken ct = default);
}

public interface IBrainRelayClientProvider
{
    bool IsConfigured { get; }

    Uri? RelayBaseUri { get; }

    IBrainRelayClient? TryGetClient();
}

[JsonSourceGenerationOptions(
    JsonSerializerDefaults.Web,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    Converters = [typeof(BrainIdJsonConverter), typeof(NeuronIdJsonConverter)])]
[JsonSerializable(typeof(BrainStreamFrame))]
[JsonSerializable(typeof(BrainBlobUploadResult))]
internal sealed partial class BrainStreamJsonContext : JsonSerializerContext;
