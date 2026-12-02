namespace DigitalBrain.Framework.Tests.E2E.GeneratedSource;

internal static class WeeklyCapSource
{
    internal const string Key = "Me.GeneratedBudget";

    internal const string Week = "gs.week";

    internal const string Budget = """
        namespace Me.GeneratedBudget;

        using DigitalBrain.Modules;
        using DigitalBrain.UI;

        [Signal("gs.charging")]
        public sealed record Charging(decimal Amount) : Signal;

        [Signal("gs.week-rolled")]
        public sealed record WeekRolled(DateOnly Week) : Signal;

        [Signal("gs.report-ready")]
        public sealed record ReportReady(DateOnly Week, decimal Spent) : Signal;

        [State("gs.week")]
        public sealed record WeekSpend(DateOnly Week = default, decimal Spent = 0)
        {
            public WeekSpend() : this(default, 0) { }
        }

        public static class Budget
        {
            [Synapse(typeof(Charging), "gs.week")]
            public static WeekSpend WeeklyCap(Charging s, WeekSpend t) =>
                t with { Spent = t.Spent + s.Amount };

            [Synapse(typeof(WeekRolled), "gs.week")]
            public static Reaction<WeekSpend> NewWeek(WeekRolled s, WeekSpend t) =>
                Reaction<WeekSpend>.Of(new WeekSpend(s.Week, 0), new ReportReady(t.Week, t.Spent));

            [Synapse("gs.week")]
            public static View Show(WeekSpend t) =>
                new("This week", new Column([new StatCardNode("spent", "Spent", $"{t.Spent} of 300")]));
        }
        """;

    internal static readonly string Cap200 = Budget.Replace("Spent = t.Spent + s.Amount", "Spent = t.Spent + s.Amount * 2", StringComparison.Ordinal);

    internal static readonly string WithDailySchedule = Budget.Replace(
        "[Synapse(\"gs.week\")]",
        "[Synapse(typeof(DigitalBrain.Time.Tick), \"gs.week\", Every = \"07:00\")]\n    public static WeekSpend MorningCheck(DigitalBrain.Time.Tick t, WeekSpend w) => w;\n\n    [Synapse(\"gs.week\")]",
        StringComparison.Ordinal);
}
