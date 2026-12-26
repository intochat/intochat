using IntoChat.Sdk.AI.Agents;
using IntoChat.Software.Calls.Infrastructure.Wire;
using IntoChat.Software.Calls.Infrastructure.Voice;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Software.Calls.Infrastructure;
using IntoChat.Software.Calls.Infrastructure.Media;
using IntoChat.Software.Calls.Presentation;
using IntoChat.Sdk.AI.Media;
using IntoChat.Sdk.AI.Voice;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace IntoChat.Software.Calls.Presentation;

internal static class TalkWebSocketEndpoint
{
    internal const string Route = "/ai/talk";
    private const int MaxMessageBytes = 64 * 1024;

    public static void MapTalkEndpoint(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapGet(Route, HandleAsync);
    }

    internal static async Task<IResult> HandleAsync(
        HttpContext http,
        TalkTicketStore tickets,
        CancellationToken ct)
    {
        var rawConversation = http.Request.Query["conversation"].FirstOrDefault();
        if (!ConversationId.TryParse(rawConversation, out var conversation))
        {
            return CallsEndpoints.BadError("Valid conversation query parameter is required.");
        }

        if (!TryAuthorize(http, tickets, conversation, out var caller))
        {
            return Results.Unauthorized();
        }

        if (!http.WebSockets.IsWebSocketRequest)
        {
            return CallsEndpoints.BadError("WebSocket upgrade is required for /ai/talk.");
        }

        using var socket = await http.WebSockets.AcceptWebSocketAsync().ConfigureAwait(false);
        await RunFullDuplexLoopAsync(socket, caller, ct).ConfigureAwait(false);
        return Results.Empty;
    }

    internal static bool TryAuthorize(
        HttpContext http,
        TalkTicketStore tickets,
        ConversationId conversation,
        out Caller? caller)
    {
        caller = null;
        var ticket = http.Request.Query["ticket"].FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(ticket))
        {
            return tickets.TryRedeem(ticket, conversation, out caller);
        }

        if (http.Connection.RemoteIpAddress is { } remoteIp && IPAddress.IsLoopback(remoteIp))
        {
            caller = (http.RequestServices is not null ? http.GetStampedCaller() : null)
                ?? Caller.OfPerson(new BrainId(IntoChatOSNames.DefaultOwnerBrainId), IntoChatOSNames.DefaultOwnerBrainId);
            return true;
        }

        return false;
    }

    internal static async Task RunFullDuplexLoopAsync(
        WebSocket socket,
        Caller? caller,
        CancellationToken ct,
        Func<CancellationToken, Task>? onTurnStart = null,
        TalkToolDispatcher? toolDispatcher = null)
    {
        CancellationTokenSource? activeTurnCts = null;
        var buffer = new byte[4096];

        try
        {
            await SendEventAsync(socket, new TalkState("listening"), ct).ConfigureAwait(false);

            while (socket.State == WebSocketState.Open && !ct.IsCancellationRequested)
            {
                var (closed, messageType, payload) = await ReceiveMessageAsync(socket, buffer, ct).ConfigureAwait(false);
                if (closed) { break; }
                if (messageType != WebSocketMessageType.Text || payload.Length == 0) { continue; }

                if (!TryReadCommandType(payload, out var commandType, out var speaker))
                {
                    await SendEventAsync(socket, new TalkError("Invalid JSON control frame."), ct).ConfigureAwait(false);
                    continue;
                }

                if (string.Equals(commandType, "barge_in", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(commandType, "interrupt", StringComparison.OrdinalIgnoreCase))
                {
                    CancelActiveTurn(ref activeTurnCts, toolDispatcher);
                    await SendEventAsync(socket, new TalkBargeInAck(), ct).ConfigureAwait(false);
                    continue;
                }

                if (string.Equals(commandType, "end", StringComparison.OrdinalIgnoreCase))
                {
                    CancelActiveTurn(ref activeTurnCts, toolDispatcher);
                    if (socket.State == WebSocketState.Open)
                    {
                        await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "ended", ct).ConfigureAwait(false);
                    }
                    break;
                }

                if (string.Equals(commandType, "tool", StringComparison.OrdinalIgnoreCase))
                {
                    var isOwner = caller is not null && !GuestSurface.Is(caller)
                        && (string.IsNullOrWhiteSpace(speaker)
                            || string.Equals(speaker, caller.Brain.Value, StringComparison.OrdinalIgnoreCase));
                    if (!isOwner)
                    {
                        await SendEventAsync(
                            socket,
                            new TalkError("Private owner memory and brain tools are disabled while multiple people or guests are in the call."),
                            ct).ConfigureAwait(false);
                    }
                    continue;
                }

                if (string.Equals(commandType, "turn", StringComparison.OrdinalIgnoreCase) && onTurnStart is not null)
                {
                    CancelActiveTurn(ref activeTurnCts, toolDispatcher);
                    activeTurnCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    var turnToken = activeTurnCts.Token;
                    _ = Task.Run(() => onTurnStart(turnToken), CancellationToken.None);
                }
            }
        }
        finally
        {
            CancelActiveTurn(ref activeTurnCts, toolDispatcher);
        }
    }

    internal static void CancelActiveTurn(ref CancellationTokenSource? activeTurnCts, TalkToolDispatcher? toolDispatcher = null)
    {
        var prior = Interlocked.Exchange(ref activeTurnCts, null);
        if (prior is not null)
        {
            try { prior.Cancel(); }
            catch (ObjectDisposedException) { }
            finally { prior.Dispose(); }
        }

        toolDispatcher?.CancelActive();
    }

    internal static Task SendEventAsync(WebSocket socket, TalkEvent evt, CancellationToken ct)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(evt, PluginsMediaJsonContext.Default.TalkEvent);
        return socket.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, ct);
    }

    private static async Task<(bool Closed, WebSocketMessageType MessageType, byte[] Payload)> ReceiveMessageAsync(
        WebSocket socket, byte[] buffer, CancellationToken ct)
    {
        using var ms = new MemoryStream();
        WebSocketReceiveResult result;
        do
        {
            result = await socket.ReceiveAsync(buffer, ct).ConfigureAwait(false);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                return (true, WebSocketMessageType.Close, []);
            }

            if (ms.Length + result.Count > MaxMessageBytes)
            {
                return (true, WebSocketMessageType.Close, []);
            }

            ms.Write(buffer, 0, result.Count);
        }
        while (!result.EndOfMessage);

        return (false, result.MessageType, ms.ToArray());
    }

    private static bool TryReadCommandType(byte[] payload, out string? commandType, out string? speaker)
    {
        commandType = null;
        speaker = null;
        try
        {
            using var doc = JsonDocument.Parse(payload);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) { return false; }
            if (doc.RootElement.TryGetProperty("type", out var typeProp) && typeProp.ValueKind == JsonValueKind.String)
            {
                commandType = typeProp.GetString();
            }
            if (doc.RootElement.TryGetProperty("speaker", out var speakerProp) && speakerProp.ValueKind == JsonValueKind.String)
            {
                speaker = speakerProp.GetString();
            }
            return !string.IsNullOrWhiteSpace(commandType);
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
