using System.Net;
using System.Net.WebSockets;
using System.Text.Json;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Testing;

namespace IntoChat.Tests.Unit.Invocation;

public sealed class BrainRelayStreamReconnectFacts
{
    [Theory]
    [InlineData(WebSocketCloseStatus.PolicyViolation)]
    [InlineData(WebSocketCloseStatus.MessageTooBig)]
    public async Task WebSocketStreamHandles1008And1009WithExponentialBackoffWithoutHotSpin(WebSocketCloseStatus closeStatus)
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = BrainRelayStreamTestKit.NewClock();
        using var aliceKeys = BrainKeyPair.Generate();
        await using var aliceOS = RingZeroTestHarness.Create();
        var receiver = BrainRelayStreamTestKit.CreateReceiver(new BrainId("alice"), aliceKeys, aliceOS, clock);
        var connectCount = 0;
        var secondConnect = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var loopCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        using var http = BrainRelayStreamTestKit.CreateNoContentHttpClient();
        var client = new HttpBrainRelayClient(http, new Uri("https://relay.example"), timeProvider: clock, options: new BrainRelayClientOptions
        {
            InitialReconnectDelay = TimeSpan.FromSeconds(2),
            MaxReconnectDelay = TimeSpan.FromSeconds(16),
            JitterFactor = 0.0,
            WebSocketConnectAsync = (_, _, _) => NextSocketOnReconnect(ref connectCount, closeStatus, secondConnect),
        });

        var loopTask = client.RunStreamLoopAsync(receiver, loopCts.Token);
        await clock.AdvanceWhenScheduledAsync(expectedDue: TimeSpan.FromSeconds(2), advanceBy: TimeSpan.FromSeconds(1), ct: ct);
        Assert.Equal(1, Volatile.Read(ref connectCount));
        clock.Advance(TimeSpan.FromSeconds(1));
        await secondConnect.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        Assert.Equal(2, Volatile.Read(ref connectCount));

