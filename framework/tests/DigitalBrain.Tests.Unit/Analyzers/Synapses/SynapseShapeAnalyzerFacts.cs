using DigitalBrain.Analyzers.Synapses;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Testing;

namespace DigitalBrain.Analyzers.Tests.Unit.Synapses;

public sealed class SynapseShapeAnalyzerFacts
{
    private const string Prelude = """
        using System;
        using System.Threading;
        using System.Threading.Tasks;
        using DigitalBrain;
        using DigitalBrain.Time;
        using DigitalBrain.Rules;
        using DigitalBrain.Units;
        [State("week")] public sealed record WeekSpend(decimal Spent = 0);
        [Signal("test.charging")] public sealed record Charging(decimal Amount) : Signal;
        [Capability("sql-read", 1)] public interface ISqlRead { }
        namespace DigitalBrain.Units
        {
            public readonly record struct Asks<TContract>(string Slot) where TContract : class;
            public sealed record Answer;
            [Signal("unit.answered")] public sealed record Answered : Signal;
        }
        """;

    private const string NotPublicStatic = "a synapse function must be public static.";
    private const string UnknownParameter = "a parameter is not a signal, the state or CancellationToken.";

    [Fact]
    public Task Recognised_shapes_report_nothing()
    {
        const string source = Prelude + """

            public sealed class Shapes
            {
                [Synapse(typeof(Charging), "week")] public static WeekSpend React(Charging s, WeekSpend w) => w;
                [Synapse(typeof(Charging), "week")] public static Reaction<WeekSpend> ReactWithSignals(Charging s, WeekSpend w) => default!;
                [Synapse(typeof(Charging), "week")] public static Task<Reaction<WeekSpend>> AsyncReact(Charging s, WeekSpend w) => default!;
                [Synapse("week")] public static string View(WeekSpend w) => string.Empty;
                [Synapse(typeof(Signal), "week/2026-45")] public static WeekSpend KeyedReaction(Signal s, WeekSpend w) => w;
                [Synapse(typeof(Tick), "week", Every = "07:00")] public static WeekSpend Daily(Tick t, WeekSpend w) => w;
                [Synapse(typeof(Tick), "week", Every = "Mon 07:00")] public static WeekSpend Weekly(Tick t, WeekSpend w) => w;
                [Synapse(typeof(Tick), "week", Every = "every 5m")] public static WeekSpend Interval(Tick t, WeekSpend w) => w;
                [Synapse("x.polled", "week")] public static WeekSpend ByAlias(SignalEnvelope s, WeekSpend w) => w;
                [Synapse(typeof(Answered), "week")] public static Reaction<WeekSpend> PerAnswer(Answered all, Answer one, WeekSpend w) => default!;
                public Check NotASynapse(WeekSpend w) => default!;
            }
            """;
        return Verify<SynapseShapeAnalyzer>.Diagnostics(source);
    }

