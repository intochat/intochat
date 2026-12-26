using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Authentication;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Testing;

namespace IntoChat.Tests.Unit.Invocation;

public sealed class BrainRelayStreamFallbackFacts
{
    [Fact]
    public void IsWebSocketUpgradeRejectedClassifiesOnlyGenuineUpgradeRejections()
    {
        Assert.True(HttpBrainRelayClient.IsWebSocketUpgradeRejected(new WebSocketException(WebSocketError.NotAWebSocket)));
        Assert.True(HttpBrainRelayClient.IsWebSocketUpgradeRejected(new WebSocketException(WebSocketError.UnsupportedProtocol)));
        Assert.True(HttpBrainRelayClient.IsWebSocketUpgradeRejected(new WebSocketException(WebSocketError.UnsupportedVersion)));
        foreach (var status in new[] { HttpStatusCode.BadRequest, HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed, HttpStatusCode.UpgradeRequired, HttpStatusCode.NotImplemented })
        {
            var httpEx = new HttpRequestException($"HTTP {(int)status}", null, status);
            Assert.True(HttpBrainRelayClient.IsWebSocketUpgradeRejected(httpEx), $"Expected {status} to be classified as upgrade rejection.");
            Assert.True(HttpBrainRelayClient.IsWebSocketUpgradeRejected(new WebSocketException(WebSocketError.NotAWebSocket, httpEx)), $"Expected wrapped {status} to be classified as upgrade rejection.");
        }

        AssertNonRejectionNetworkAndStatusErrors();
    }

    private static void AssertNonRejectionNetworkAndStatusErrors()
    {
        Assert.False(HttpBrainRelayClient.IsWebSocketUpgradeRejected(new WebSocketException(WebSocketError.Faulted)));
        var networkErrors = new[]
        {
            new HttpRequestException("DNS failure", new SocketException((int)SocketError.HostNotFound)),
            new HttpRequestException("Connection refused", new SocketException((int)SocketError.ConnectionRefused)),
            new HttpRequestException("TLS handshake failed", new AuthenticationException("Untrusted cert")),
        };
        foreach (var networkEx in networkErrors)
        {
            Assert.False(HttpBrainRelayClient.IsWebSocketUpgradeRejected(networkEx));
            Assert.False(HttpBrainRelayClient.IsWebSocketUpgradeRejected(new WebSocketException(WebSocketError.Faulted, networkEx)));
            Assert.False(HttpBrainRelayClient.IsWebSocketUpgradeRejected(new WebSocketException(WebSocketError.NotAWebSocket, networkEx)));
        }

        foreach (var status in new[] { HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden, HttpStatusCode.TooManyRequests, HttpStatusCode.BadGateway, HttpStatusCode.ServiceUnavailable })
        {
            var httpEx = new HttpRequestException($"HTTP {(int)status}", null, status);
            Assert.False(HttpBrainRelayClient.IsWebSocketUpgradeRejected(httpEx), $"Expected {status} NOT to be classified as upgrade rejection.");
            Assert.False(HttpBrainRelayClient.IsWebSocketUpgradeRejected(new WebSocketException(WebSocketError.NotAWebSocket, httpEx)), $"Expected wrapped {status} NOT to be classified as upgrade rejection.");
        }
    }

    public static TheoryData<string> TransientAndAuthErrorKinds => new() { "dns", "tcp", "tls", "401", "403", "429", "502", "503" };

    [Theory]
    [MemberData(nameof(TransientAndAuthErrorKinds))]
    public async Task WebSocketTransientAndAuthErrorsBackOffWithoutHttpFallback(string errorKind)
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = BrainRelayStreamTestKit.NewClock();
        using var aliceKeys = BrainKeyPair.Generate();
        await using var aliceOS = RingZeroTestHarness.Create();
        var receiver = BrainRelayStreamTestKit.CreateReceiver(new BrainId("alice"), aliceKeys, aliceOS, clock);
        int httpPollCount = 0, wsAttempts = 0;
        TaskCompletionSource secondAttempt = new(TaskCreationOptions.RunContinuationsAsynchronously), thirdAttempt = new(TaskCreationOptions.RunContinuationsAsynchronously);

        using var http = CreateCountingHttpClient(() => Interlocked.Increment(ref httpPollCount));
        using var loopCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var client = new HttpBrainRelayClient(http, new Uri("https://relay.example"), timeProvider: clock, options: new BrainRelayClientOptions
        {
            InitialReconnectDelay = TimeSpan.FromSeconds(2),
            MaxReconnectDelay = TimeSpan.FromSeconds(16),
            JitterFactor = 0.0,
            WebSocketConnectAsync = (_, _, _) => { var a = Interlocked.Increment(ref wsAttempts); if (a == 2) { secondAttempt.TrySetResult(); } else if (a == 3) { thirdAttempt.TrySetResult(); } return Task.FromException<WebSocket>(CreateTransientError(errorKind)); },
        });

        var loopTask = client.RunStreamLoopAsync(receiver, loopCts.Token);
        await VerifyTwoBackoffStepsAsync(clock, secondAttempt, thirdAttempt, () => Volatile.Read(ref wsAttempts), () => Volatile.Read(ref httpPollCount), ct);
        await loopCts.CancelAsync();
        await loopTask;
    }

    private static async Task VerifyTwoBackoffStepsAsync(TestClock clock, TaskCompletionSource secondAttempt, TaskCompletionSource thirdAttempt, Func<int> attempts, Func<int> polls, CancellationToken ct)
    {
        await clock.AdvanceWhenScheduledAsync(expectedDue: TimeSpan.FromSeconds(2), advanceBy: TimeSpan.FromSeconds(1), ct: ct);
        Assert.Equal(1, attempts());
        Assert.Equal(0, polls());

        clock.Advance(TimeSpan.FromSeconds(1));
        await secondAttempt.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        Assert.Equal(2, attempts());

        await clock.AdvanceWhenScheduledAsync(expectedDue: TimeSpan.FromSeconds(4), advanceBy: TimeSpan.FromSeconds(3), ct: ct);
        Assert.Equal(2, attempts());

        clock.Advance(TimeSpan.FromSeconds(1));
        await thirdAttempt.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        Assert.Equal(0, polls());
    }

    internal static HttpClient CreateCountingHttpClient(Action onPoll) =>
        new(new StubHttpHandler((req, _) =>
        {
            if (req.RequestUri?.AbsolutePath == "/circle/v1/brains/next")
            {
                onPoll();
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
        }));

    private static Exception CreateTransientError(string errorKind) => errorKind switch
    {
        "dns" => new WebSocketException(WebSocketError.Faulted, new HttpRequestException("DNS failed", new SocketException((int)SocketError.HostNotFound))),
        "tcp" => new WebSocketException(WebSocketError.Faulted, new HttpRequestException("TCP refused", new SocketException((int)SocketError.ConnectionRefused))),
        "tls" => new WebSocketException(WebSocketError.Faulted, new HttpRequestException("TLS failed", new AuthenticationException("cert"))),
        "401" => new HttpRequestException("Unauthorized", null, HttpStatusCode.Unauthorized),
        "403" => new HttpRequestException("Forbidden", null, HttpStatusCode.Forbidden),
        "429" => new HttpRequestException("TooManyRequests", null, HttpStatusCode.TooManyRequests),
        "502" => new HttpRequestException("BadGateway", null, HttpStatusCode.BadGateway),
        "503" => new HttpRequestException("ServiceUnavailable", null, HttpStatusCode.ServiceUnavailable),
        _ => throw new ArgumentOutOfRangeException(nameof(errorKind)),
    };
}