        await loopCts.CancelAsync();
        await loopTask;
    }

    private static Task<WebSocket> NextSocketOnReconnect(ref int connectCount, WebSocketCloseStatus closeStatus, TaskCompletionSource secondConnect)
    {
        var attempt = Interlocked.Increment(ref connectCount);
        var ws = new FakeWebSocket();
        if (attempt == 1)
        {
            ws.EnqueueClose(closeStatus, "test-close");
        }
        else
        {
            secondConnect.TrySetResult();
        }

        return Task.FromResult<WebSocket>(ws);
    }

    [Fact]
    public async Task WebSocketUpgradeRejectionFallsBackGracefullyToHttpPolling()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = BrainRelayStreamTestKit.NewClock();
        using var aliceKeys = BrainKeyPair.Generate();
        await using var aliceOS = RingZeroTestHarness.Create();
        var receiver = BrainRelayStreamTestKit.CreateReceiver(new BrainId("alice"), aliceKeys, aliceOS, clock);
        var httpPollTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var wsAttempts = 0;

        using var http = new HttpClient(new StubHttpHandler((req, _) =>
        {
            if (req.Method == HttpMethod.Get && req.RequestUri?.AbsolutePath == "/circle/v1/brains/next") { httpPollTcs.TrySetResult(); return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent)); }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }));
        using var loopCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var client = new HttpBrainRelayClient(http, new Uri("https://relay.example"), timeProvider: clock, options: new BrainRelayClientOptions
        {
            InitialReconnectDelay = TimeSpan.FromSeconds(1),
            HttpFallbackDuration = TimeSpan.FromSeconds(10),
            WebSocketConnectAsync = (_, _, _) => { Interlocked.Increment(ref wsAttempts); return Task.FromException<WebSocket>(new WebSocketException(WebSocketError.NotAWebSocket, "Proxy rejected upgrade.")); },
        });

        var loopTask = client.RunStreamLoopAsync(receiver, loopCts.Token);
        await httpPollTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        await loopCts.CancelAsync();
        await loopTask;
        Assert.True(wsAttempts >= 1);
    }

    [Fact]
    public async Task HealthyWebSocketSessionResetsConsecutiveFailuresBefore1008ReconnectBackoff()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = BrainRelayStreamTestKit.NewClock();
        using var aliceKeys = BrainKeyPair.Generate();
        await using var aliceOS = RingZeroTestHarness.Create();
        var receiver = BrainRelayStreamTestKit.CreateReceiver(new BrainId("alice"), aliceKeys, aliceOS, clock);
        var attempt = 0;
        TaskCompletionSource thirdAttempt = new(TaskCreationOptions.RunContinuationsAsynchronously), fourthAttempt = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using var http = BrainRelayStreamTestKit.CreateNoContentHttpClient();
        using var loopCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var client = new HttpBrainRelayClient(http, new Uri("https://relay.example"), timeProvider: clock, options: new BrainRelayClientOptions
        {
            InitialReconnectDelay = TimeSpan.FromSeconds(2),
            MaxReconnectDelay = TimeSpan.FromSeconds(30),
            JitterFactor = 0.0,
            WebSocketConnectAsync = (_, _, _) => HandleAttemptForResetTest(ref attempt, thirdAttempt, fourthAttempt),
        });

        var loopTask = client.RunStreamLoopAsync(receiver, loopCts.Token);
        await clock.AdvanceWhenScheduledAsync(expectedDue: TimeSpan.FromSeconds(2), ct: ct);
        await clock.AdvanceWhenScheduledAsync(expectedDue: TimeSpan.FromSeconds(4), ct: ct);
        await thirdAttempt.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        await clock.AdvanceWhenScheduledAsync(expectedDue: TimeSpan.FromSeconds(2), ct: ct);
        await fourthAttempt.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        Assert.Equal(4, Volatile.Read(ref attempt));
        await loopCts.CancelAsync();
        await loopTask;
    }

    private static Task<WebSocket> HandleAttemptForResetTest(ref int attempt, TaskCompletionSource thirdAttempt, TaskCompletionSource fourthAttempt)
    {
        var current = Interlocked.Increment(ref attempt);
        if (current <= 2) { return Task.FromException<WebSocket>(new WebSocketException(WebSocketError.Faulted)); }
        if (current == 3)
        {
            var ws = new FakeWebSocket();
            ws.EnqueueText(JsonSerializer.Serialize(new BrainStreamFrame(BrainStreamFrameTypes.AuthOk), BrainStreamJsonContext.Default.BrainStreamFrame));
            ws.EnqueueClose(WebSocketCloseStatus.PolicyViolation, "policy");
            thirdAttempt.TrySetResult();
            return Task.FromResult<WebSocket>(ws);
        }
        fourthAttempt.TrySetResult();
        return Task.FromResult<WebSocket>(new FakeWebSocket());
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task WebSocket401And403TriggerForcedAuthRefreshAndExponentialBackoffWithoutHttpFallback(HttpStatusCode statusCode)
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = BrainRelayStreamTestKit.NewClock();
        using var aliceKeys = BrainKeyPair.Generate();
        await using var aliceOS = RingZeroTestHarness.Create();
        var receiver = BrainRelayStreamTestKit.CreateReceiver(new BrainId("alice"), aliceKeys, aliceOS, clock);
        int httpPollCount = 0, refreshCalls = 0, wsAttempts = 0;
        var secondAttempt = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var http = BrainRelayStreamFallbackFacts.CreateCountingHttpClient(() => Interlocked.Increment(ref httpPollCount));
        using var loopCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var client = new HttpBrainRelayClient(http, new Uri("https://relay.example"), timeProvider: clock, options: new BrainRelayClientOptions
        {
            InitialReconnectDelay = TimeSpan.FromSeconds(2),
            MaxReconnectDelay = TimeSpan.FromSeconds(16),
            JitterFactor = 0.0,
            RefreshAuthOnHandshakeFailureAsync = (_, _) => { Interlocked.Increment(ref refreshCalls); return ValueTask.CompletedTask; },
            WebSocketConnectAsync = (_, _, _) => { if (Interlocked.Increment(ref wsAttempts) == 2) { secondAttempt.TrySetResult(); } return Task.FromException<WebSocket>(new HttpRequestException($"HTTP {(int)statusCode}", null, statusCode)); },
        });
        var loopTask = client.RunStreamLoopAsync(receiver, loopCts.Token);
        await clock.AdvanceWhenScheduledAsync(expectedDue: TimeSpan.FromSeconds(2), advanceBy: TimeSpan.Zero, ct: ct);
        Assert.Equal(1, Volatile.Read(ref wsAttempts));
        clock.Advance(TimeSpan.FromSeconds(2));
        await secondAttempt.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        Assert.True(Volatile.Read(ref refreshCalls) >= 1);
        Assert.Equal(0, Volatile.Read(ref httpPollCount));
        await loopCts.CancelAsync();
        await loopTask;
    }
}
