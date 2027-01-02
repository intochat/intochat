// Consolidated by IntoChat OS v1.6 Slice 10 + v1.7 Stage 12.

// Source: Internal/MlsSFrameKeyProvider.cs
namespace IntoChat.Software.Calls.Internal
{
    using System.Buffers.Binary;
    using System.Collections.Concurrent;
    using System.Security.Cryptography;
    using System.Text;
    using IntoChat.Sdk.Identity.Mesh;
    using IntoChat.Software.Calls.Application;
    using IntoChat.Software.Calls.Domain;
    using IntoChat.Software.Calls.Infrastructure;
    using IntoChat.Telemetry;

    internal sealed record SFrameKeySnapshot(
        string GroupId,
        long Epoch,
        byte[] MediaKey,
        string SasFingerprint);

    internal sealed class MlsSFrameKeyProvider(IMlsGroupService? mls = null)
    {
        private const int KeyLength = 32;
        private const int NonceLength = 12;
        private const int TagLength = 16;
        private const int EpochHeaderLength = 8;

        private readonly ConcurrentDictionary<string, SFrameKeySnapshot> _activeKeys = new(StringComparer.OrdinalIgnoreCase);

        public byte[] DeriveEpochMediaKey(string memberIdentity, string spaceGroupId, long mlsEpoch)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(memberIdentity);
            ArgumentException.ThrowIfNullOrWhiteSpace(spaceGroupId);

            if (mls is not null)
            {
                _ = mls.EnsureGroup(memberIdentity, spaceGroupId);
                return mls.ExportSecret(memberIdentity, spaceGroupId, $"intochat-sframe-v1:{mlsEpoch}", KeyLength);
            }

