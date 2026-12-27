using IntoChat.Sdk.UI.Host.Views;
using IntoChat.Software.Calculator.Contracts;
using IntoChat.Software.Calculator.Internal;
using IntoChat.Telemetry;
using IntoChat.Testing;
using System.Diagnostics.Metrics;
using Microsoft.Extensions.DependencyInjection;
using Reqnroll;
using Xunit;

namespace IntoChat.Software.Calculator.Specs;

[Binding]
public sealed class CalculatorSteps : IAsyncDisposable
{
    private SoftwareTestHarness<CalculatorSoftware>? _harness;
    private CalculationEntry? _lastEntry;
    private string _lastScreenJson = string.Empty;
    private long _evalCount;
    private MeterListener? _meterListener;

    private ICalculator Calc => _harness!.Get<ICalculator>();

    [Given(@"""(.*)"" boots CalculatorSoftware with MaxTapeEntries (\d+) and SignificantDigits (\d+)")]
    public async Task GivenBootsCalculator(string user, int maxTape, int digits)
    {
        _harness = await SoftwareTestHarness<CalculatorSoftware>.StartAsync(
            SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: user,
            configureFakes: services => services.Configure<CalculatorOptions>(o =>
            {
                o.MaxTapeEntries = maxTape;
                o.SignificantDigits = digits;
            }));
    }

    [When(@"""(.*)"" evaluates ""(.*)""")]
    [Given(@"""(.*)"" evaluates ""(.*)""")]
    public async Task WhenEvaluates(string _, string expression)
        => _lastEntry = await Calc.EvaluateAsync(expression);

    [Then(@"the evaluation succeeds with formatted result ""(.*)""")]
    public void ThenSucceeds(string expected)
    {
        Assert.NotNull(_lastEntry);
        Assert.True(_lastEntry!.Succeeded, _lastEntry.Error);
        Assert.Equal(expected, _lastEntry.FormattedResult);
    }

    [Then(@"a ""calculator\.evaluated"" signal is emitted with result ""(.*)""")]
    public void ThenSignalEmitted(string expected)
        => Assert.Contains(_harness!.EmittedSignals<CalculationEvaluated>(), s => s.Entry.FormattedResult == expected);

    [Then(@"the evaluation fails with error containing ""(.*)""")]
    public void ThenFails(string fragment)
    {
        Assert.NotNull(_lastEntry);
        Assert.False(_lastEntry!.Succeeded);
        Assert.Contains(fragment, _lastEntry.Error ?? string.Empty, StringComparison.OrdinalIgnoreCase);
    }

    [Then(@"the calculator history tape still contains exactly (\d+) entry ""(.*) = (.*)""")]
    public async Task ThenTapeContainsSingle(int count, string expr, string result)
    {
        var tape = await Calc.GetHistoryAsync();
        Assert.Equal(count, tape.Length);
        Assert.Equal(expr, tape[0].Expression);
        Assert.Equal(result, tape[0].FormattedResult);
    }

    [When(@"the calculator grain is deactivated and reactivated")]
    public Task WhenDeactivatedAndReactivated() => _harness!.DeactivateGrainAsync<ICalculator>();

    [Then(@"the calculator history tape contains exactly:")]
    public async Task ThenTapeMatchesTable(Table table)
    {
        var tape = await Calc.GetHistoryAsync();
        Assert.Equal(table.RowCount, tape.Length);
        for (var i = 0; i < table.RowCount; i++)
        {
            Assert.Equal(table.Rows[i]["Expression"], tape[i].Expression);
            Assert.Equal(table.Rows[i]["Result"], tape[i].FormattedResult);
        }
    }

    [When(@"the owner evaluates ""(.*)"" on ""(.*)""")]
    public async Task WhenOwnerEvaluatesOnScreen(string expression, string screenAlias)
    {
        Assert.Equal("app.calculator", screenAlias);
        _evalCount = 0;
        _meterListener = new MeterListener
        {
            InstrumentPublished = (instrument, listener) =>
            {
                if (instrument.Meter.Name == IntoChatTelemetry.ServiceName && instrument.Name == "intochat.calculator.evaluations")
                {
                    listener.EnableMeasurementEvents(instrument);
                }
            },
        };
        _meterListener.SetMeasurementEventCallback<long>((instrument, measurement, _, _) =>
        {
            if (instrument.Name == "intochat.calculator.evaluations")
            {
                Interlocked.Add(ref _evalCount, measurement);
            }
        });
        _meterListener.Start();

        var screen = _harness!.Get<ICalculatorScreen>("default");
        await screen.Open();
        await screen.Request("calculator.ui.evaluate", System.Text.Json.JsonDocument.Parse($"{{\"expression\":\"{expression}\"}}").RootElement);
        var pub = await screen.Read();
        Assert.NotNull(pub);
        _lastScreenJson = pub!.View.GetRawText();
    }

    [Then(@"""(.*)"" displays ""(.*)"" in the 4x5 keypad view and tabular tape")]
    public void ThenCalculatorScreenDisplaysResult(string screenAlias, string expected)
    {
        Assert.Equal("app.calculator", screenAlias);
        Assert.Contains(expected, _lastScreenJson, StringComparison.Ordinal);
        Assert.Contains("HISTORY TAPE", _lastScreenJson, StringComparison.Ordinal);
        Assert.Contains("btn:key:=", _lastScreenJson, StringComparison.Ordinal);
        Assert.True(Interlocked.Read(ref _evalCount) >= 1, "Expected intochat.calculator.evaluations >= 1.");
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
