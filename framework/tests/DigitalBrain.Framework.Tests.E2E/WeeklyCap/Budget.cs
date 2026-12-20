using DigitalBrain.Neurons;
using DigitalBrain.UI;

namespace DigitalBrain.Framework.Tests.E2E.WeeklyCap;

public sealed record WeekSpend(DateOnly Week = default, decimal Spent = 0)
{
    public WeekSpend() : this(default, 0) { }
}

[Neuron("week"), Reacts(typeof(Payments), typeof(Charging)), Reacts(typeof(Payments), typeof(WeekRolled))]
public sealed class BudgetNeuron : Screen<WeekSpend>
{
    [On]
    public Task WeeklyCap(Charging s) => Show(State with { Spent = State.Spent + s.Amount });

    [On]
    public Task NewWeek(WeekRolled s) => Show(new WeekSpend(s.Week));

    protected override View Render(WeekSpend t) =>
        new("This week", new Column([new StatCardNode("spent", "Spent", $"{t.Spent} of 300")]));
}
