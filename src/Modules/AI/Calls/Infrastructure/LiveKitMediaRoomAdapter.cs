using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Capabilities.Http;
using IntoChat.OS.Modules.AI.Calls;
using IntoChat.OS.Modules.AI.Calls.Application;
using IntoChat.OS.Modules.AI.Calls.Domain;
using IntoChat.OS.Modules.AI.Voice;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Calls.Infrastructure;

public sealed class LiveKitOptions
{
    public const string SectionName = "LiveKit";
    public const string DefaultDevKey = "devkey";
    public const string DefaultDevSecret = "secret";

    // Defaults match `livekit/livekit-server --dev` in Aspire AppHost (loopback dev only).
    public string ServerUrl { get; set; } = "ws://localhost:7880";
    public string? InternalUrl { get; set; }
    public string ApiKey { get; set; } = DefaultDevKey;
    public string ApiSecret { get; set; } = DefaultDevSecret;
    public TimeSpan TokenTtl { get; set; } = TimeSpan.FromHours(1);

    /// <summary>
    /// Normalizes whitespace/newlines (e.g., from <c>gh secret set</c> or Key Vault imports) and enforces
    /// fail-closed validation: non-loopback LiveKit servers MUST NOT use empty or hardcoded <c>devkey</c>/<c>secret</c> pairs.
    /// </summary>
    public void EnsureSecureCredentials()
    {
        ServerUrl = ServerUrl?.Trim() ?? string.Empty;
        InternalUrl = string.IsNullOrWhiteSpace(InternalUrl) ? null : InternalUrl.Trim();
        ApiKey = ApiKey?.Trim() ?? string.Empty;
        ApiSecret = ApiSecret?.Trim() ?? string.Empty;

        if (Uri.TryCreate(ServerUrl, UriKind.Absolute, out var uri)
            && !uri.IsLoopback
            && !string.Equals(uri.Host, "livekit", StringComparison.OrdinalIgnoreCase)
            && (string.IsNullOrWhiteSpace(ApiKey)
                || string.IsNullOrWhiteSpace(ApiSecret)
                || string.Equals(ApiKey, DefaultDevKey, StringComparison.Ordinal)
                || string.Equals(ApiSecret, DefaultDevSecret, StringComparison.Ordinal)))
        {
            throw new InvalidOperationException(
                "Remote LiveKit servers cannot use empty or default 'devkey'/'secret' credentials. Configure LiveKit:ApiKey and a strong LiveKit:ApiSecret.");
        }
    }
}

/// <summary>
/// Test double: the same room shapes and transitions as the neuron, without the friend roster or the
/// brain-boundary authority (tests drive it with an explicit ambient caller).
/// </summary>
internal sealed class InMemoryCallRoomRepository : ICallRoomRepository
{
    private readonly ConcurrentDictionary<string, CallRoom> _rooms = new(StringComparer.OrdinalIgnoreCase);

    public Task<CallRoomSnapshot?> FindAsync(CallId callId, CancellationToken ct)
        => Task.FromResult(_rooms.TryGetValue(callId.Value, out var room) ? Snapshot(room) : null);

    public Task<CallRoomSnapshot?> FindAsync(BrainId hostBrain, CallId callId, CancellationToken ct)
        => FindAsync(callId, ct);

    public Task<CallRoomSnapshot?> FindByInviteCodeAsync(string inviteCode, DateTimeOffset nowUtc, CancellationToken ct)
        => Task.FromResult(_rooms.Values.FirstOrDefault(room => room.IsInviteValid(inviteCode, nowUtc)) is { } room
            ? Snapshot(room)
            : null);

    public Task<CallRoomSnapshot> ConfigureAsync(
        BrainId hostBrain,
        CallId callId,
        string conversationId,
        bool includeIno,
        CallMedia media,
        CancellationToken ct)
    {
        var room = GetOrCreate(hostBrain, callId, conversationId);
        room.SetIncludeIno(includeIno);
        if (media == CallMedia.Video) { room.EnableVideo(); }
        return Task.FromResult(Snapshot(room)!);
    }

    public Task<(CallRoomSnapshot Room, bool WasEmpty)> JoinParticipantAsync(
        BrainId hostBrain,
        CallId callId,
        string conversationId,
        Participant participant,
        bool? includeIno,
        string? inviteCode,
        CancellationToken ct)
    {
        var room = GetOrCreate(hostBrain, callId, conversationId);
        if (includeIno.HasValue) { room.SetIncludeIno(includeIno.Value); }
        var wasEmpty = room.HumanCount == 0;
        room.Join(participant);
        return Task.FromResult((Snapshot(room)!, wasEmpty));
    }

    public Task LeaveParticipantAsync(BrainId hostBrain, CallId callId, ParticipantId participantId, CancellationToken ct)
    {
        if (_rooms.TryGetValue(callId.Value, out var room)) { room.Leave(participantId); }
        return Task.CompletedTask;
    }

