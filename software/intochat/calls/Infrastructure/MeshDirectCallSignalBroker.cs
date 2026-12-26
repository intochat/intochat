using IntoChat.Software.Calls.Infrastructure.Wire;
using System.Collections.Concurrent;
using IntoChat.Sdk.AI.Media;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace IntoChat.Software.Calls.Infrastructure;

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