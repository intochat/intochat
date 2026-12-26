using IntoChat.Software.Calculator.Contracts;
using IntoChat.Testing;
using Microsoft.Extensions.DependencyInjection;
using Reqnroll;
using Xunit;

namespace IntoChat.Software.Calculator.Specs;

[Binding]
public sealed class CalculatorSteps : IAsyncDisposable
{
    private SoftwareTestHarness<CalculatorSoftware>? _harness;
    private CalculationEntry? _lastEntry;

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

    public async ValueTask DisposeAsync()
    {
        if (_harness is not null)
        {
            await _harness.DisposeAsync();
        }
    }
}
