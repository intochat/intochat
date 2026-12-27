using System.Diagnostics.Metrics;
using IntoChat.Neurons;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Theme;
using IntoChat.Sdk.UI.Controls;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Software;
using IntoChat.Telemetry;
using IntoChat.Testing;
using Orleans;
using Orleans.Runtime;
using Reqnroll;
using Xunit;

namespace IntoChat.Software.UI.Specs;

[Binding]
public sealed class SdkUiV5Steps : IAsyncDisposable
{
    private View? _candidateView;
    private Exception? _validationError;
    private long _renderCount;
    private long _actionCount;
    private SoftwareTestHarness<TelemetryProbeSoftware>? _harness;

    [Given("a Screen renders a Button whose label contains a Unicode emoji {string}")]
    public void GivenAScreenRendersAButtonWithEmoji(string emoji)
    {
        _candidateView = new View("Probe", new Button("btn:mic", $"{emoji} Mute", Command: new Command(".", "probe.ping")));
    }

    [Given("a Screen renders a Button labeled {string}")]
    public void GivenAScreenRendersAButtonLabeled(string label)
    {
        _candidateView = new View("Probe", new Button("btn:ok", label, Command: new Command(".", "probe.ping")));
    }

    [When("ScreenViewCodec validates the rendered View")]
    public void WhenScreenViewCodecValidatesTheRenderedView()
    {
        _validationError = null;
        try
        {
            _ = IntoChat.Sdk.UI.ViewValidation.Serialize(_candidateView!);
        }
        catch (ArgumentException ex)
        {
            _validationError = ex;
        }
    }

    [Then("validation fails with a clear error requiring a Lucide vector icon name instead of emoji")]
    public void ThenValidationFailsWithLucideMessage()
    {
        Assert.NotNull(_validationError);
        Assert.Contains("Lucide", _validationError!.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Then("validation succeeds without error")]
    public void ThenValidationSucceedsWithoutError()
    {
        Assert.Null(_validationError);
    }

    [Given("a test Screen is activated and receives a signal in {string} mode")]
    public async Task GivenATestScreenIsActivatedAndReceivesASignal(string modeName)
    {
        var mode = Enum.Parse<SoftwareRuntimeMode>(modeName, ignoreCase: true);
        _renderCount = 0;
        _actionCount = 0;

        using var listener = new MeterListener();
        listener.InstrumentPublished = static (instrument, meterListener) =>
        {
            if (instrument.Meter.Name == IntoChatTelemetry.ServiceName)
            {
                meterListener.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((instrument, measurement, _, _) =>
        {
            if (instrument.Name == "intochat.screen.renders")
            {
                Interlocked.Add(ref _renderCount, measurement);
            }
            else if (instrument.Name == "intochat.screen.actions")
            {
                Interlocked.Add(ref _actionCount, measurement);
            }
        });
        listener.Start();

        _harness = await SoftwareTestHarness<TelemetryProbeSoftware>.StartAsync(mode, defaultBrain: "alice");
        var screenId = new NeuronId(new BrainId("alice"), "app.telemetry-probe", "main");
        IScreen screen;
        if (mode == SoftwareRuntimeMode.InMemory)
        {
            var local = new TelemetryProbeScreen(new InMemoryNeuronState<TelemetryProbeState>());
            local.AttachTestContext(screenId, _harness.Services);
            await local.OnActivateAsync(CancellationToken.None);
            screen = local;
        }
        else
        {
            screen = _harness.Get<IScreen>(screenId);
        }

        var initial = await screen.Open();
        Assert.NotNull(initial);

        await screen.Dispatch(new Command(".", "probe.increment"));
        var updated = await screen.Read();
        Assert.NotNull(updated);
        Assert.Contains("Count: 1", updated!.View.GetRawText(), StringComparison.Ordinal);
    }

    [Then("{string} and {string} counters increment by at least 1")]
    public void ThenTelemetryCountersIncrementByAtLeast1(string rendersCounter, string actionsCounter)
    {
        Assert.Equal("intochat.screen.renders", rendersCounter);
        Assert.Equal("intochat.screen.actions", actionsCounter);
        Assert.True(Volatile.Read(ref _renderCount) >= 1, $"Expected renders >= 1, got {_renderCount}");
        Assert.True(Volatile.Read(ref _actionCount) >= 1, $"Expected actions >= 1, got {_actionCount}");
    }

    public async ValueTask DisposeAsync()
    {
        if (_harness is not null)
        {
            await _harness.DisposeAsync();
            _harness = null;
        }
    }
}

public sealed class TelemetryProbeSoftware : ISoftware
{
    public static SoftwareId PackageId { get; } = new("intochat", "telemetry-probe");

    public static SoftwareDescriptor Descriptor { get; } = new(PackageId, "1.0.0")
    {
        Title = "Telemetry Probe",
        Description = "Slice 01 telemetry probe.",
    };
}

[Signal("probe.increment")]
public sealed record TelemetryProbeIncrement : Signal;

[GenerateSerializer, Alias("test.telemetry-probe-state")]
public sealed class TelemetryProbeState
{
    [Id(0)] public int Count { get; set; }
}

[GrainType("app.telemetry-probe")]
[Screen("app.telemetry-probe", Title = "Telemetry Probe", Icon = "activity", Category = "System")]
public sealed class TelemetryProbeScreen(
    [PersistentState("telemetry-probe", "brain-state")] IPersistentState<TelemetryProbeState> state)
    : Screen<TelemetryProbeState>(state)
{
    [On]
    public Task OnIncrement(TelemetryProbeIncrement _)
        => Show(new TelemetryProbeState { Count = State.Count + 1 });

    protected override View Render(TelemetryProbeState s)
        => new("Telemetry Probe", Layout.VStack(Space.Sm,
            new Text($"Count: {s.Count}"),
            new Button("btn:inc", "Increment").Sends(new TelemetryProbeIncrement())));
}
