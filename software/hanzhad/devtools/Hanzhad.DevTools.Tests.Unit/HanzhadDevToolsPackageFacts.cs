using Hanzhad.DevTools.Contracts;

namespace Hanzhad.DevTools.Tests.Unit;

public sealed class HanzhadDevToolsPackageFacts
{
    [Fact]
    public void DevToolsContractMarkerMatchesOwner()
    {
        Assert.Equal("hanzhad", DevToolsContractMarker.SoftwareOwner);
    }
}
