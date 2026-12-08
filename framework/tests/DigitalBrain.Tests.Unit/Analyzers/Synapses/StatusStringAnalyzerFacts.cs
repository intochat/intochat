using DigitalBrain.Analyzers.Synapses;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Testing;

namespace DigitalBrain.Analyzers.Tests.Unit.Synapses;

public sealed class StatusStringAnalyzerFacts
{
    private const string Prelude = """
        using System.Threading.Tasks;
        using DigitalBrain;
        using DigitalBrain.Rules;
        [Signal("test.charging")] public sealed record Charging(decimal Amount) : Signal;
        public enum Phase { Open, Closed }
        """;

    private const string React = "[Synapse(typeof(Charging), \"week\")] public static WeekSpend React(Charging s, WeekSpend w) => w;";

    private static string Source(string state, string method) => Prelude + "\n" + state + "\npublic static class Reactions\n{\n    " + method + "\n}\n";

    [Fact]
    public async Task StatusStringAnalyzerReportsStatusMembersAndIgnoresGatesAndViews()
    {
        foreach (var (state, member) in new[]
        {
            ("[State(\"week\")] public sealed record WeekSpend(decimal Spent = 0, string {|#0:Status|} = \"\");", "Status"),
            ("[State(\"week\")] public sealed record WeekSpend(decimal Spent = 0) { public bool {|#0:Failed|} { get; init; } }", "Failed"),
            ("[State(\"week\")] public sealed record WeekSpend(decimal Spent = 0) { public Phase {|#0:ValidationStatus|} { get; init; } }", "ValidationStatus"),
            ("[State(\"week\")] public sealed record WeekSpend(decimal Spent = 0, string {|#0:LastError|} = \"\");", "LastError"),
        })
        {
            await A_status_like_member_on_a_returned_state_is_reported(state, member);
        }
        await A_reaction_returning_Reaction_of_state_is_reported();
        await A_state_is_reported_once_however_many_reactions_return_it();
        foreach (var clean in new[]
        {
            "[State(\"week\")] public sealed record WeekSpend(decimal Spent = 0, string Note = \"\", Phase Stage = default, int Validated = 0);",
            "[State(\"week\")] public sealed record WeekSpend(decimal Spent = 0) { private bool failed; internal string Error { get; init; } = \"\"; }",
        })
        {
            await Verify<StatusStringAnalyzer>.Diagnostics(Source(clean, React));
        }
        await A_gate_is_ignored();
        await A_view_is_ignored();
    }

    private static Task A_status_like_member_on_a_returned_state_is_reported(string state, string member)
    {
        var test = Verify<StatusStringAnalyzer>.Create(Source(state, React));
        test.ExpectedDiagnostics.Add(Expected(member));
        return test.RunAsync(TestContext.Current.CancellationToken);
    }

    private static Task A_reaction_returning_Reaction_of_state_is_reported()
    {
        var test = Verify<StatusStringAnalyzer>.Create(Source(
            "[State(\"week\")] public sealed record WeekSpend(decimal Spent = 0, bool {|#0:Rejected|} = false);",
            "[Synapse(typeof(Charging), \"week\")] public static Task<Reaction<WeekSpend>> React(Charging s, WeekSpend w) => default!;"));
        test.ExpectedDiagnostics.Add(Expected("Rejected"));
        return test.RunAsync(TestContext.Current.CancellationToken);
    }

    private static Task A_state_is_reported_once_however_many_reactions_return_it()
    {
        var test = Verify<StatusStringAnalyzer>.Create(Source(
            "[State(\"week\")] public sealed record WeekSpend(string {|#0:Status|} = \"\", bool Failed = false);",
            "[Synapse(typeof(Charging), \"week\")] public static WeekSpend A(Charging s, WeekSpend w) => w;\n    [Synapse(typeof(Charging), \"week\")] public static WeekSpend B(Charging s, WeekSpend w) => w;"));
        test.ExpectedDiagnostics.Add(Expected("Status"));
        return test.RunAsync(TestContext.Current.CancellationToken);
    }

    private static Task A_gate_is_ignored() => Verify<StatusStringAnalyzer>.Diagnostics(Source(
        "[State(\"week\")] public sealed record WeekSpend(decimal Spent = 0, string Status = \"\");",
        "[Synapse(typeof(Charging), \"week\")] public static Check Gate(Charging s, WeekSpend w) => default!;"));

    private static Task A_view_is_ignored() => Verify<StatusStringAnalyzer>.Diagnostics(Source(
        "[State(\"week\")] public sealed record WeekSpend(decimal Spent = 0, string Status = \"\");",
        "[Synapse(\"week\")] public static string Show(WeekSpend w) => string.Empty;"));

    private static DiagnosticResult Expected(string member) =>
        new DiagnosticResult("DB0043", DiagnosticSeverity.Warning).WithLocation(0).WithArguments("WeekSpend", member);
}
