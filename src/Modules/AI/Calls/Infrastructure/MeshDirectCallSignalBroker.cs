using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace IntoChat.OS.Modules.AI.Calls.Infrastructure;

/// <summary>
/// Tier-2 Sovereign Mesh WebRTC SDP Offer/Answer &amp; Trickle-ICE signaling message exchanged directly over
/// <c>:7443</c> P-256 Mutual TLS / <c>wg-mesh0</c> (<c>use_external_ip: false</c>, zero public STUN/TURN servers).
/// </summary>
public sealed record MeshWebRtcSignalEnvelope(
    string CallId,
    string FromPeerId,
    string ToPeerId,
    string Kind,
    string Payload,
    long SentAtUnixMs);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(MeshWebRtcSignalEnvelope))]
[JsonSerializable(typeof(MeshWebRtcSignalEnvelope[]))]
internal sealed partial class MeshWebRtcSignalJsonContext : JsonSerializerContext;

/// <summary>
/// Bounded in-memory signaling mailbox for Tier-2 direct P2P WebRTC friend calls over Sovereign Mesh (<c>wg-mesh0</c>).
/// Also tracks optional Tier-3 Mesh-advertised E2EE (<c>SFrame</c>) LiveKit SFU capability endpoints for 3+ group calls.
/// </summary>
public sealed class MeshDirectCallSignalBroker
{
    private const int MaxSignalsPerCall = 128;

    private readonly ConcurrentDictionary<string, ConcurrentQueue<MeshWebRtcSignalEnvelope>> _mailboxes = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, (string ServerUrl, DateTimeOffset AdvertisedAt)> _meshSfuCapabilities = new(StringComparer.Ordinal);

    public void PostSignal(MeshWebRtcSignalEnvelope signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        ArgumentException.ThrowIfNullOrWhiteSpace(signal.CallId);
        ArgumentException.ThrowIfNullOrWhiteSpace(signal.ToPeerId);

        var key = $"{signal.CallId}:{signal.ToPeerId}";
        var queue = _mailboxes.GetOrAdd(key, static _ => new ConcurrentQueue<MeshWebRtcSignalEnvelope>());
        queue.Enqueue(signal);
        while (queue.Count > MaxSignalsPerCall)
        {
            queue.TryDequeue(out _);
        }
    }

    public MeshWebRtcSignalEnvelope[] DrainSignals(string callId, string recipientPeerId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(callId);
        ArgumentException.ThrowIfNullOrWhiteSpace(recipientPeerId);

        var key = $"{callId}:{recipientPeerId}";
        if (!_mailboxes.TryGetValue(key, out var queue))
        {
            return [];
        }

        var drained = new List<MeshWebRtcSignalEnvelope>();
        while (queue.TryDequeue(out var item))
        {
            drained.Add(item);
        }

        return [.. drained];
    }

    public void AdvertiseMeshSfuCapability(string peerId, string sfuWsUrl)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(peerId);
        ArgumentException.ThrowIfNullOrWhiteSpace(sfuWsUrl);
        _meshSfuCapabilities[peerId] = (sfuWsUrl.Trim(), DateTimeOffset.UtcNow);
    }

    public string? TryResolveMeshAdvertisedSfuUrl()
        => _meshSfuCapabilities.Values
            .OrderByDescending(static x => x.AdvertisedAt)
            .Select(static x => x.ServerUrl)
            .FirstOrDefault();

    public static void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/mesh/v1/calls/{callId}/signal", async (
            string callId,
            HttpContext http,
            MeshDirectCallSignalBroker broker,
            CancellationToken ct) =>
        {
            var body = await http.Request.ReadFromJsonAsync(MeshWebRtcSignalJsonContext.Default.MeshWebRtcSignalEnvelope, ct).ConfigureAwait(false);
            if (body is null || string.IsNullOrWhiteSpace(body.ToPeerId) || string.IsNullOrWhiteSpace(body.Kind))
            {
                return Results.BadRequest();
            }

            var normalized = body with { CallId = callId };
            broker.PostSignal(normalized);
            return Results.Accepted();
        });

        endpoints.MapGet("/mesh/v1/calls/{callId}/signal/{peerId}", (
            string callId,
            string peerId,
            MeshDirectCallSignalBroker broker) =>
        {
            var pending = broker.DrainSignals(callId, peerId);
            return Results.Json(pending, MeshWebRtcSignalJsonContext.Default.MeshWebRtcSignalEnvelopeArray);
        });
    }
}
