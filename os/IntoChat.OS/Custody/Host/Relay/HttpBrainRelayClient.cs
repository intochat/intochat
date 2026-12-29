using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;

namespace IntoChat.Invocation;

public sealed class HttpBrainRelayClient : IBrainRelayClient, IBrainRelayStreamHooks
{
    private static readonly BrainRelayJsonContext EnvelopeJsonContext = new(new JsonSerializerOptions(JsonSerializerDefaults.Web)
    {
        MaxDepth = 128,
        Converters = { BrainIdJsonConverter.Instance, NeuronIdJsonConverter.Instance },
    });
    private const string SendPath = "/circle/v1/brains/send";
    private const string NextPath = "/circle/v1/brains/next";
    private const string ReplyPath = "/circle/v1/brains/reply";
    private const string WaitReplyPrefix = "/circle/v1/brains/reply/";
    private const string AckPrefix = "/circle/v1/brains/ack/";
    private const string LeaseIdHeader = "X-Brain-Lease-Id";
    private const string FriendCodesPath = "/circle/v1/friends/codes";
    private const string FriendCodesResolvePath = "/circle/v1/friends/codes/resolve";
    private const string FriendCodesPrefix = "/circle/v1/friends/codes/";

    private readonly HttpClient _http;
    private readonly string _basePrefix;
    private readonly Func<HttpRequestMessage, CancellationToken, ValueTask>? _authorize;
    private readonly TimeProvider _timeProvider;
    private readonly BrainRelayClientOptions _options;
    private readonly BrainRelayWebSocketStream _stream;
    private readonly HttpBrainRelayBlobClient _blobs;

    public HttpBrainRelayClient(
        HttpClient http,
        Uri relayBaseUri,
        Func<HttpRequestMessage, CancellationToken, ValueTask>? authorize = null,
        TimeProvider? timeProvider = null,
        BrainRelayClientOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(relayBaseUri);
        _http = http;
        _basePrefix = relayBaseUri.AbsoluteUri.TrimEnd('/');
        _authorize = authorize;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _options = options ?? new BrainRelayClientOptions();
        _stream = new BrainRelayWebSocketStream(_basePrefix, this, _timeProvider, _options);
        _blobs = new HttpBrainRelayBlobClient(_http, _basePrefix, _authorize, _options);
    }

    ValueTask IBrainRelayStreamHooks.AuthorizeAsync(HttpRequestMessage request, CancellationToken ct) => AuthorizeAsync(request, ct);
    Task<bool> IBrainRelayStreamHooks.PollOnceAsync(BrainEnvelopeReceiver receiver, CancellationToken ct) => PollOnceAsync(receiver, ct);

    public async Task SendOneWayAsync(BrainEnvelope envelope, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentException.ThrowIfNullOrEmpty(envelope.MessageId);
        if (!envelope.OneWay) { throw new ArgumentException("SendOneWayAsync requires an envelope sealed with OneWay = true.", nameof(envelope)); }
        await PostJsonAsync(SendPath, envelope, EnvelopeJsonContext.BrainEnvelope, ct).ConfigureAwait(false);
    }