            var ikm = SHA256.HashData(Encoding.UTF8.GetBytes($"intochat-mls-group:{spaceGroupId}"));
            var info = Encoding.UTF8.GetBytes($"intochat-sframe-v1:{mlsEpoch}");
            return HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, KeyLength, info: info);
        }

        public SFrameKeySnapshot RotateEpochKey(string memberIdentity, string spaceGroupId, long newEpoch)
        {
            var key = DeriveEpochMediaKey(memberIdentity, spaceGroupId, newEpoch);
            var sas = ComputeSasFingerprint(key);
            var snapshot = new SFrameKeySnapshot(spaceGroupId, newEpoch, key, sas);
            _activeKeys[spaceGroupId] = snapshot;
            IntoChatTelemetry.CallsSFrameKeyRotations.Add(
                1,
                new KeyValuePair<string, object?>("group", spaceGroupId),
                new KeyValuePair<string, object?>("epoch", newEpoch));
            return snapshot;
        }

        public SFrameKeySnapshot? GetActiveKey(string spaceGroupId)
            => _activeKeys.TryGetValue(spaceGroupId, out var snap) ? snap : null;

        public static byte[] EncryptMediaFrame(byte[] epochKey, long epoch, ReadOnlySpan<byte> plaintextFrame)
        {
            ArgumentNullException.ThrowIfNull(epochKey);
            if (epochKey.Length != KeyLength)
            {
                throw new ArgumentException($"SFrame epoch key must be {KeyLength} bytes.", nameof(epochKey));
            }

            var packet = new byte[EpochHeaderLength + NonceLength + TagLength + plaintextFrame.Length];
            var header = packet.AsSpan(0, EpochHeaderLength);
            BinaryPrimitives.WriteInt64BigEndian(header, epoch);

            var nonce = packet.AsSpan(EpochHeaderLength, NonceLength);
            RandomNumberGenerator.Fill(nonce);

            var tag = packet.AsSpan(EpochHeaderLength + NonceLength, TagLength);
            var ciphertext = packet.AsSpan(EpochHeaderLength + NonceLength + TagLength, plaintextFrame.Length);

            using var aes = new AesGcm(epochKey, TagLength);
            aes.Encrypt(nonce, plaintextFrame, ciphertext, tag, associatedData: header);
            return packet;
        }

        public static bool TryDecryptMediaFrame(
            byte[] epochKey,
            long expectedEpoch,
            ReadOnlySpan<byte> sframePacket,
            out byte[] plaintextFrame)
        {
            plaintextFrame = [];
            if (epochKey is null || epochKey.Length != KeyLength || sframePacket.Length < EpochHeaderLength + NonceLength + TagLength)
            {
                return false;
            }

            var header = sframePacket[..EpochHeaderLength];
            var packetEpoch = BinaryPrimitives.ReadInt64BigEndian(header);
            if (packetEpoch != expectedEpoch)
            {
                return false;
            }

            var nonce = sframePacket.Slice(EpochHeaderLength, NonceLength);
            var tag = sframePacket.Slice(EpochHeaderLength + NonceLength, TagLength);
            var ciphertext = sframePacket[(EpochHeaderLength + NonceLength + TagLength)..];
            var output = new byte[ciphertext.Length];

            try
            {
                using var aes = new AesGcm(epochKey, TagLength);
                aes.Decrypt(nonce, ciphertext, tag, output, associatedData: header);
                plaintextFrame = output;
                return true;
            }
            catch (CryptographicException)
            {
                return false;
            }
        }

        public static string ComputeSasFingerprint(ReadOnlySpan<byte> mediaKey)
        {
            var hash = SHA256.HashData(mediaKey);
            var hex = Convert.ToHexString(hash.AsSpan(0, 6));
            return $"{hex[..4]} · {hex[4..8]} · {hex[8..12]}";
        }
    }

    internal sealed class P2pWebRtcCallTransport(
        MeshDirectCallSignalBroker broker,
        IMlsGroupService? mls = null,
        TimeProvider? clock = null) : ICallTransport
    {
        private readonly TimeProvider _clock = clock ?? TimeProvider.System;

        public CallTransportKind Kind => CallTransportKind.MeshDirect;

        public bool IsConfigured => true;

        public Task<RoomJoinToken> ConnectAsync(CallId roomId, Participant participant, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            IntoChatTelemetry.CallsTransportMode.Add(
                1,
                new KeyValuePair<string, object?>("mode", "p2p_webrtc"),
                new KeyValuePair<string, object?>("room", roomId.Value));

            var serverUrl = broker.TryResolveMeshAdvertisedSfuUrl()
                ?? $"/mesh/v1/calls/{Uri.EscapeDataString(roomId.Value)}/signal";
            var token = $"p2p-mls:{roomId.Value}:{participant.Id.Value}";

            return Task.FromResult(new RoomJoinToken(
                ServerUrl: serverUrl,
                Token: token,
                RoomName: roomId.Value,
                ParticipantIdentity: participant.Id.Value));
        }

        public Task<AgentDispatchResult> DispatchAgentAsync(CallId roomId, string brainId, string conversationId, CancellationToken ct)
            => Task.FromResult(new AgentDispatchResult(Dispatched: true));

        public void SendEncryptedSignal(
            BrainId hostBrain,
            string callId,
            string mlsGroupId,
            string fromPeerId,
            string toPeerId,
            string kind,
            string sdpOrIcePayload)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(callId);
            ArgumentException.ThrowIfNullOrWhiteSpace(fromPeerId);
            ArgumentException.ThrowIfNullOrWhiteSpace(toPeerId);
            ArgumentException.ThrowIfNullOrWhiteSpace(kind);
            ArgumentNullException.ThrowIfNull(sdpOrIcePayload);

            var wirePayload = sdpOrIcePayload;
            if (mls is not null)
            {
                var ciphertext = mls.EncryptMessage(fromPeerId, mlsGroupId, Encoding.UTF8.GetBytes(sdpOrIcePayload));
                wirePayload = "mls:" + Convert.ToBase64String(ciphertext);
            }

            broker.PostSignal(hostBrain, new MeshWebRtcSignalEnvelope(
                CallId: callId,
                FromPeerId: fromPeerId,
                ToPeerId: toPeerId,
                Kind: kind,
                Payload: wirePayload,
                SentAtUnixMs: _clock.GetUtcNow().ToUnixTimeMilliseconds()));
        }

        public MeshWebRtcSignalEnvelope[] DrainDecryptedSignals(
            BrainId hostBrain,
            string callId,
            string mlsGroupId,
            string recipientPeerId)
        {
            var raw = broker.DrainSignals(hostBrain, callId, recipientPeerId);
            if (mls is null || raw.Length == 0)
            {
                return raw;
            }

            var result = new MeshWebRtcSignalEnvelope[raw.Length];
            for (var i = 0; i < raw.Length; i++)
            {
                var env = raw[i];
                if (env.Payload.StartsWith("mls:", StringComparison.Ordinal))
                {
                    var ctBytes = Convert.FromBase64String(env.Payload["mls:".Length..]);
                    var ptBytes = mls.DecryptMessage(recipientPeerId, mlsGroupId, ctBytes);
                    result[i] = env with { Payload = Encoding.UTF8.GetString(ptBytes) };
                }
                else
                {
                    result[i] = env;
                }
            }

            return result;
        }
    }
}

// Source: Infrastructure/CallTransportResolver.cs
namespace IntoChat.Software.Calls.Infrastructure
{
    using IntoChat.Software.Calls.Application;
    using IntoChat.Software.Calls.Domain;

    internal sealed class CallTransportResolver(IEnumerable<ICallTransport> transports) : ICallTransportResolver, ICallTransport
    {
        private readonly IReadOnlyList<ICallTransport> _transports = [.. transports];

        public CallTransportKind Kind => Resolve().Kind;

        public bool IsConfigured => _transports.Any(static t => t.IsConfigured);