    public Task<CallRoomSnapshot> IncludeInoAsync(BrainId hostBrain, CallId callId, CancellationToken ct)
    {
        if (!_rooms.TryGetValue(callId.Value, out var room))
        {
            throw new InvalidOperationException($"Call room '{callId.Value}' was not found.");
        }

        room.SummonAssistant();
        return Task.FromResult(Snapshot(room)!);
    }

    public Task MarkAgentDispatchedAsync(BrainId hostBrain, CallId callId, bool dispatched, string? error, CancellationToken ct)
    {
        if (_rooms.TryGetValue(callId.Value, out var room)) { room.MarkAgentDispatched(dispatched, error); }
        return Task.CompletedTask;
    }

    public Task<CallInvite> IssueInviteAsync(
        BrainId hostBrain,
        CallId callId,
        string conversationId,
        string code,
        DateTimeOffset expiresAtUtc,
        CancellationToken ct)
        => Task.FromResult(GetOrCreate(hostBrain, callId, conversationId).IssueInvite(code, expiresAtUtc));

    public Task<CallTranscriptLine[]> ReadTranscriptAsync(BrainId hostBrain, CallId callId, CancellationToken ct)
        => Task.FromResult(Array.Empty<CallTranscriptLine>());

    private CallRoom GetOrCreate(BrainId hostBrain, CallId callId, string conversationId)
    {
        var room = _rooms.GetOrAdd(callId.Value, _ => new CallRoom(callId, conversationId, hostBrain: hostBrain.Value));
        if (string.IsNullOrWhiteSpace(room.HostBrain)) { room.SetHostBrain(hostBrain.Value); }
        return room;
    }

    private static CallRoomSnapshot? Snapshot(CallRoom room)
        => CallRoomState.Snapshot(CallRoomState.Persist(room), room.Id.Value, room.HostBrain ?? string.Empty);
}