    public async Task<BrainEnvelope> SendAndWaitReplyAsync(BrainEnvelope envelope, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentException.ThrowIfNullOrEmpty(envelope.MessageId);
        await PostJsonAsync(SendPath, envelope, EnvelopeJsonContext.BrainEnvelope, ct).ConfigureAwait(false);
        var replyUri = new Uri(_basePrefix + WaitReplyPrefix + Uri.EscapeDataString(envelope.MessageId));
        while (!ct.IsCancellationRequested)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, replyUri);
            await AuthorizeAsync(request, ct).ConfigureAwait(false);
            using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NoContent) { continue; }
            response.EnsureSuccessStatusCode();
            return await ReadEnvelopeAsync(response, ct).ConfigureAwait(false);
        }
        ct.ThrowIfCancellationRequested();
        throw new OperationCanceledException(ct);
    }

    public async Task AckAsync(string messageId, string? leaseId = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(messageId);
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(_basePrefix + AckPrefix + Uri.EscapeDataString(messageId)));
        if (!string.IsNullOrWhiteSpace(leaseId)) { request.Headers.TryAddWithoutValidation(LeaseIdHeader, leaseId); }
        await AuthorizeAsync(request, ct).ConfigureAwait(false);
        using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
    }

    public async Task<bool> PollOnceAsync(BrainEnvelopeReceiver receiver, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(receiver);
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(_basePrefix + NextPath));
        await AuthorizeAsync(request, ct).ConfigureAwait(false);
        using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NoContent) { return false; }
        response.EnsureSuccessStatusCode();
        var leaseId = response.Headers.TryGetValues(LeaseIdHeader, out var vals) ? vals.FirstOrDefault() : null;
        var incoming = await ReadEnvelopeAsync(response, ct).ConfigureAwait(false);
        var reply = await receiver.DeliverAsync(incoming, ct).ConfigureAwait(false);
        if (incoming.OneWay) { await AckAsync(incoming.MessageId, leaseId, ct).ConfigureAwait(false); }
        else { await PostJsonAsync(ReplyPath, reply, EnvelopeJsonContext.BrainEnvelope, ct, leaseId).ConfigureAwait(false); }
        return true;
    }

    public async Task RunPollLoopAsync(BrainEnvelopeReceiver receiver, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(receiver);
        try { while (!ct.IsCancellationRequested) { await PollOnceAsync(receiver, ct).ConfigureAwait(false); } }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
    }

    public Task RunStreamLoopAsync(BrainEnvelopeReceiver receiver, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(receiver);
        return _stream.RunAsync(receiver, ct);
    }

    public async Task PublishFriendCodeAsync(FriendCodeBundle bundle, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        FriendCodeBundleSigner.VerifyOrThrow(bundle, _timeProvider.GetUtcNow());
        await PostJsonAsync(FriendCodesPath, bundle, BrainRelayJsonContext.Default.FriendCodeBundle, ct).ConfigureAwait(false);
    }

    public async Task<FriendCodeBundle?> ResolveFriendCodeAsync(string codeHash, CancellationToken ct = default)
    {
        if (!FriendCodeBundleSigner.IsLowercaseSha256Hex(codeHash))
        {
            throw new ArgumentException("codeHash must be a 64-character lowercase hex SHA-256 digest.", nameof(codeHash));
        }
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(_basePrefix + FriendCodesResolvePath))
        {
            Content = JsonContent.Create(new ResolveFriendCodeRequest(codeHash), BrainRelayJsonContext.Default.ResolveFriendCodeRequest),
        };
        await AuthorizeAsync(request, ct).ConfigureAwait(false);
        using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound) { return null; }
        response.EnsureSuccessStatusCode();
        var resolved = await response.Content.ReadFromJsonAsync(BrainRelayJsonContext.Default.ResolveFriendCodeResponse, ct).ConfigureAwait(false)
            ?? throw new InvalidDataException("Relay response contained a null ResolveFriendCodeResponse.");
        var bundle = new FriendCodeBundle(codeHash, resolved.BrainId, resolved.SigningPublicKey, resolved.ExchangePublicKey, resolved.SelfSignature, resolved.RelayOrigin, resolved.ExpiresAt);
        FriendCodeBundleSigner.VerifyOrThrow(bundle, _timeProvider.GetUtcNow());
        return bundle;
    }

    public async Task RevokeFriendCodeAsync(string codeHash, CancellationToken ct = default)
    {
        if (!FriendCodeBundleSigner.IsLowercaseSha256Hex(codeHash))
        {
            throw new ArgumentException("codeHash must be a 64-character lowercase hex SHA-256 digest.", nameof(codeHash));
        }
        using var request = new HttpRequestMessage(HttpMethod.Delete, new Uri(_basePrefix + FriendCodesPrefix + Uri.EscapeDataString(codeHash)));
        await AuthorizeAsync(request, ct).ConfigureAwait(false);
        using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
        if (response.StatusCode != HttpStatusCode.NotFound) { response.EnsureSuccessStatusCode(); }
    }

    public Task<BrainBlobUploadResult> UploadBlobAsync(ReadOnlyMemory<byte> ciphertext, IReadOnlyList<BrainId> recipients, CancellationToken ct = default)
        => _blobs.UploadAsync(ciphertext, recipients, ct);

    public Task<BrainBlobDownloadResult?> DownloadBlobAsync(string blobId, string? expectedSha256 = null, CancellationToken ct = default)
        => _blobs.DownloadAsync(blobId, expectedSha256, ct);

    internal TimeSpan ComputeBackoffDelay(int attempt) => RelayBackoff.ComputeDelay(_options, attempt);

    internal static Uri ToWebSocketUri(Uri httpUri) => RelayBackoff.ToWebSocketUri(httpUri);

    internal static bool IsWebSocketAuthFailure(Exception error) => RelayBackoff.IsWebSocketAuthFailure(error);

    internal static bool IsWebSocketUpgradeRejected(Exception error) => RelayBackoff.IsWebSocketUpgradeRejected(error);

    private async Task PostJsonAsync<T>(string path, T value, JsonTypeInfo<T> typeInfo, CancellationToken ct, string? leaseId = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(_basePrefix + path))
        {
            Content = JsonContent.Create(value, typeInfo),
        };
        if (!string.IsNullOrWhiteSpace(leaseId)) { request.Headers.TryAddWithoutValidation(LeaseIdHeader, leaseId); }
        await AuthorizeAsync(request, ct).ConfigureAwait(false);
        using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
    }

    private async ValueTask AuthorizeAsync(HttpRequestMessage request, CancellationToken ct)
    {
        if (_authorize is not null) { await _authorize(request, ct).ConfigureAwait(false); }
    }

    private static async Task<BrainEnvelope> ReadEnvelopeAsync(HttpResponseMessage response, CancellationToken ct)
        => await response.Content.ReadFromJsonAsync(EnvelopeJsonContext.BrainEnvelope, ct).ConfigureAwait(false)
            ?? throw new InvalidDataException("Relay response contained a null BrainEnvelope.");
}