        public ICallTransport Resolve(CallTransportKind? preferred = null)
        {
            if (preferred is { } kind)
            {
                var match = _transports.FirstOrDefault(t => t.Kind == kind && t.IsConfigured);
                if (match is not null) { return match; }
            }

            return _transports.FirstOrDefault(static t => t.Kind == CallTransportKind.CloudRtc && t.IsConfigured)
                ?? _transports.FirstOrDefault(static t => t.Kind == CallTransportKind.LocalLiveKit && t.IsConfigured)
                ?? _transports.FirstOrDefault(static t => t.Kind == CallTransportKind.MeshDirect && t.IsConfigured)
                ?? throw new InvalidOperationException("No call transport (Cloud RTC, LiveKit, or Mesh) is configured.");
        }

        public Task<RoomJoinToken> ConnectAsync(CallId roomId, Participant participant, CancellationToken ct)
            => Resolve().ConnectAsync(roomId, participant, ct);

        public Task<AgentDispatchResult> DispatchAgentAsync(CallId roomId, string brainId, string conversationId, CancellationToken ct)
            => Resolve().DispatchAgentAsync(roomId, brainId, conversationId, ct);

        public Task<AgentDispatchResult> DispatchAgentAsync(
            CallId roomId, string brainId, string conversationId, CallAgentDispatchOptions? options, CancellationToken ct)
            => Resolve().DispatchAgentAsync(roomId, brainId, conversationId, options, ct);
    }
}

// Source: Infrastructure/CloudRtcCallTransport.cs
namespace IntoChat.Software.Calls.Infrastructure
{
    using IntoChat.Software.Calls.Infrastructure.Wire;
    using System.Net.Http.Headers;
    using System.Text;
    using IntoChat.Sdk.Connectors.Http;
    using IntoChat.Software.Calls.Application;
    using IntoChat.Software.Calls.Domain;
    using IntoChat.Sdk.AI.Media;
    using IntoChat.Sdk.Cloud.Compute;
    using Microsoft.Extensions.Configuration;

    internal sealed class CloudRtcCallTransport(IConfiguration configuration, IEgress egress) : ICallTransport
    {
        internal const string HttpClientName = "ai.calls.cloud-rtc";

        public CallTransportKind Kind => CallTransportKind.CloudRtc;

        public bool IsConfigured =>
            !string.IsNullOrWhiteSpace(configuration["IntoChatOS:Cloud:BaseUrl"])
            && !string.IsNullOrWhiteSpace(configuration["IntoChatOS:Cloud:EntitlementToken"]);

        public async Task<RoomJoinToken> ConnectAsync(CallId roomId, Participant participant, CancellationToken ct)
        {
            var baseUrl = configuration["IntoChatOS:Cloud:BaseUrl"]?.TrimEnd('/')
                ?? throw new InvalidOperationException("IntoChat Cloud base URL is not configured.");
            var bearer = configuration["IntoChatOS:Cloud:EntitlementToken"]?.Trim()
                ?? throw new InvalidOperationException("IntoChat Cloud entitlement token is not configured.");

            var payload = JsonSerializer.Serialize(
                new RtcTokenRequest(roomId.Value, participant.DisplayName),
                PluginsMediaJsonContext.Default.RtcTokenRequest);

            using var request = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/compute/v1/rtc/token")
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json"),
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);

            using var response = await egress.Client(HttpClientName).SendAsync(request, ct).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            var wire = await JsonSerializer.DeserializeAsync(
                stream, PluginsMediaJsonContext.Default.RtcTokenResponse, ct).ConfigureAwait(false)
                ?? throw new InvalidOperationException("IntoChat Cloud returned an empty RTC token response.");

            return new RoomJoinToken(wire.ServerUrl, wire.Token, wire.RoomName, wire.ParticipantIdentity);
        }

        public Task<AgentDispatchResult> DispatchAgentAsync(CallId roomId, string brainId, string conversationId, CancellationToken ct)
            => Task.FromResult(new AgentDispatchResult(Dispatched: true));
    }
}

// Source: Infrastructure/MeshCallTransport.cs
namespace IntoChat.Software.Calls.Infrastructure
{
    using IntoChat.Software.Calls.Application;
    using IntoChat.Software.Calls.Domain;

    internal sealed class MeshCallTransport(MeshDirectCallSignalBroker broker) : ICallTransport
    {
        public CallTransportKind Kind => CallTransportKind.MeshDirect;

        public bool IsConfigured => true;

        public Task<RoomJoinToken> ConnectAsync(CallId roomId, Participant participant, CancellationToken ct)
        {
            var serverUrl = broker.TryResolveMeshAdvertisedSfuUrl()
                ?? $"/mesh/v1/calls/{Uri.EscapeDataString(roomId.Value)}/signal";
            return Task.FromResult(new RoomJoinToken(
                ServerUrl: serverUrl,
                Token: string.Empty,
                RoomName: roomId.Value,
                ParticipantIdentity: participant.Id.Value));
        }

