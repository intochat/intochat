using DigitalBrain.Testing;
using IntoChat.OS.Apps.Gallery;
using Xunit;

namespace IntoChat.OS.Tests.Integration.Apps;

// The UI Gallery on TestOS and on a silo: it opens on its first scenario, opens any page by its typed open command, and its one
// top-level button (the live chart's Append point) sends a typed command the Gallery handles.
public sealed class GalleryAppContractFacts(FlagshipAppsRuntimeFixture fixture)
    : AppConcurrencyAndIsolationContract<GalleryApp, FlagshipAppsRuntimeFixture>(fixture)
{
    [Fact]
    public async Task Gallery_OpensPagesAndDispatchesAppendPointButton_ViaAppSession()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var app = await Open(NeuronRuntimeKind.TestOS, ct: ct);

        app.ShouldDisplayText("Message").ShouldDisplayText("Published Neuron Signals");
        var gen0 = app.CurrentView.Generation;

        await app.Send(new GalleryOpen("jsonTree"), ct);
        app.ShouldDisplayText("jsonTree").ShouldDisplayText("Account state");
        Assert.True(app.CurrentView.Generation > gen0);

        await app.Send(new GalleryOpen(GalleryPages.LiveChart), ct);
        await app.Click("append", ct);
        await app.WaitForIdleAsync(ct);
        await app.Refresh(ct);
        app.ShouldDisplayText("control.chartChanged");
    }
}
