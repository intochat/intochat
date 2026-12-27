using System.Diagnostics.Metrics;
using System.Text.Json;
using IntoChat.Sdk.Connectors.Http;
using IntoChat.Sdk.Storage.Cas;
using IntoChat.Sdk.UI.UIWirePrimitives;
using IntoChat.Software.Browser.Contracts;
using IntoChat.Telemetry;
using IntoChat.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Reqnroll;
using Xunit;

namespace IntoChat.Software.Browser.Specs;

[Binding]
public sealed class BrowserSteps : IAsyncDisposable
{
    private SoftwareTestHarness<BrowserSoftware>? _harness;
    private Exception? _lastSearchException;
    private Exception? _lastReaderException;
    private SkyDiveState? _lastSkyDiveState;
    private string _lastScreenJson = string.Empty;
    private long _tabsOpenedCount;
    private MeterListener? _meterListener;

    [Given(@"""(.*)"" boots BrowserSoftware with all external search providers failing")]
    public async Task GivenBootsBrowser(string user)
    {
        _harness = await SoftwareTestHarness<BrowserSoftware>.StartAsync(
            SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: user,
            configureFakes: services =>
            {
                services.Replace(ServiceDescriptor.Singleton<IFastCdcInformationStore>(new InMemoryFastCdcInformationStore()));
            });
    }

    [When(@"""(.*)"" searches ""(.*)""")]
    public async Task WhenSearches(string _, string query)
    {
        _lastSearchException = null;
        try
        {
            await _harness!.Get<IWebSearch>().SearchAsync(query);
        }
        catch (WebSearchUnavailableException ex)
        {
            _lastSearchException = ex;
        }
    }

    [Then(@"WebSearch throws WebSearchUnavailableException and never returns an ""(.*)"" URL")]
    public void ThenWebSearchThrowsUnavailable(string forbiddenHost)
    {
        Assert.IsType<WebSearchUnavailableException>(_lastSearchException);
        Assert.DoesNotContain(forbiddenHost, _lastSearchException!.Message, StringComparison.OrdinalIgnoreCase);
    }

    [When(@"""(.*)"" calls WebReader\.Read on ""(.*)""")]
    public async Task WhenCallsWebReader(string _, string url)
    {
        _lastReaderException = null;
        try
        {
            await _harness!.Get<IWebReader>().ReadAsync(url);
        }
        catch (HostNotAllowedException ex)
        {
            _lastReaderException = ex;
        }
    }

    [Then(@"EgressPolicy blocks the request as a forbidden SSRF target")]
    public void ThenEgressPolicyBlocksSsrf()
        => Assert.IsType<HostNotAllowedException>(_lastReaderException);

    [When(@"""(.*)"" navigates SkyDiveSession to ""(.*)"" and proposes ""(.*)"" on ""(.*)""")]
    public async Task WhenNavigatesAndProposes(string _, string url, string actionKind, string target)
    {
        var session = _harness!.Get<ISkyDiveSession>();
        await session.NavigateAsync(url);
        _lastSkyDiveState = await session.ProposeActionAsync(actionKind, target, "Checkout confirmation");
    }

    [When(@"SkyDiveSession deactivates and reactivates")]
    public Task WhenSkyDiveDeactivates()
        => _harness!.DeactivateGrainAsync<ISkyDiveSession>();

    [Then(@"the pending proposal remains paused until owner calls ApproveProposalAsync")]
    public async Task ThenPendingProposalRemainsPaused()
    {
        var session = _harness!.Get<ISkyDiveSession>();
        var state = await session.ReadStateAsync();
        Assert.True(state.IsPaused);
        Assert.NotNull(state.PendingProposal);
        Assert.False(state.PendingProposal!.Approved);
        _lastSkyDiveState = state;
    }

    [When(@"owner triggers BargeInAsync")]
    public async Task WhenOwnerTriggersBargeIn()
    {
        var session = _harness!.Get<ISkyDiveSession>();
        _lastSkyDiveState = await session.BargeInAsync();
    }

    [Then(@"BargeInActive becomes true and MoveCursor is ignored")]
    public async Task ThenBargeInActiveAndMoveCursorIgnored()
    {
        Assert.NotNull(_lastSkyDiveState);
        Assert.True(_lastSkyDiveState!.BargeInActive);
        var session = _harness!.Get<ISkyDiveSession>();
        var afterMove = await session.MoveCursorAsync(250, 400);
        Assert.Equal(0, afterMove.CursorX);
        Assert.Equal(0, afterMove.CursorY);
    }

    [When(@"""(.*)"" opens ""(.*)"", adds a tab, and enables Split View")]
    public async Task WhenOpensBrowserAddsTabAndSplits(string _, string screenAlias)
    {
        Assert.Equal("app.browser", screenAlias);
        _tabsOpenedCount = 0;
        _meterListener = new MeterListener
        {
            InstrumentPublished = (instrument, listener) =>
            {
                if (instrument.Meter.Name == IntoChatTelemetry.ServiceName && instrument.Name == "intochat.browser.tabs_opened")
                {
                    listener.EnableMeasurementEvents(instrument);
                }
            },
        };
        _meterListener.SetMeasurementEventCallback<long>((instrument, measurement, _, _) =>
        {
            if (instrument.Name == "intochat.browser.tabs_opened") { Interlocked.Add(ref _tabsOpenedCount, measurement); }
        });
        _meterListener.Start();

        var screen = _harness!.Get<IBrowserScreen>("default");
        await screen.Open();
        await screen.Dispatch(new Command(".", "browser.ui.open-tab", JsonDocument.Parse("{\"url\":\"https://intochat.ai/release\"}").RootElement));
        await screen.Dispatch(new Command(".", "browser.ui.set-layout", JsonDocument.Parse("{\"value\":\"split\"}").RootElement));
        await screen.Dispatch(new Command(".", "browser.ui.companion-summarize"));
        var view = await screen.Read();
        Assert.NotNull(view);
        _lastScreenJson = view!.View.GetRawText();
    }

    [Then(@"BrowserScreen renders both primary and split viewports and records browser tabs telemetry")]
    public void ThenBrowserRendersSplitAndTelemetry()
    {
        Assert.Contains("viewport:browser-primary", _lastScreenJson, StringComparison.Ordinal);
        Assert.Contains("viewport:browser-secondary", _lastScreenJson, StringComparison.Ordinal);
        Assert.Contains("Grounded summary", _lastScreenJson, StringComparison.Ordinal);
        Assert.True(Interlocked.Read(ref _tabsOpenedCount) >= 1, "Expected intochat.browser.tabs_opened >= 1.");
        _meterListener?.Dispose();
        _meterListener = null;
    }

    public async ValueTask DisposeAsync()
    {
        if (_harness is not null)
        {
            await _harness.DisposeAsync();
        }
    }
}