        public Task<AgentDispatchResult> DispatchAgentAsync(CallId roomId, string brainId, string conversationId, CancellationToken ct)
            => Task.FromResult(new AgentDispatchResult(Dispatched: true));
    }
}

// Source: Infrastructure/MeshDirectCallSignalBroker.cs
namespace IntoChat.Software.Calls.Infrastructure
{
    using System.Buffers.Text;
    using System.Collections.Concurrent;
    using System.Security.Cryptography;
    using IntoChat.Sdk.AI.Media;
    using IntoChat.Sdk.Identity;
    using IntoChat.Sdk.Identity.Access;
    using IntoChat.Sdk.Identity.Http;
    using IntoChat.Sdk.Identity.Mesh;
    using IntoChat.Software.Calls.Contracts;
    using IntoChat.Software.Calls.Domain;
    using IntoChat.Software.Calls.Infrastructure.Wire;
    using IntoChat.Software.Calls.Presentation;
    using Microsoft.AspNetCore.Builder;
    using Microsoft.AspNetCore.Http;
    using Microsoft.AspNetCore.Routing;
    using Microsoft.Extensions.DependencyInjection;

    internal sealed record MeshWebRtcSignalEnvelope(
        string CallId,
        string FromPeerId,
        string ToPeerId,
        string Kind,
        string Payload,
        long SentAtUnixMs);

    internal sealed class MeshDirectCallSignalBroker(TimeProvider? clock = null)
    {
        private const int MaxSignalsPerCall = 128;
        private const string MeshGrantHeaderAlias = "X-Mesh-Grant";
        private readonly TimeProvider _clock = clock ?? TimeProvider.System;

        private readonly ConcurrentDictionary<MailboxKey, ConcurrentQueue<MeshWebRtcSignalEnvelope>> _mailboxes = new();
        private readonly ConcurrentDictionary<string, (string ServerUrl, DateTimeOffset AdvertisedAt)> _meshSfuCapabilities = new(StringComparer.Ordinal);

        // A call id is unique only within its host brain, so two hosts may each run a "call-main" with separate mailboxes.
        private readonly record struct MailboxKey(BrainId HostBrain, string CallId, string PeerId);

        public void PostSignal(BrainId hostBrain, MeshWebRtcSignalEnvelope signal)
        {
            ArgumentNullException.ThrowIfNull(signal);
            ArgumentException.ThrowIfNullOrWhiteSpace(signal.CallId);
            ArgumentException.ThrowIfNullOrWhiteSpace(signal.ToPeerId);

            var queue = _mailboxes.GetOrAdd(new MailboxKey(hostBrain, signal.CallId, signal.ToPeerId), static _ => new ConcurrentQueue<MeshWebRtcSignalEnvelope>());
            queue.Enqueue(signal);
            while (queue.Count > MaxSignalsPerCall) { queue.TryDequeue(out _); }
        }

        public MeshWebRtcSignalEnvelope[] DrainSignals(BrainId hostBrain, string callId, string recipientPeerId)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(callId);
            ArgumentException.ThrowIfNullOrWhiteSpace(recipientPeerId);

            if (!_mailboxes.TryGetValue(new MailboxKey(hostBrain, callId, recipientPeerId), out var queue)) { return []; }
            var drained = new List<MeshWebRtcSignalEnvelope>();
            while (queue.TryDequeue(out var item)) { drained.Add(item); }
            return [.. drained];
        }

