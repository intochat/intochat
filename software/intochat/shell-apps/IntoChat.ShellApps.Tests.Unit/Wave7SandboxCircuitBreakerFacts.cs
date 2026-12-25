using IntoChat.Sandbox;
using IntoChat.Sandbox.Wire;
using Xunit;

namespace IntoChat.ShellApps.Tests.Unit;

public sealed class Wave7SandboxCircuitBreakerFacts
{
    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 2)]
    [InlineData(15, 16)]
    public void TryAdvanceHop_AllowsHopsBelowMaxHopCount(int currentHop, int expectedNextHop)
    {
        var allowed = SandboxHopPolicy.TryAdvanceHop(currentHop, out var nextHop, out var error);

        Assert.True(allowed);
        Assert.Equal(expectedNextHop, nextHop);
        Assert.Null(error);
    }

    [Theory]
    [InlineData(SandboxHopPolicy.MaxHopCount)]
    [InlineData(17)]
    [InlineData(int.MaxValue)]
    public void TryAdvanceHop_TripsFailClosedAtOrAboveMaxHopCount(int currentHop)
    {
        var allowed = SandboxHopPolicy.TryAdvanceHop(currentHop, out var nextHop, out var error);

        Assert.False(allowed);
        Assert.Equal(currentHop, nextHop);
        Assert.NotNull(error);
        Assert.Contains("circuit breaker", error, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    public void TryAdvanceHop_TripsFailClosedForNegativeHopCount(int currentHop)
    {
        var allowed = SandboxHopPolicy.TryAdvanceHop(currentHop, out var nextHop, out var error);

        Assert.False(allowed);
        Assert.Equal(currentHop, nextHop);
        Assert.NotNull(error);
        Assert.Contains("non-negative", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void WireRequests_DefaultAndPreserveExplicitHopCount()
    {
        var defaultDispatch = new DispatchAppRequest("brain-1", "app-1", "signal");
        var explicitDispatch = new DispatchAppRequest("brain-1", "app-1", "signal", HopCount: 7);
        var defaultSignal = new SandboxSignalRequest("ping", "{}");
        var explicitSignal = new SandboxSignalRequest("ping", "{}", HopCount: 12);

        Assert.Equal(0, defaultDispatch.HopCount);
        Assert.Equal(7, explicitDispatch.HopCount);
        Assert.Equal(0, defaultSignal.HopCount);
        Assert.Equal(12, explicitSignal.HopCount);
    }
}
