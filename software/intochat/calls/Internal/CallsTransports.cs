// Consolidated by IntoChat OS v1.6 Slice 10.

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
using IntoChat.Software.Calls.Infrastructure.Wire;
using System.Collections.Concurrent;
using IntoChat.Sdk.AI.Media;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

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
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    private readonly ConcurrentDictionary<string, ConcurrentQueue<MeshWebRtcSignalEnvelope>> _mailboxes = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, (string ServerUrl, DateTimeOffset AdvertisedAt)> _meshSfuCapabilities = new(StringComparer.Ordinal);

    public void PostSignal(MeshWebRtcSignalEnvelope signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        ArgumentException.ThrowIfNullOrWhiteSpace(signal.CallId);
        ArgumentException.ThrowIfNullOrWhiteSpace(signal.ToPeerId);

        var queue = _mailboxes.GetOrAdd($"{signal.CallId}:{signal.ToPeerId}", static _ => new ConcurrentQueue<MeshWebRtcSignalEnvelope>());
        queue.Enqueue(signal);
        while (queue.Count > MaxSignalsPerCall) { queue.TryDequeue(out _); }
    }

    public MeshWebRtcSignalEnvelope[] DrainSignals(string callId, string recipientPeerId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(callId);
        ArgumentException.ThrowIfNullOrWhiteSpace(recipientPeerId);

        if (!_mailboxes.TryGetValue($"{callId}:{recipientPeerId}", out var queue)) { return []; }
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
        endpoints.MapPost("/mesh/v1/calls/{callId}/signal", async (
            string callId, HttpContext http, MeshDirectCallSignalBroker broker, CancellationToken ct) =>
        {
            var body = await http.Request.ReadFromJsonAsync(PluginsMediaJsonContext.Default.MeshWebRtcSignalEnvelope, ct).ConfigureAwait(false);
            if (body is null || string.IsNullOrWhiteSpace(body.ToPeerId) || string.IsNullOrWhiteSpace(body.Kind))
            {
                return Results.BadRequest();
            }

            broker.PostSignal(body with { CallId = callId });
            return Results.Accepted();
        });

        endpoints.MapGet("/mesh/v1/calls/{callId}/signal/{peerId}", (
            string callId, string peerId, MeshDirectCallSignalBroker broker) =>
        {
            var pending = broker.DrainSignals(callId, peerId);
            return Results.Json(pending, PluginsMediaJsonContext.Default.MeshWebRtcSignalEnvelopeArray);
        });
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
internal sealed partial class PluginsMediaJsonContext : JsonSerializerContext;
}