        public void AdvertiseMeshSfuCapability(string peerId, string sfuWsUrl)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(peerId);
            ArgumentException.ThrowIfNullOrWhiteSpace(sfuWsUrl);
            _meshSfuCapabilities[peerId] = (sfuWsUrl.Trim(), _clock.GetUtcNow());
        }

        public string? TryResolveMeshAdvertisedSfuUrl()
            => _meshSfuCapabilities.Values
                .OrderByDescending(static x => x.AdvertisedAt)
                .Select(static x => x.ServerUrl)
                .FirstOrDefault();

        public static void MapEndpoints(IEndpointRouteBuilder endpoints)
        {
            endpoints.MapPost(
                "/mesh/v1/calls/{callId}/signal",
                (string callId, HttpContext http, MeshDirectCallSignalBroker broker, CancellationToken ct)
                    => HandlePostSignalAsync(callId, http, broker, ct))
                .AllowAnonymous()
                .WithMetadata(OptionalSessionMetadata.Instance);

            endpoints.MapGet(
                "/mesh/v1/calls/{callId}/signal/{peerId}",
                (string callId, string peerId, HttpContext http, MeshDirectCallSignalBroker broker, CancellationToken ct)
                    => HandleGetSignalsAsync(callId, peerId, http, broker, ct))
                .AllowAnonymous()
                .WithMetadata(OptionalSessionMetadata.Instance);
        }

        internal static async Task<IResult> HandlePostSignalAsync(
            string callId, HttpContext http, MeshDirectCallSignalBroker broker, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(callId)) { return Results.BadRequest(); }
            if (!TryAuthenticateSignalPeer(http, broker._clock, out var peer, out var authDenial)) { return authDenial!; }
            var (hostBrain, callDenial) = await AuthorizeCallParticipantAsync(http, callId.Trim(), peer!, ct).ConfigureAwait(false);
            if (callDenial is not null) { return callDenial; }

            MeshWebRtcSignalEnvelope? body;
            try
            {
                body = await http.Request.ReadFromJsonAsync(PluginsMediaJsonContext.Default.MeshWebRtcSignalEnvelope, ct).ConfigureAwait(false);
            }
            catch (JsonException)
            {
                return Results.BadRequest();
            }

            if (body is null || string.IsNullOrWhiteSpace(body.ToPeerId) || string.IsNullOrWhiteSpace(body.Kind))
            {
                return Results.BadRequest();
            }

            if (!string.IsNullOrWhiteSpace(body.FromPeerId)
                && !string.Equals(body.FromPeerId.Trim(), peer!.CanonicalPeerId, StringComparison.Ordinal))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            broker.PostSignal(hostBrain, body with { CallId = callId.Trim(), FromPeerId = peer!.CanonicalPeerId });
            return Results.Accepted();
        }

        internal static async Task<IResult> HandleGetSignalsAsync(
            string callId, string peerId, HttpContext http, MeshDirectCallSignalBroker broker, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(callId) || string.IsNullOrWhiteSpace(peerId)) { return Results.BadRequest(); }
            if (!TryAuthenticateSignalPeer(http, broker._clock, out var peer, out var authDenial)) { return authDenial!; }
            if (!string.Equals(peerId.Trim(), peer!.CanonicalPeerId, StringComparison.Ordinal))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            var (hostBrain, callDenial) = await AuthorizeCallParticipantAsync(http, callId.Trim(), peer, ct).ConfigureAwait(false);
            if (callDenial is not null) { return callDenial; }

            var pending = broker.DrainSignals(hostBrain, callId.Trim(), peer.CanonicalPeerId);
            return Results.Json(pending, PluginsMediaJsonContext.Default.MeshWebRtcSignalEnvelopeArray);
        }

        private sealed record AuthenticatedSignalPeer(
            string CanonicalPeerId,
            Caller Caller,
            BrainId DefaultHostBrain,
            CallerAuthority? RemoteEdge = null,
            bool OnlyDefaultHost = false);

        private static bool TryAuthenticateSignalPeer(
            HttpContext http,
            TimeProvider fallbackClock,
            out AuthenticatedSignalPeer? peer,
            out IResult? denial)
        {
            peer = null;
            var caller = http.RequestServices is not null ? http.GetStampedCaller() : null;
            if (caller is not null)
            {
                if (GuestSurface.Is(caller))
                {
                    denial = Results.StatusCode(StatusCodes.Status403Forbidden);
                    return false;
                }

                peer = new AuthenticatedSignalPeer(caller.Brain.Value, caller, caller.Brain);
                denial = null;
                return true;
            }

            var verifier = http.RequestServices?.GetService<CapabilityGrantVerifier>();
            var edge = http.RequestServices?.GetService<CallerAuthority>();
            if (verifier is null || edge is null || http.Connection.ClientCertificate is null)
            {
                denial = Results.Unauthorized();
                return false;
            }

            var clock = http.RequestServices?.GetService<TimeProvider>() ?? fallbackClock;
            var peerSpki = PinnedPeerCertificateTools.ExtractVerifiedP256Spki(http.Connection.ClientCertificate, clock.GetUtcNow());
            if (peerSpki.Length == 0)
            {
                denial = Results.Unauthorized();
                return false;
            }

            var grant = DecodeMeshGrantHeader(http.Request.Headers);
            var decision = verifier.Verify(grant, peerSpki, MeshScopes.EnvelopeRelay, projectedStorageBytes: 0);
            if (!decision.Allowed)
            {
                denial = decision.Failure switch
                {
                    CapabilityGrantFailure.RateLimited => Results.StatusCode(StatusCodes.Status429TooManyRequests),
                    CapabilityGrantFailure.StorageQuotaExceeded => Results.StatusCode(StatusCodes.Status413PayloadTooLarge),
                    CapabilityGrantFailure.MalformedGrant => Results.Unauthorized(),
                    _ => Results.StatusCode(StatusCodes.Status403Forbidden),
                };
                return false;
            }

            // The trust policy pins only the issuer's key. A peer that holds that key is the issuer, whatever subject name
            // it wrote into its own grant. A subject name is the issuer's word alone, so it counts only in calls that the
            // issuer hosts.
            var isIssuer = CryptographicOperations.FixedTimeEquals(peerSpki, grant!.IssuerPublicKeySpki);
            var verifiedPeerId = isIssuer ? grant.IssuerBrainId : grant.SubjectPeerId;
            if (!BrainId.IsValid(verifiedPeerId) || !BrainId.IsValid(grant.IssuerBrainId))
            {
                denial = Results.StatusCode(StatusCodes.Status403Forbidden);
                return false;
            }

            peer = new AuthenticatedSignalPeer(
                verifiedPeerId,
                edge.VerifiedRemotePerson(verifiedPeerId, verifiedPeerId, new BrainId(verifiedPeerId)),
                new BrainId(grant.IssuerBrainId),
                RemoteEdge: edge,
                OnlyDefaultHost: !isIssuer);
            denial = null;
            return true;
        }

        private static PeerCapabilityGrant? DecodeMeshGrantHeader(IHeaderDictionary headers)
        {
            var primary = headers[MeshGrantHeaders.GrantHeaderName].FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(primary))
            {
                return MeshGrantHeaders.DecodeGrantHeader(primary) ?? DecodeBase64UrlGrant(primary);
            }

            var alias = headers[MeshGrantHeaderAlias].FirstOrDefault();
            return string.IsNullOrWhiteSpace(alias)
                ? null
                : DecodeBase64UrlGrant(alias) ?? MeshGrantHeaders.DecodeGrantHeader(alias);
        }

        private static PeerCapabilityGrant? DecodeBase64UrlGrant(string encoded)
        {
            try
            {
                var json = Base64Url.DecodeFromChars(encoded.Trim());
                return JsonSerializer.Deserialize(json, MeshGrantJsonContext.Default.PeerCapabilityGrant);
            }
            catch (Exception ex) when (ex is FormatException or JsonException or ArgumentException)
            {
                return null;
            }
        }

        private static async Task<(BrainId HostBrain, IResult? Denial)> AuthorizeCallParticipantAsync(
            HttpContext http,
            string callId,
            AuthenticatedSignalPeer peer,
            CancellationToken ct)
        {
            if (!CallTargetResolver.TryResolveHostBrain(http.Request.Query["hostBrain"].FirstOrDefault(), peer.DefaultHostBrain, out var hostBrain))
            {
                return (default, CallsEndpoints.BadError("Invalid hostBrain."));
            }

            var brains = http.RequestServices?.GetService<INeuronProxies>();
            if (brains is null || (peer.OnlyDefaultHost && hostBrain != peer.DefaultHostBrain))
            {
                return (hostBrain, Results.StatusCode(StatusCodes.Status403Forbidden));
            }

            // A peer that came in by certificate has no session, so nothing has stamped it as the caller yet.
            using var remoteCaller = peer.RemoteEdge?.Enter(peer.Caller);
            try
            {
                var snapshot = await brains.Get<ICallRoom>(ICallRoom.IdOf(hostBrain, callId)).GetSnapshotAsync(ct).ConfigureAwait(false);
                if (snapshot is null) { return (hostBrain, Results.StatusCode(StatusCodes.Status403Forbidden)); }

                var authority = http.RequestServices?.GetService<CallAuthority>() ?? new CallAuthority();
                _ = await authority.RequireAsync(snapshot, hostBrain, peer.Caller, CallAct.Signal, inviteCode: null, ct).ConfigureAwait(false);
                return (hostBrain, null);
            }
            catch (UnauthorizedAccessException ex)
            {
                return (hostBrain, CallsEndpoints.Forbidden(ex));
            }
        }
    }
}