/// <summary>
/// LiveKit adapter for <see cref="IMediaRoomPort"/>.
/// Issues standards-compliant LiveKit HS256 JWT room tokens without extra NuGet dependencies.
/// </summary>
internal sealed class LiveKitMediaRoomAdapter(
    IConfiguration configuration,
    IEgress egress,
    TimeProvider clock,
    ILogger<LiveKitMediaRoomAdapter> logger,
    IntoChat.OS.Host.Conversations.ConversationDefaults? defaults = null) : IMediaRoomPort
{
    internal const string HttpClientName = "ai.calls.livekit";

    public bool IsConfigured => !string.IsNullOrWhiteSpace(configuration[$"{LiveKitOptions.SectionName}:ServerUrl"]);

    private LiveKitOptions ReadOptions()
    {
        var options = new LiveKitOptions();
        configuration.GetSection(LiveKitOptions.SectionName).Bind(options);
        options.EnsureSecureCredentials();
        return options;
    }

    public Task<RoomJoinToken> IssueJoinTokenAsync(CallId roomId, Participant participant, CancellationToken ct)
    {
        var options = ReadOptions();
        var now = clock.GetUtcNow();
        var exp = now.Add(options.TokenTtl);

        var jwt = CreateLiveKitJwt(
            options.ApiKey.Trim(),
            options.ApiSecret.Trim(),
            roomName: roomId.Value,
            identity: participant.Id.Value,
            displayName: participant.DisplayName,
            nbf: now.AddSeconds(-30).ToUnixTimeSeconds(),
            exp: exp.ToUnixTimeSeconds(),
            role: participant.Kind switch
            {
                ParticipantKind.Scribe => CallParticipantRole.Scribe,
                ParticipantKind.Agent => CallParticipantRole.Assistant,
                _ => CallParticipantRole.Human,
            });

        return Task.FromResult(new RoomJoinToken(
            ServerUrl: options.ServerUrl,
            Token: jwt,
            RoomName: roomId.Value,
            ParticipantIdentity: participant.Id.Value));
    }

    public Task<AgentDispatchResult> DispatchAgentAsync(CallId roomId, string brainId, string conversationId, CancellationToken ct)
        => DispatchAgentAsync(roomId, brainId, conversationId, options: null, ct);

    public async Task<AgentDispatchResult> DispatchAgentAsync(
        CallId roomId,
        string brainId,
        string conversationId,
        CallAgentDispatchOptions? options,
        CancellationToken ct)
    {
        var liveKit = ReadOptions();
        var dispatchBase = string.IsNullOrWhiteSpace(liveKit.InternalUrl) ? liveKit.ServerUrl : liveKit.InternalUrl;
        var httpBase = dispatchBase
            .Replace("wss://", "https://", StringComparison.OrdinalIgnoreCase)
            .Replace("ws://", "http://", StringComparison.OrdinalIgnoreCase)
            .TrimEnd('/');

        var now = clock.GetUtcNow();
        var adminJwt = CreateLiveKitAdminJwt(
            liveKit.ApiKey,
            liveKit.ApiSecret,
            roomName: roomId.Value,
            nbf: now.AddSeconds(-5).ToUnixTimeSeconds(),
            exp: now.AddMinutes(5).ToUnixTimeSeconds());

        var realtimeModel = configuration["OpenAI:RealtimeModel"];
        var rawVoice = string.IsNullOrWhiteSpace(options?.Voice) ? configuration["OpenAI:RealtimeVoice"] : options!.Voice;
        var voice = VoiceSettings.ResolveOpenAiRealtimeVoice(rawVoice);
        var modelId = string.IsNullOrWhiteSpace(options?.ModelId) ? null : options!.ModelId!.Trim();
        var videoEnabled = options?.VideoEnabled ?? false;

        var voiceAgentName = configuration["LiveKit:VoiceAgentName"];
        if (string.IsNullOrWhiteSpace(voiceAgentName))
        {
            var defaultAgent = (defaults ?? IntoChat.OS.Host.Conversations.ConversationDefaults.Generic).DefaultAgentId;
            voiceAgentName = $"{defaultAgent}-voice";
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, $"{httpBase}/twirp/livekit.AgentDispatchService/CreateDispatch")
        {
            Content = new StringContent(
                JsonSerializer.Serialize(new
                {
                    agent_name = voiceAgentName,
                    room = roomId.Value,
                    metadata = JsonSerializer.Serialize(new
                    {
                        brainId,
                        conversationId,
                        roomId = roomId.Value,
                        includeIno = true,
                        videoEnabled,
                        modelId,
                        realtimeModel,
                        voice,
                    }),
                }),
                Encoding.UTF8,
                "application/json"),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminJwt);

        try
        {
            using var client = egress.Client(HttpClientName);
            using var response = await client.SendAsync(request, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                var error = $"LiveKit agent dispatch returned {(int)response.StatusCode}: {body}".Trim();
                logger.LogWarning("LiveKit agent dispatch returned {StatusCode} for room {RoomId}.", (int)response.StatusCode, roomId.Value);
                return new AgentDispatchResult(Dispatched: false, Error: error);
            }

            return new AgentDispatchResult(Dispatched: true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "LiveKit agent dispatch failed for room {RoomId}.", roomId.Value);
            return new AgentDispatchResult(Dispatched: false, Error: ex.Message);
        }
    }

    internal static string CreateLiveKitAdminJwt(string apiKey, string apiSecret, string roomName, long nbf, long exp, bool roomList = false)
    {
        var trimmedKey = apiKey.Trim();
        var trimmedSecret = apiSecret.Trim();
        var headerJson = """{"alg":"HS256","typ":"JWT"}""";
        var payloadJson = roomList
            ? JsonSerializer.Serialize(new
            {
                iss = trimmedKey,
                nbf,
                exp,
                video = new { roomAdmin = true, roomCreate = true, roomList = true, room = roomName },
            })
            : JsonSerializer.Serialize(new
            {
                iss = trimmedKey,
                nbf,
                exp,
                video = new { roomAdmin = true, roomCreate = true, room = roomName },
            });
        var signingInput = $"{Base64UrlEncode(Encoding.UTF8.GetBytes(headerJson))}.{Base64UrlEncode(Encoding.UTF8.GetBytes(payloadJson))}";
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(trimmedSecret));
        return $"{signingInput}.{Base64UrlEncode(hmac.ComputeHash(Encoding.UTF8.GetBytes(signingInput)))}";
    }

    internal static string CreateLiveKitJwt(
        string apiKey,
        string apiSecret,
        string roomName,
        string identity,
        string displayName,
        long nbf,
        long exp,
        CallParticipantRole role = CallParticipantRole.Human)
    {
        var trimmedKey = apiKey.Trim();
        var trimmedSecret = apiSecret.Trim();
        var headerJson = """{"alg":"HS256","typ":"JWT"}""";
        // A human joins as a standard participant. The assistant and the scribe are agents, so
        // clients can tell them apart from people and the server may honour publish-on-behalf.
        object video = role == CallParticipantRole.Human
            ? new
            {
                roomJoin = true,
                room = roomName,
                canPublish = true,
                canSubscribe = true,
                canPublishData = true,
            }
            : new
            {
                roomJoin = true,
                room = roomName,
                canPublish = true,
                canSubscribe = true,
                canPublishData = true,
                canUpdateOwnMetadata = true,
                kind = "agent",
            };
        var payloadJson = role == CallParticipantRole.Human
            ? JsonSerializer.Serialize(new { iss = trimmedKey, sub = identity, name = displayName, nbf, exp, video })
            : JsonSerializer.Serialize(new
            {
                iss = trimmedKey,
                sub = identity,
                name = displayName,
                nbf,
                exp,
                attributes = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    [CallParticipantRoleAttributes.Attribute] = role.Wire(),
                },
                video,
            });

        var headerB64 = Base64UrlEncode(Encoding.UTF8.GetBytes(headerJson));
        var payloadB64 = Base64UrlEncode(Encoding.UTF8.GetBytes(payloadJson));
        var signingInput = $"{headerB64}.{payloadB64}";

        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(trimmedSecret));
        var signature = hmac.ComputeHash(Encoding.UTF8.GetBytes(signingInput));
        return $"{signingInput}.{Base64UrlEncode(signature)}";
    }

    private static string Base64UrlEncode(byte[] bytes)
        => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
