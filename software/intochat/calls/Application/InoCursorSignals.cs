using IntoChat.Software.Calls.Infrastructure.Wire;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Serialization;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.Storage;
using IntoChat.Sdk.AI.Media;

namespace IntoChat.Software.Calls.Application;

internal sealed record InoCursorPacket(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("nx")] double Nx,
    [property: JsonPropertyName("ny")] double Ny,
    [property: JsonPropertyName("actionId")] string? ActionId = null,
    [property: JsonPropertyName("label")] string? Label = null);

internal sealed record InoActionDecisionPacket(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("actionId")] string ActionId,
    [property: JsonPropertyName("approved")] bool Approved);

internal static class InoCursorProtocol
{
    public const string CollabTopic = "intochat.collab";

    public static byte[] EncodeCursor(double nx, double ny)
        => Encoding.UTF8.GetBytes(JsonSerializer.Serialize(
            new InoCursorPacket("cursor", Math.Clamp(nx, 0.0, 1.0), Math.Clamp(ny, 0.0, 1.0)),
            PluginsMediaJsonContext.Default.InoCursorPacket));

    public static byte[] EncodePing(double nx, double ny)
        => Encoding.UTF8.GetBytes(JsonSerializer.Serialize(
            new InoCursorPacket("ping", Math.Clamp(nx, 0.0, 1.0), Math.Clamp(ny, 0.0, 1.0)),
            PluginsMediaJsonContext.Default.InoCursorPacket));

    public static byte[] EncodeActionProposal(string actionId, string label, double nx, double ny)
        => Encoding.UTF8.GetBytes(JsonSerializer.Serialize(
            new InoCursorPacket("ino_action_proposal", Math.Clamp(nx, 0.0, 1.0), Math.Clamp(ny, 0.0, 1.0), actionId, label),
            PluginsMediaJsonContext.Default.InoCursorPacket));

    public static InoActionDecisionPacket? TryDecodeDecision(ReadOnlySpan<byte> payload)
    {
        try
        {
            var packet = JsonSerializer.Deserialize(payload, PluginsMediaJsonContext.Default.InoActionDecisionPacket);
            return packet is not null && string.Equals(packet.Type, "ino_action_decision", StringComparison.Ordinal)
                ? packet
                : null;
        }
        catch (JsonException) { return null; }
    }

    public static Task<InoActionDecisionPacket> EvaluateProposalPolicyAsync(
        InoCursorPacket proposal,
        Caller? caller,
        WritePlan? pendingWritePlan,
        bool userApproved)
    {
        ArgumentNullException.ThrowIfNull(proposal);
        var actionId = proposal.ActionId ?? string.Empty;
        if (!userApproved || (pendingWritePlan?.RequiresPerson == true && (caller is null || !caller.IsPersonInPerson(caller.Brain))))
        {
            return Task.FromResult(new InoActionDecisionPacket("ino_action_decision", actionId, false));
        }
        return Task.FromResult(new InoActionDecisionPacket("ino_action_decision", actionId, true));
    }
}

internal sealed class CloudSkyDiveClientSession : IAsyncDisposable
{
    private readonly ClientWebSocket _ws = new();

    public async Task ConnectAsync(Uri skyDiveWsUri, string computeEntitlementToken, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(skyDiveWsUri);
        ArgumentException.ThrowIfNullOrWhiteSpace(computeEntitlementToken);
        _ws.Options.SetRequestHeader("Authorization", $"Bearer {computeEntitlementToken.Trim()}");
        await _ws.ConnectAsync(skyDiveWsUri, ct).ConfigureAwait(false);
    }

    public async Task<InoCursorPacket?> RequestActionProposalAsync(string hint, CancellationToken ct)
    {
        var frameJson = BuildJsonObject("frame", "hint", hint);
        await _ws.SendAsync(Encoding.UTF8.GetBytes(frameJson), WebSocketMessageType.Text, true, ct).ConfigureAwait(false);
        var raw = await ReceiveTextAsync(ct).ConfigureAwait(false);
        return raw is null ? null : TryDecodeCursorPacket(raw);
    }

    public Task SendDecisionAsync(InoActionDecisionPacket decision, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(decision);
        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(decision, PluginsMediaJsonContext.Default.InoActionDecisionPacket));
        return _ws.SendAsync(bytes, WebSocketMessageType.Text, true, ct);
    }

    public async Task<InoActionDecisionPacket> SendDecisionAsync(
        InoCursorPacket proposal,
        Caller? caller,
        WritePlan? pendingWritePlan,
        bool userApproved,
        CancellationToken ct)
    {
        var decision = await InoCursorProtocol.EvaluateProposalPolicyAsync(
            proposal, caller, pendingWritePlan, userApproved).ConfigureAwait(false);
        await SendDecisionAsync(decision, ct).ConfigureAwait(false);
        return decision;
    }

    public Task SendBargeInCancelAsync(CancellationToken ct)
        => _ws.SendAsync(Encoding.UTF8.GetBytes("{\"type\":\"barge_in\"}"), WebSocketMessageType.Text, true, ct);

    public async ValueTask DisposeAsync()
    {
        try { if (_ws.State == WebSocketState.Open) { await _ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", CancellationToken.None).ConfigureAwait(false); } }
        catch (WebSocketException ex) { _ = ex; }
        _ws.Dispose();
    }

    private async Task<string?> ReceiveTextAsync(CancellationToken ct)
    {
        var buf = new byte[64 * 1024];
        var res = await _ws.ReceiveAsync(buf, ct).ConfigureAwait(false);
        return res.MessageType == WebSocketMessageType.Text && res.Count > 0 ? Encoding.UTF8.GetString(buf, 0, res.Count) : null;
    }

    private static InoCursorPacket? TryDecodeCursorPacket(string json)
    {
        try { return JsonSerializer.Deserialize(json, PluginsMediaJsonContext.Default.InoCursorPacket); }
        catch (JsonException) { return null; }
    }

    private static string BuildJsonObject(string type, string key, string value)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteString("type", type);
            w.WriteString(key, value);
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }
}