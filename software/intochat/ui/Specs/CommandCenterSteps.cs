using System.Diagnostics.Metrics;
using System.Text.Json;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Host.Views;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.UIWirePrimitives;
using IntoChat.Software.UI.Internal.Shell;
using IntoChat.Telemetry;
using IntoChat.Testing;
using Reqnroll;
using Xunit;

namespace IntoChat.Software.UI.Specs;

[Binding]
public sealed class CommandCenterSteps : IAsyncDisposable
{
    private SoftwareTestHarness<UiHostPackage>? _harness;
    private IScreen? _screen;
    private MeterListener? _listener;
    private long _queryCount;
    private string _lastViewJson = string.Empty;

    [Given("the owner opens Command Center in {string} mode")]
    public async Task GivenTheOwnerOpensCommandCenter(string modeName)
    {
        var mode = Enum.Parse<SoftwareRuntimeMode>(modeName, ignoreCase: true);
        _queryCount = 0;

        _listener = new MeterListener
        {
            InstrumentPublished = static (instrument, meterListener) =>
            {
                if (instrument.Meter.Name == IntoChatTelemetry.ServiceName)
                {
                    meterListener.EnableMeasurementEvents(instrument);
                }
            },
        };
        _listener.SetMeasurementEventCallback<long>((instrument, measurement, _, _) =>
        {
            if (instrument.Name == "intochat.ui.command_center.queries")
            {
                Interlocked.Add(ref _queryCount, measurement);
            }
        });
        _listener.Start();

        _harness = await SoftwareTestHarness<UiHostPackage>.StartAsync(mode, defaultBrain: "alice");
        var screenId = new NeuronId(new BrainId("alice"), "app.console", "main");
        if (mode == SoftwareRuntimeMode.InMemory)
        {
            var local = new CommandCenterScreen(new InMemoryNeuronState<CommandCenterState>());
            local.AttachTestContext(screenId, _harness.Services);
            await local.OnActivateAsync(CancellationToken.None);
            _screen = local;
        }
        else
        {
            _screen = _harness.Get<IScreen>(screenId);
        }

        var pub = await _screen.Open();
        Assert.NotNull(pub);
        _lastViewJson = pub!.View.GetRawText();
    }

    [When("the owner searches Command Center for {string}")]
    public async Task WhenTheOwnerSearchesCommandCenterFor(string query)
    {
        Assert.NotNull(_screen);
        using var payloadDoc = JsonDocument.Parse($"{{\"value\":\"{JsonEncodedText.Encode(query)}\"}}");
        await _screen!.Dispatch(new Command(".", "console.search", payloadDoc.RootElement.Clone()));
        var pub = await _screen.Read();
        Assert.NotNull(pub);
        _lastViewJson = pub!.View.GetRawText();
    }

    [When("the owner toggles {string} in Command Center")]
    public async Task WhenTheOwnerTogglesInCommandCenter(string controlKey)
    {
        Assert.NotNull(_screen);
        Assert.Contains(controlKey, _lastViewJson, StringComparison.Ordinal);
        await _screen!.Dispatch(new Command(".", "console.toggle-dark"));
        var pub = await _screen.Read();
        Assert.NotNull(pub);
        _lastViewJson = pub!.View.GetRawText();
    }

    [Then("the Command Center renders {string}, {string}, {string}, and {string} with brand assets and zero emojis")]
    public void ThenTheCommandCenterRendersSuggestions(string k1, string k2, string k3, string k4)
    {
        Assert.Contains(k1, _lastViewJson, StringComparison.Ordinal);
        Assert.Contains(k2, _lastViewJson, StringComparison.Ordinal);
        Assert.Contains(k3, _lastViewJson, StringComparison.Ordinal);
        Assert.Contains(k4, _lastViewJson, StringComparison.Ordinal);
        Assert.Contains("assets/icons/apps/profile.png", _lastViewJson, StringComparison.Ordinal);
        Assert.Contains("assets/brands/artcraft/gridcraft.png", _lastViewJson, StringComparison.Ordinal);
        Assert.False(ViewValidation.TryFindEmojiTofu(_lastViewJson, out _));
    }

    [Then("the Command Center renders {string} and {string} and {string}")]
    public void ThenTheCommandCenterRendersFiltered(string k1, string k2, string k3)
    {
        Assert.Contains(k1, _lastViewJson, StringComparison.Ordinal);
        Assert.Contains(k2, _lastViewJson, StringComparison.Ordinal);
        Assert.Contains(k3, _lastViewJson, StringComparison.Ordinal);
    }

    [Then("Command Center telemetry counter {string} is at least 1")]
    public void ThenCommandCenterTelemetryCounterIsAtLeast1(string counterName)
    {
        Assert.Equal("intochat.ui.command_center.queries", counterName);
        Assert.True(Volatile.Read(ref _queryCount) >= 1, $"Expected {counterName} >= 1, got {_queryCount}");
    }

    [Then("the Command Center renders {string} titled {string} without hardcoded Ino")]
    public void ThenTheCommandCenterRendersAskAssistant(string key, string expectedTitle)
    {
        Assert.Contains(key, _lastViewJson, StringComparison.Ordinal);
        using var doc = JsonDocument.Parse(_lastViewJson);
        var node = ViewValidation.Find(doc.RootElement, key);
        Assert.NotNull(node);
        var actualTitle = node.Value.GetProperty("title").GetString();
        var unescapedExpected = expectedTitle.Replace("\\\"", "\"", StringComparison.Ordinal);
        Assert.Equal(unescapedExpected, actualTitle);
        Assert.DoesNotContain("Ask Ino", _lastViewJson, StringComparison.OrdinalIgnoreCase);
        Assert.False(ViewValidation.TryFindEmojiTofu(_lastViewJson, out _));
    }

    public async ValueTask DisposeAsync()
    {
        _listener?.Dispose();
        _listener = null;
        if (_harness is not null)
        {
            await _harness.DisposeAsync();
            _harness = null;
        }
    }
}
