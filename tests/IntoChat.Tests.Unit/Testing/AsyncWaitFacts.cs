using System.Diagnostics;
using IntoChat.Testing;

namespace IntoChat.Tests.Unit.Testing;

public sealed class AsyncWaitFacts
{
    [Fact]
    public async Task EventuallyAsync_AsyncPredicate_HonorsPollInterval_AndIncludesDiagnosticsOnTimeout()
    {
        var ct = TestContext.Current.CancellationToken;
        var calls = 0;

        var ex = await Assert.ThrowsAsync<TimeoutException>(async () =>
            await AsyncWait.EventuallyAsync(
                () =>
                {
                    calls++;
                    return Task.FromResult(false);
                },
                timeout: TimeSpan.FromMilliseconds(220),
                pollInterval: TimeSpan.FromMilliseconds(90),
                message: "Custom eventually failure message",
                description: "expected-async-state",
                ct: ct));

        // With 220ms timeout and 90ms poll interval, we should poll ~2-4 times (far fewer than 220/25 = ~9).
        Assert.InRange(calls, 1, 5);
        Assert.Contains("Custom eventually failure message", ex.Message, StringComparison.Ordinal);
        Assert.Contains("expected-async-state", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EventuallyAsync_SyncPredicate_HonorsPollInterval_AndIncludesDiagnosticsOnTimeout()
    {
        var ct = TestContext.Current.CancellationToken;
        var calls = 0;

        var ex = await Assert.ThrowsAsync<TimeoutException>(async () =>
            await AsyncWait.EventuallyAsync(
                () =>
                {
                    calls++;
                    return false;
                },
                timeout: TimeSpan.FromMilliseconds(220),
                pollInterval: TimeSpan.FromMilliseconds(90),
                message: "Sync eventually failure message",
                description: "expected-sync-state",
                ct: ct));

        Assert.InRange(calls, 1, 5);
        Assert.Contains("Sync eventually failure message", ex.Message, StringComparison.Ordinal);
        Assert.Contains("expected-sync-state", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ForValueAsync_HonorsPollInterval_AndIncludesMessageAndDescriptionOnTimeout()
    {
        var ct = TestContext.Current.CancellationToken;
        var calls = 0;
        var sw = Stopwatch.StartNew();

        var ex = await Assert.ThrowsAsync<TimeoutException>(async () =>
            await AsyncWait.ForValueAsync<string?>(
                () =>
                {
                    calls++;
                    return Task.FromResult<string?>(null);
                },
                predicate: static v => v is not null,
                timeout: TimeSpan.FromMilliseconds(220),
                pollInterval: TimeSpan.FromMilliseconds(90),
                message: "Custom value failure message",
                description: "expected-value-description",
                ct: ct));

        sw.Stop();
        Assert.InRange(calls, 1, 5);
        Assert.True(sw.Elapsed >= TimeSpan.FromMilliseconds(180), $"Expected elapsed >= 180ms, got {sw.Elapsed}.");
        Assert.Contains("Custom value failure message", ex.Message, StringComparison.Ordinal);
        Assert.Contains("expected-value-description", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ForValueAsync_ReturnsValueOnceAvailable()
    {
        var ct = TestContext.Current.CancellationToken;
        var attempts = 0;

        var value = await AsyncWait.ForValueAsync<string?>(
            () => Task.FromResult(++attempts >= 3 ? "ready" : null),
            predicate: static v => v == "ready",
            timeout: TimeSpan.FromSeconds(2),
            pollInterval: TimeSpan.FromMilliseconds(15),
            message: "Should have become ready",
            description: "ready-value",
            ct: ct);

        Assert.Equal("ready", value);
        Assert.Equal(3, attempts);
    }
}
