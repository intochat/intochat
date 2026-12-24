using IntoChat.Marketplace;
using IntoChat.Software;
using IntoChat.Testing;
using IntoChat.UI.Host;
using Xunit;

namespace IntoChat.ShellApps.Tests.Unit;

public sealed class ShellAppsSoftwareUnitFacts
{
    [Fact]
    public async Task MarketplaceAndUiHostBootInMemoryHarnessAndExposeDescriptors()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var marketplaceHarness = await SoftwareTestHarness<MarketplacePackage>.StartAsync(
            SoftwareRuntimeMode.InMemory,
            defaultBrain: "alice",
            ct: ct);

        Assert.Equal(SoftwareRuntimeMode.InMemory, marketplaceHarness.Mode);
        Assert.Equal(new SoftwareId("intochat", "marketplace"), MarketplacePackage.Descriptor.Id);

        await using var uiHarness = await SoftwareTestHarness<UiHostPackage>.StartAsync(
            SoftwareRuntimeMode.InMemory,
            defaultBrain: "alice",
            ct: ct);

        Assert.Equal(SoftwareRuntimeMode.InMemory, uiHarness.Mode);
        Assert.Equal(new SoftwareId("intochat", "ui"), UiHostPackage.Descriptor.Id);
    }
}
