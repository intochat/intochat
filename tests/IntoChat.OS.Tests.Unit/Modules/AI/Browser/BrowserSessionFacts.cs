using IntoChat.OS.Modules.AI.Browser.Infrastructure;
using Xunit;

namespace IntoChat.OS.Tests.Unit.Modules.AI.Browser;

public sealed class BrowserSessionFacts
{
    [Fact]
    public async Task Registry_CreatesRetrievesAndClosesSessionsCleanly()
    {
        await using var registry = new BrowserSessionRegistry();
        var session = registry.CreateSession("s-1");

        Assert.Equal("s-1", session.SessionId);
        Assert.True(registry.TryGet("s-1", out var fetched));
        Assert.Same(session, fetched);

        var bad = await session.OpenAsync("javascript:alert(1)", TestContext.Current.CancellationToken);
        Assert.False(bad.Succeeded);

        Assert.True(await registry.CloseAsync("s-1"));
        Assert.False(registry.TryGet("s-1", out _));
    }
}