    [Fact]
    public Task Refused_shapes_report_DB0041_with_the_reason()
    {
        const string source = Prelude + """

            public sealed class Shapes
            {
                [Synapse("week")] public static WeekSpend {|#0:NoSignal|}(WeekSpend w) => default!;
                [Synapse(typeof(Charging), "week")] public static Check {|#1:TwoSignals|}(Charging a, Charging b, WeekSpend w) => default!;
                [Synapse(typeof(Charging), "week")] public static Check {|#2:WrongState|}(Charging s, string w) => default!;
                [Synapse(typeof(Charging), "gone")] public static Check {|#3:UnknownState|}(Charging s, WeekSpend w) => default!;
                [Synapse(typeof(Charging), "week")] public static string {|#4:ViewWithSignal|}(Charging s, WeekSpend w) => string.Empty;
                [Synapse(typeof(Charging), "week")] public Check {|#5:Instance|}(Charging s, WeekSpend w) => default!;
                [Synapse(typeof(Charging), "week")] public static Check {|#6:TokenFirst|}(CancellationToken ct, Charging s, WeekSpend w) => default!;
                [Synapse(typeof(Charging), "week")] public static Check {|#7:TwoTokens|}(Charging s, WeekSpend w, CancellationToken a, CancellationToken b) => default!;
                [Synapse(typeof(Charging), "week")] public static Check {|#8:WithServices|}(Charging s, WeekSpend w, IServiceProvider sp) => default!;
                [Synapse(typeof(Signal), "week")] public static WeekSpend {|#9:NarrowParameter|}(Charging s, WeekSpend w) => default!;
                [Synapse(typeof(Tick), "week", Every = "7pm")] public static WeekSpend {|#10:BadSchedule|}(Tick t, WeekSpend w) => w;
                [Synapse(typeof(Tick), "week", Every = "every 0m")] public static WeekSpend {|#11:ZeroInterval|}(Tick t, WeekSpend w) => w;
                [Synapse(typeof(Charging), "week", Every = "07:00")] public static WeekSpend {|#12:EveryOnCharging|}(Charging s, WeekSpend w) => w;
                [Synapse("week", Every = "07:00")] public static string {|#13:EveryOnView|}(WeekSpend w) => string.Empty;
                [Synapse("x.polled", "week")] public static WeekSpend {|#14:TypedOnAlias|}(Charging s, WeekSpend w) => w;
                [Synapse("x.polled", "week")] public static Check {|#15:GateOnAlias|}(SignalEnvelope s, WeekSpend w) => default!;
                [Synapse(typeof(Charging), "week")] public static WeekSpend {|#16:EnvelopeOnType|}(SignalEnvelope s, WeekSpend w) => w;
                [Synapse(typeof(Charging), "week")] public static Reaction<WeekSpend> {|#17:AnswerOnCharging|}(Charging s, Answer one, WeekSpend w) => default!;
            }
            public sealed class Outer
            {
                public static class Inner
                {
                    [Synapse(typeof(Charging), "week")] public static WeekSpend {|#18:React|}(Charging s, WeekSpend w) => default!;
                }
            }
            """;

        (int Loc, string Name, string Reason)[] expected =
        [
            (0, "Shapes.NoSignal", "a gate needs a signal (a reaction as well), declared by [Synapse] and taken as a parameter."),
            (1, "Shapes.TwoSignals", "a synapse takes at most one signal."),
            (2, "Shapes.WrongState", "a synapse takes exactly one state record 'week' parameter."),
            (3, "Shapes.UnknownState", "a synapse takes exactly one state record 'gone' parameter."),
            (4, "Shapes.ViewWithSignal", "a view takes only the state; a function with a signal must return the state."),
            (5, "Shapes.Instance", NotPublicStatic),
            (6, "Shapes.TokenFirst", UnknownParameter),
            (7, "Shapes.TwoTokens", UnknownParameter),
            (8, "Shapes.WithServices", UnknownParameter),
            (9, "Shapes.NarrowParameter", "the declared signal type must be assignable to the signal parameter."),
            (10, "Shapes.BadSchedule", "a schedule: 7pm is not HH:mm, Mon HH:mm, every 5m or every 2h."),
            (11, "Shapes.ZeroInterval", "a schedule: every 0m is not HH:mm, Mon HH:mm, every 5m or every 2h."),
            (12, "Shapes.EveryOnCharging", "an every needs a Tick reaction."),
            (13, "Shapes.EveryOnView", "an every needs a Tick reaction."),
            (14, "Shapes.TypedOnAlias", "an alias reaction takes a SignalEnvelope, not a signal type."),
            (15, "Shapes.GateOnAlias", "an alias reaction takes a SignalEnvelope, not a signal type."),
            (16, "Shapes.EnvelopeOnType", UnknownParameter),
            (17, "Shapes.AnswerOnCharging", "an Answer parameter needs a synchronous reaction to Answered."),
            (18, "Outer.Inner.React", "a synapse function must be public static on a static class or a top-level type, not nested in a non-static class."),
        ];

        var test = Verify<SynapseShapeAnalyzer>.Create(source);
        foreach (var (loc, name, reason) in expected)
        {
            test.ExpectedDiagnostics.Add(new DiagnosticResult("DB0041", DiagnosticSeverity.Error).WithLocation(loc).WithArguments(name, reason));
        }
        return test.RunAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public void Reason_fragments_are_the_specified_text()
    {
        Assert.Equal("alias reaction takes a SignalEnvelope, not a signal type", Rules.SynapseReasons.AliasNeedsEnvelope);
        Assert.Equal("gate needs a signal", Rules.SynapseReasons.GateNeedsSignal);
        Assert.Equal("at most one signal", Rules.SynapseReasons.AtMostOneSignal);
        Assert.Equal("state record", Rules.SynapseReasons.StateRecord);
        Assert.Equal("view takes only the state", Rules.SynapseReasons.ViewTakesOnlyState);
        Assert.Equal("public static", Rules.SynapseReasons.PublicStatic);
        Assert.Equal("not a signal, the state or CancellationToken", Rules.SynapseReasons.UnknownParameter);
        Assert.Equal("declared signal type must be assignable to the signal parameter", Rules.SynapseReasons.SignalFitsParameter);
        Assert.Equal("schedule", Rules.SynapseReasons.Schedule);
        Assert.Equal("every needs a Tick reaction", Rules.SynapseReasons.EveryNeedsTick);
        Assert.Equal("Answer parameter needs a synchronous reaction to Answered", Rules.SynapseReasons.AnswerNeedsAnswered);
    }
}