// Source: Infrastructure/Wire/CallDataChannelCodec.cs
namespace IntoChat.Software.Calls.Infrastructure.Wire
{
    using IntoChat.Software.Calls.Infrastructure.Wire;
    using System.Text;
    using System.Text.Json;
    using IntoChat.Sdk.AI.Media;

    internal enum CallControlCommandKind
    {
        Unknown,
        Interrupt,
        PushToAsk,
    }

    internal readonly record struct CallControlCommand(CallControlCommandKind Kind, bool Active = false);

    internal static class CallDataChannelCodec
    {
        public static bool TryDecodeControl(ReadOnlySpan<byte> data, out CallControlCommand command)
        {
            command = default;
            if (data.IsEmpty) { return false; }

            try
            {
                using var doc = JsonDocument.Parse(data.ToArray());
                if (doc.RootElement.ValueKind != JsonValueKind.Object
                    || !doc.RootElement.TryGetProperty("type", out var typeProp)
                    || typeProp.ValueKind != JsonValueKind.String)
                {
                    return false;
                }

                return TryMapCommand(typeProp.GetString()?.Trim().ToLowerInvariant(), doc.RootElement, out command);
            }
            catch (JsonException)
            {
                return false;
            }
        }

        private static bool TryMapCommand(string? type, JsonElement root, out CallControlCommand command)
        {
            switch (type)
            {
                case "interrupt":
                    command = new CallControlCommand(CallControlCommandKind.Interrupt);
                    return true;

                case "push_to_ask":
                    var active = !root.TryGetProperty("active", out var activeProp) || activeProp.ValueKind != JsonValueKind.False;
                    command = new CallControlCommand(CallControlCommandKind.PushToAsk, active);
                    return true;

                default:
                    command = default;
                    return false;
            }
        }

