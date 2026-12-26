using System.Collections.Concurrent;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Threading.Channels;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Testing;

namespace IntoChat.Tests.Unit.Invocation;

internal sealed class StubHttpHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handle)
    : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        => handle(request, cancellationToken);
}

internal sealed class FakeWebSocket : WebSocket
{
    private readonly Channel<(WebSocketMessageType Type, byte[] Payload, bool EndOfMessage, WebSocketCloseStatus? CloseStatus, string? CloseDesc)> _inbound =
        Channel.CreateUnbounded<(WebSocketMessageType, byte[], bool, WebSocketCloseStatus?, string?)>();
    private WebSocketState _state = WebSocketState.Open;
    private WebSocketCloseStatus? _closeStatus;
    private string? _closeDescription;
    private int _receiveCount;

    public ConcurrentQueue<string> SentTextFrames { get; } = new();
    public TaskCompletionSource<string> FirstSentFrame { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource CloseOutputStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource Terminated { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public bool HangCloseOutput { get; set; }
    public int ReceiveCount => Volatile.Read(ref _receiveCount);
    public bool CloseAsyncCalled { get; private set; }
    public bool CloseOutputCalled { get; private set; }
    public bool Aborted { get; private set; }

    public override WebSocketCloseStatus? CloseStatus => _closeStatus;
    public override string? CloseStatusDescription => _closeDescription;
    public override WebSocketState State => _state;
    public override string? SubProtocol => null;

    public void EnqueueText(string json)
        => _inbound.Writer.TryWrite((WebSocketMessageType.Text, Encoding.UTF8.GetBytes(json), true, null, null));

    public void EnqueueTextFragment(byte[] payload, bool endOfMessage)
        => _inbound.Writer.TryWrite((WebSocketMessageType.Text, payload, endOfMessage, null, null));

    public void EnqueueClose(WebSocketCloseStatus status, string description)
        => _inbound.Writer.TryWrite((WebSocketMessageType.Close, [], true, status, description));

    public override async Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer, CancellationToken cancellationToken)
    {
        var item = await _inbound.Reader.ReadAsync(cancellationToken).ConfigureAwait(false);
        Interlocked.Increment(ref _receiveCount);
        if (item.Type == WebSocketMessageType.Close)
        {
            _closeStatus = item.CloseStatus;
            _closeDescription = item.CloseDesc;
            _state = WebSocketState.CloseReceived;
            return new WebSocketReceiveResult(0, WebSocketMessageType.Close, true, item.CloseStatus, item.CloseDesc);
        }

        item.Payload.CopyTo(buffer.Array!, buffer.Offset);
        return new WebSocketReceiveResult(item.Payload.Length, item.Type, endOfMessage: item.EndOfMessage);
    }

    public override Task SendAsync(ArraySegment<byte> buffer, WebSocketMessageType messageType, bool endOfMessage, CancellationToken cancellationToken)
    {
        if (messageType == WebSocketMessageType.Text)
        {
            var text = Encoding.UTF8.GetString(buffer.Array!, buffer.Offset, buffer.Count);
            SentTextFrames.Enqueue(text);
            FirstSentFrame.TrySetResult(text);
        }

        return Task.CompletedTask;
    }

    public override Task CloseAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken)
    {
        CloseAsyncCalled = true;
        _closeStatus = closeStatus;
        _closeDescription = statusDescription;
        _state = WebSocketState.Closed;
        Terminated.TrySetResult();
        return Task.CompletedTask;
    }

    public override async Task CloseOutputAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken)
    {
        CloseOutputCalled = true;
        _closeStatus = closeStatus;
        _closeDescription = statusDescription;
        CloseOutputStarted.TrySetResult();
        if (HangCloseOutput)
        {
            await AsyncWait.UntilCancelledAsync(cancellationToken).ConfigureAwait(false);
        }

        _state = WebSocketState.CloseSent;
        Terminated.TrySetResult();
    }

    public override void Abort()
    {
        Aborted = true;
        _state = WebSocketState.Aborted;
        Terminated.TrySetResult();
    }

    public override void Dispose() => _state = WebSocketState.Closed;
}

internal static class BrainRelayStreamTestKit
{
    public static TestClock NewClock() => new(new DateTimeOffset(2026, 11, 27, 14, 0, 0, TimeSpan.Zero));

    public static BrainEnvelopeReceiver CreateReceiver(
        BrainId aliceBrain,
        BrainKeyPair aliceKeys,
        RingZeroTestHarness aliceOS,
        TestClock clock,
        Func<BrainId, BrainPublicKeys?>? lookup = null) =>
        TestRelayFactory.CreateReceiver(
            aliceBrain,
            aliceKeys,
            lookup ?? (_ => null),
            aliceOS.Edge,
            aliceOS.InvokeLocalAsync,
            aliceOS.PostLocalAsync,
            clock: clock);

    public static HttpClient CreateNoContentHttpClient() =>
        new(new StubHttpHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent))));
}
