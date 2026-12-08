using System.Reflection;
using DigitalBrain.Time;
using DigitalBrain.Units;

namespace DigitalBrain.Tests.Unit.Synapses;

[State("week")]
public sealed record WeekSpend(DateOnly Week = default, decimal Spent = 0)
{
    public WeekSpend() : this(default, 0) { }
}

[Signal("test.charging")]
public sealed record Charging(decimal Amount) : Signal;

[State("nodefault")]
public sealed record NoDefault(int X);

public static class Registered
{
    [Synapse(typeof(Charging), "week")]
    public static WeekSpend React(Charging s, WeekSpend w) => w;

    [Synapse("week")]
    public static string View(WeekSpend w) => w.Spent.ToString(System.Globalization.CultureInfo.InvariantCulture);
}

public sealed class Shapes
{
    public static WeekSpend React(Charging s, WeekSpend w) => w;
    public static Reaction<WeekSpend> ReactWithSignals(Charging s, WeekSpend w) => Reaction<WeekSpend>.Of(w);
    public static string View(WeekSpend w) => string.Empty;
    public static WeekSpend NoSignal(WeekSpend w) => w;
    public static WeekSpend TwoSignals(Charging a, Charging b, WeekSpend w) => w;
    public static WeekSpend WrongState(Charging s, string w) => new();
    public static string ViewWithSignal(Charging s, WeekSpend w) => string.Empty;

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "The fixture is deliberately an instance method.")]
    public WeekSpend Instance(Charging s, WeekSpend w) => w;

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1068:CancellationToken parameters must come last", Justification = "The fixture is the refused shape.")]
    public static WeekSpend TokenFirst(CancellationToken ct, Charging s, WeekSpend w) => w;

    public static WeekSpend TwoTokens(Charging s, WeekSpend w, CancellationToken a, CancellationToken b) => w;
    public static WeekSpend WithServices(Charging s, WeekSpend w, IServiceProvider sp) => w;
    public static WeekSpend Daily(Tick t, WeekSpend w) => w;
    public static Reaction<WeekSpend> AnswerOnAlias(SignalEnvelope s, Answer one, WeekSpend w) => Reaction<WeekSpend>.Of(w);
    public static Reaction<WeekSpend> PerAnswer(Answered all, Answer one, WeekSpend w) => Reaction<WeekSpend>.Of(w);
    public static Reaction<WeekSpend> AnswerOnCharging(Charging s, Answer one, WeekSpend w) => Reaction<WeekSpend>.Of(w);
    public static Reaction<WeekSpend> TwoAnswers(Answered all, Answer a, Answer b, WeekSpend w) => Reaction<WeekSpend>.Of(w);
    public static Task<Reaction<WeekSpend>> AnswerAsync(Answered all, Answer one, WeekSpend w) => Task.FromResult(Reaction<WeekSpend>.Of(w));
}

public sealed class SynapseShapeFacts
{
    private const BindingFlags Flags = BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance;
    private static readonly Dictionary<string, Type> States = new() { ["week"] = typeof(WeekSpend) };

    private static SynapseDescriptor Read(string name)
    {
        var attribute = name switch
        {
            nameof(Shapes.View) or nameof(Shapes.NoSignal) => new SynapseAttribute("week"),
            nameof(Shapes.AnswerOnAlias) => new SynapseAttribute("unit.answered", "week"),
            nameof(Shapes.PerAnswer) or nameof(Shapes.TwoAnswers) or nameof(Shapes.AnswerAsync) => new SynapseAttribute(typeof(Answered), "week"),
            _ => new SynapseAttribute(typeof(Charging), "week"),
        };
        return SynapseShape.Of(typeof(Shapes).GetMethod(name, Flags)!, States, attribute);
    }