        public static string EncodeStateJson(string state)
            => JsonSerializer.Serialize(new CallDataStateWire("state", state), PluginsMediaJsonContext.Default.CallDataStateWire);

        public static string EncodeStateJson(string state, int turnEpoch)
            => JsonSerializer.Serialize(new CallDataStateWire("state", state, turnEpoch), PluginsMediaJsonContext.Default.CallDataStateWire);

        public static string EncodeToolJson(string callId, string name, string status, string? label)
            => JsonSerializer.Serialize(new CallDataToolWire("tool", callId, name, status, label ?? name), PluginsMediaJsonContext.Default.CallDataToolWire);

        public static string EncodeErrorJson(string message)
            => JsonSerializer.Serialize(new CallDataErrorWire("error", message), PluginsMediaJsonContext.Default.CallDataErrorWire);

        public static string EncodeCapabilitiesJson(bool answer, bool captions, string? answerReason)
            => JsonSerializer.Serialize(new CallDataCapabilitiesWire("capabilities", answer, captions, answerReason), PluginsMediaJsonContext.Default.CallDataCapabilitiesWire);

        public static byte[] ToUtf8Bytes(string json) => Encoding.UTF8.GetBytes(json);
    }
}

// Source: Infrastructure/Wire/LiveKitWireDtos.cs
namespace IntoChat.Software.Calls.Infrastructure.Wire
{
    using System.Text.Json.Serialization;

    internal sealed record LiveKitDispatchWireRequest(
        [property: JsonPropertyName("agent_name")] string AgentName,
        [property: JsonPropertyName("room")] string Room,
        [property: JsonPropertyName("metadata")] string Metadata);

    internal sealed record LiveKitDispatchMetadataWire(
        [property: JsonPropertyName("brainId")] string BrainId,
        [property: JsonPropertyName("conversationId")] string ConversationId,
        [property: JsonPropertyName("roomId")] string RoomId,
        [property: JsonPropertyName("includeIno")] bool IncludeIno,
        [property: JsonPropertyName("videoEnabled")] bool VideoEnabled,
        [property: JsonPropertyName("modelId")] string? ModelId,
        [property: JsonPropertyName("realtimeModel")] string? RealtimeModel,
        [property: JsonPropertyName("voice")] string? Voice);

    internal sealed record LiveKitAdminVideoGrantWire(
        [property: JsonPropertyName("roomAdmin")] bool RoomAdmin,
        [property: JsonPropertyName("roomCreate")] bool RoomCreate,
        [property: JsonPropertyName("roomList")] bool? RoomList,
        [property: JsonPropertyName("room")] string Room);

    internal sealed record LiveKitAdminJwtWire(
        [property: JsonPropertyName("iss")] string Iss,
        [property: JsonPropertyName("nbf")] long Nbf,
        [property: JsonPropertyName("exp")] long Exp,
        [property: JsonPropertyName("video")] LiveKitAdminVideoGrantWire Video);

    internal sealed record LiveKitParticipantVideoGrantWire(
        [property: JsonPropertyName("roomJoin")] bool RoomJoin,
        [property: JsonPropertyName("room")] string Room,
        [property: JsonPropertyName("canPublish")] bool CanPublish,
        [property: JsonPropertyName("canSubscribe")] bool CanSubscribe,
        [property: JsonPropertyName("canPublishData")] bool CanPublishData,
        [property: JsonPropertyName("canUpdateOwnMetadata")] bool? CanUpdateOwnMetadata = null,
        [property: JsonPropertyName("kind")] string? Kind = null);

    internal sealed record LiveKitParticipantJwtWire(
        [property: JsonPropertyName("iss")] string Iss,
        [property: JsonPropertyName("sub")] string Sub,
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("nbf")] long Nbf,
        [property: JsonPropertyName("exp")] long Exp,
        [property: JsonPropertyName("attributes")] Dictionary<string, string>? Attributes,
        [property: JsonPropertyName("video")] LiveKitParticipantVideoGrantWire Video);

    internal sealed record CallDataStateWire(
        [property: JsonPropertyName("type")] string Type,
        [property: JsonPropertyName("state")] string State,
        [property: JsonPropertyName("turnEpoch")] int? TurnEpoch = null);

    internal sealed record CallDataToolWire(
        [property: JsonPropertyName("type")] string Type,
        [property: JsonPropertyName("callId")] string CallId,
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("status")] string Status,
        [property: JsonPropertyName("label")] string Label);

    internal sealed record CallDataErrorWire(
        [property: JsonPropertyName("type")] string Type,
        [property: JsonPropertyName("message")] string Message);

    internal sealed record CallDataCapabilitiesWire(
        [property: JsonPropertyName("type")] string Type,
        [property: JsonPropertyName("answer")] bool Answer,
        [property: JsonPropertyName("captions")] bool Captions,
        [property: JsonPropertyName("answerReason")] string? AnswerReason);

    internal sealed record CallErrorResponse([property: JsonPropertyName("error")] string Error);
}

// Source: Infrastructure/Wire/PluginsMediaJsonContext.cs
namespace IntoChat.Software.Calls.Infrastructure.Wire
{
    using IntoChat.Software.Calls.Infrastructure.Voice;
    using System.Text.Json;
    using System.Text.Json.Serialization;
    using IntoChat.Software.Calls.Application;
    using IntoChat.Software.Calls.Domain;
    using IntoChat.Software.Calls.Infrastructure;
    using IntoChat.Software.Calls.Infrastructure.Media;
    using IntoChat.Software.Calls.Infrastructure.Wire;
    using IntoChat.Software.Calls.Presentation;
    using IntoChat.Sdk.AI.Voice;

    [JsonSourceGenerationOptions(
        JsonSerializerDefaults.Web,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
    [JsonSerializable(typeof(LiveKitDispatchWireRequest))]
    [JsonSerializable(typeof(LiveKitDispatchMetadataWire))]
    [JsonSerializable(typeof(LiveKitAdminJwtWire))]
    [JsonSerializable(typeof(LiveKitParticipantJwtWire))]
    [JsonSerializable(typeof(CallDataStateWire))]
    [JsonSerializable(typeof(CallDataToolWire))]
    [JsonSerializable(typeof(CallDataErrorWire))]
    [JsonSerializable(typeof(CallDataCapabilitiesWire))]
    [JsonSerializable(typeof(CallErrorResponse))]
    [JsonSerializable(typeof(JoinCallRequest))]
    [JsonSerializable(typeof(SyncCallsRequest))]
    [JsonSerializable(typeof(SummonInoRequest))]
    [JsonSerializable(typeof(LeaveCallRequest))]
    [JsonSerializable(typeof(StartCallRequest))]
    [JsonSerializable(typeof(CreateInviteRequest))]
    [JsonSerializable(typeof(JoinByInviteRequest))]
    [JsonSerializable(typeof(RoomJoinToken))]
    [JsonSerializable(typeof(CallInviteTicket))]
    [JsonSerializable(typeof(CallRoomStatus))]
    [JsonSerializable(typeof(CallLaunchPlan))]
    [JsonSerializable(typeof(VoiceReadiness))]
    [JsonSerializable(typeof(AgentDispatchResult))]
    [JsonSerializable(typeof(IntoChat.Software.Calls.Contracts.CallArchiveItem[]))]
    [JsonSerializable(typeof(IntoChat.Software.Calls.Contracts.CallRecordDto))]
    [JsonSerializable(typeof(CallArchiveSyncResult))]
    [JsonSerializable(typeof(CallTranscriptLine[]))]
    [JsonSerializable(typeof(IntoChat.Software.Calls.Contracts.CallTranscriptLine[]), TypeInfoPropertyName = "ArchiveCallTranscriptLineArray")]
    [JsonSerializable(typeof(IntoChat.Software.Calls.Contracts.CallTranscriptLine), TypeInfoPropertyName = "ArchiveCallTranscriptLine")]
    [JsonSerializable(typeof(InoCursorPacket))]
    [JsonSerializable(typeof(InoActionDecisionPacket))]
    [JsonSerializable(typeof(MeshWebRtcSignalEnvelope))]
    [JsonSerializable(typeof(MeshWebRtcSignalEnvelope[]))]
    [JsonSerializable(typeof(IntoChat.Sdk.Cloud.Compute.RtcTokenRequest))]
    [JsonSerializable(typeof(IntoChat.Sdk.Cloud.Compute.RtcTokenResponse))]
    [JsonSerializable(typeof(TalkEvent))]
    [JsonSerializable(typeof(TalkTicketRequest))]
    [JsonSerializable(typeof(TalkTicketResponse))]
    [JsonSerializable(typeof(TranscriptionResponse))]
    [JsonSerializable(typeof(SpeechRequest))]
    internal sealed partial class PluginsMediaJsonContext : JsonSerializerContext;
}