    [Fact]
    public void RecognisedShapesAndAttributeResolution_Succeed()
    {
        foreach (var (name, kind) in new[]
        {
            (nameof(Shapes.React), SynapseKind.Reaction),
            (nameof(Shapes.ReactWithSignals), SynapseKind.Reaction),
            (nameof(Shapes.View), SynapseKind.View),
        })
        {
            var d = Read(name);
            Assert.Equal(kind, d.Kind);
            Assert.False(d.TakesCancellation);
            Assert.Equal("week", d.StateAlias);
            Assert.Equal(typeof(WeekSpend), d.State);
            Assert.Equal(kind == SynapseKind.View ? null : typeof(Charging), d.Signal);
        }

        Assert.True(Read(nameof(Shapes.PerAnswer)).PerAnswer);
        Assert.Equal("2026-45", SynapseShape.Of(typeof(Shapes).GetMethod(nameof(Shapes.React))!, States, new SynapseAttribute(typeof(Charging), "week/2026-45")).Key);
        Assert.Equal(SynapseKind.Reaction, SynapseShape.Of(typeof(Registered).GetMethod(nameof(Registered.React))!, States).Kind);
        Assert.Equal(ScheduleKind.Daily, SynapseShape.Of(typeof(Shapes).GetMethod(nameof(Shapes.Daily))!, States, new SynapseAttribute(typeof(Tick), "week") { Every = "07:00" }).Every!.Kind);
    }

    [Fact]
    public void RefusedShapesAndSchedules_ThrowWithExpectedReasons()
    {
        (string Name, string Fragment)[] refused =
        [
            (nameof(Shapes.NoSignal), "gate needs a signal"),
            (nameof(Shapes.TwoSignals), "at most one signal"),
            (nameof(Shapes.WrongState), "state record 'week'"),
            (nameof(Shapes.ViewWithSignal), "view takes only the state"),
            (nameof(Shapes.Instance), "public static"),
            (nameof(Shapes.TokenFirst), "not a signal, the state or CancellationToken"),
            (nameof(Shapes.TwoTokens), "not a signal, the state or CancellationToken"),
            (nameof(Shapes.WithServices), "not a signal, the state or CancellationToken"),
            (nameof(Shapes.AnswerOnAlias), "Answer parameter needs a synchronous reaction to Answered"),
            (nameof(Shapes.AnswerOnCharging), "Answer parameter needs a synchronous reaction to Answered"),
            (nameof(Shapes.TwoAnswers), "Answer parameter needs a synchronous reaction to Answered"),
            (nameof(Shapes.AnswerAsync), "Answer parameter needs a synchronous reaction to Answered"),
        ];
        foreach (var (name, fragment) in refused)
        {
            Assert.Contains(fragment, Assert.Throws<SynapseShapeException>(() => Read(name)).Message, StringComparison.Ordinal);
        }

        Assert.Contains("schedule: 7pm", Assert.Throws<SynapseShapeException>(() => SynapseShape.Of(typeof(Shapes).GetMethod(nameof(Shapes.Daily))!, States, new SynapseAttribute(typeof(Tick), "week") { Every = "7pm" })).Message, StringComparison.Ordinal);
        Assert.Contains("every needs a Tick reaction", Assert.Throws<SynapseShapeException>(() => SynapseShape.Of(typeof(Shapes).GetMethod(nameof(Shapes.React))!, States, new SynapseAttribute(typeof(Charging), "week") { Every = "07:00" })).Message, StringComparison.Ordinal);
        Assert.Contains("every needs a Tick reaction", Assert.Throws<SynapseShapeException>(() => SynapseShape.Of(typeof(Shapes).GetMethod(nameof(Shapes.View))!, States, new SynapseAttribute("week") { Every = "07:00" })).Message, StringComparison.Ordinal);
        Assert.Contains(SynapseReasons.SignalFitsParameter, Assert.Throws<SynapseShapeException>(() => SynapseShape.Of(typeof(Shapes).GetMethod(nameof(Shapes.React))!, States, new SynapseAttribute(typeof(Signal), "week"))).Message, StringComparison.Ordinal);
        Assert.Contains("state record 'week'", Assert.Throws<SynapseShapeException>(() => SynapseShape.Of(typeof(Shapes).GetMethod(nameof(Shapes.React))!, new Dictionary<string, Type>(), new SynapseAttribute(typeof(Charging), "week"))).Message, StringComparison.Ordinal);
        Assert.Equal("into", Assert.Throws<ArgumentException>(() => new SynapseAttribute(typeof(Charging), "week/")).ParamName);
        Assert.Equal("from", Assert.Throws<ArgumentException>(() => new SynapseAttribute(typeof(string), "week")).ParamName);
        Assert.Throws<SynapseShapeException>(() => SynapseShape.Of(typeof(Shapes).GetMethod(nameof(Shapes.React))!, States));
    }
}
