using System.Reflection;
using System.Reflection.Emit;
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
    private readonly decimal _bias = 0;

    public static WeekSpend React(Charging s, WeekSpend w) => w;

    public static Reaction<WeekSpend> ReactWithSignals(Charging s, WeekSpend w) => Reaction<WeekSpend>.Of(w);

    public static string View(WeekSpend w) => string.Empty;

    public static WeekSpend NoSignal(WeekSpend w) => w;

    public static WeekSpend TwoSignals(Charging a, Charging b, WeekSpend w) => w;

    public static WeekSpend WrongState(Charging s, string w) => new();

    public static string ViewWithSignal(Charging s, WeekSpend w) => string.Empty;

    public WeekSpend Instance(Charging s, WeekSpend w) => w with { Spent = w.Spent + _bias };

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

    private static readonly MethodInfo TokenFirstMethod = BuildTokenFirstMethod();

    private static MethodInfo BuildTokenFirstMethod()
    {
        var assembly = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("SynapseTokenFirstProbe"), AssemblyBuilderAccess.Run);
        var type = assembly.DefineDynamicModule("Main").DefineType("TokenFirstShapes", TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed);
        var method = type.DefineMethod("TokenFirst", MethodAttributes.Public | MethodAttributes.Static, typeof(WeekSpend), [typeof(CancellationToken), typeof(Charging), typeof(WeekSpend)]);
        var il = method.GetILGenerator();
        il.Emit(OpCodes.Ldarg_2);
        il.Emit(OpCodes.Ret);
        return type.CreateType().GetMethod("TokenFirst", Flags)!;
    }

    private static SynapseDescriptor Read(string name)
    {
        if (name == "TokenFirst")
        {
            return SynapseShape.Of(TokenFirstMethod, States, new SynapseAttribute(typeof(Charging), "week"));
        }
        var attribute = name switch
        {
            nameof(Shapes.View) or nameof(Shapes.NoSignal) => new SynapseAttribute("week"),
            nameof(Shapes.AnswerOnAlias) => new SynapseAttribute("unit.answered", "week"),
            nameof(Shapes.PerAnswer) or nameof(Shapes.TwoAnswers) or nameof(Shapes.AnswerAsync) => new SynapseAttribute(typeof(Answered), "week"),
            _ => new SynapseAttribute(typeof(Charging), "week"),
        };
        return SynapseShape.Of(typeof(Shapes).GetMethod(name, Flags)!, States, attribute);
    }

    [Theory]
    [InlineData(nameof(Shapes.React), SynapseKind.Reaction, false)]
    [InlineData(nameof(Shapes.ReactWithSignals), SynapseKind.Reaction, false)]
    [InlineData(nameof(Shapes.View), SynapseKind.View, false)]
    public void RecognisedShapes(string name, SynapseKind kind, bool ct)
    {
        var d = Read(name);
        Assert.Equal(kind, d.Kind);
        Assert.Equal(ct, d.TakesCancellation);
        Assert.Equal("week", d.StateAlias);
        Assert.Equal(typeof(WeekSpend), d.State);
        Assert.Equal(kind == SynapseKind.View ? null : typeof(Charging), d.Signal);
    }

    [Theory]
    [InlineData(nameof(Shapes.NoSignal), "gate needs a signal")]
    [InlineData(nameof(Shapes.TwoSignals), "at most one signal")]
    [InlineData(nameof(Shapes.WrongState), "state record 'week'")]
    [InlineData(nameof(Shapes.ViewWithSignal), "view takes only the state")]
    [InlineData(nameof(Shapes.Instance), "public static")]
    [InlineData("TokenFirst", "not a signal, the state or CancellationToken")]
    [InlineData(nameof(Shapes.TwoTokens), "not a signal, the state or CancellationToken")]
    [InlineData(nameof(Shapes.WithServices), "not a signal, the state or CancellationToken")]
    public void RefusedShapes(string name, string fragment)
    {
        var e = Assert.Throws<SynapseShapeException>(() => Read(name));
        Assert.Contains(fragment, e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void EveryOnATickReactionYieldsTheSchedule()
    {
        var d = SynapseShape.Of(typeof(Shapes).GetMethod(nameof(Shapes.Daily))!, States, new SynapseAttribute(typeof(Tick), "week") { Every = "07:00" });
        Assert.Equal(ScheduleKind.Daily, d.Every!.Kind);
    }

    [Fact]
    public void ABadScheduleIsRefusedWithItsText()
    {
        var e = Assert.Throws<SynapseShapeException>(() => SynapseShape.Of(typeof(Shapes).GetMethod(nameof(Shapes.Daily))!, States, new SynapseAttribute(typeof(Tick), "week") { Every = "7pm" }));
        Assert.Contains("schedule: 7pm", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void EveryOnAReactionFromAnotherSignalIsRefused()
    {
        var e = Assert.Throws<SynapseShapeException>(() => SynapseShape.Of(typeof(Shapes).GetMethod(nameof(Shapes.React))!, States, new SynapseAttribute(typeof(Charging), "week") { Every = "07:00" }));
        Assert.Contains("every needs a Tick reaction", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void EveryOnAViewIsRefused()
    {
        var view = Assert.Throws<SynapseShapeException>(() => SynapseShape.Of(typeof(Shapes).GetMethod(nameof(Shapes.View))!, States, new SynapseAttribute("week") { Every = "07:00" }));
        Assert.Contains("every needs a Tick reaction", view.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ReasonFragmentsAreTheSpecifiedText()
    {
        Assert.Equal("gate needs a signal", SynapseReasons.GateNeedsSignal);
        Assert.Equal("at most one signal", SynapseReasons.AtMostOneSignal);
        Assert.Equal("state record", SynapseReasons.StateRecord);
        Assert.Equal("view takes only the state", SynapseReasons.ViewTakesOnlyState);
        Assert.Equal("public static", SynapseReasons.PublicStatic);
        Assert.Equal("not a signal, the state or CancellationToken", SynapseReasons.UnknownParameter);
        Assert.Equal("declared signal type must be assignable to the signal parameter", SynapseReasons.SignalFitsParameter);
        Assert.Equal("schedule", SynapseReasons.Schedule);
        Assert.Equal("every needs a Tick reaction", SynapseReasons.EveryNeedsTick);
        Assert.Equal("alias reaction takes a SignalEnvelope, not a signal type", SynapseReasons.AliasNeedsEnvelope);
        Assert.Equal("Answer parameter needs a synchronous reaction to Answered", SynapseReasons.AnswerNeedsAnswered);
    }

    [Fact]
    public void AReactionToAnsweredMayTakeOneAnswer() => Assert.True(Read(nameof(Shapes.PerAnswer)).PerAnswer);

    [Theory]
    [InlineData(nameof(Shapes.AnswerOnAlias), "Answer parameter needs a synchronous reaction to Answered")]
    [InlineData(nameof(Shapes.AnswerOnCharging), "Answer parameter needs a synchronous reaction to Answered")]
    [InlineData(nameof(Shapes.TwoAnswers), "Answer parameter needs a synchronous reaction to Answered")]
    [InlineData(nameof(Shapes.AnswerAsync), "Answer parameter needs a synchronous reaction to Answered")]
    public void TheAskShapesThatAreRefused(string name, string fragment) =>
        Assert.Contains(fragment, Assert.Throws<SynapseShapeException>(() => Read(name)).Message, StringComparison.Ordinal);

    [Fact]
    public void ADeclaredSignalThatDoesNotFitTheParameterIsRefused()
    {
        var e = Assert.Throws<SynapseShapeException>(() => SynapseShape.Of(typeof(Shapes).GetMethod(nameof(Shapes.React))!, States, new SynapseAttribute(typeof(Signal), "week")));
        Assert.Contains(SynapseReasons.SignalFitsParameter, e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnEmptyKeyIsRefused() =>
        Assert.Equal("into", Assert.Throws<ArgumentException>(() => new SynapseAttribute(typeof(Charging), "week/")).ParamName);

    [Fact]
    public void AFromTypeThatIsNotASignalIsRefused() =>
        Assert.Equal("from", Assert.Throws<ArgumentException>(() => new SynapseAttribute(typeof(string), "week")).ParamName);

    [Fact]
    public void AnAliasOutsideTheStatesIsRefusedAsStateRecord()
    {
        var e = Assert.Throws<SynapseShapeException>(() => SynapseShape.Of(typeof(Shapes).GetMethod(nameof(Shapes.React))!, new Dictionary<string, Type>(), new SynapseAttribute(typeof(Charging), "week")));
        Assert.Contains("state record 'week'", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void KeyComesFromTheAttribute() =>
        Assert.Equal("2026-45", SynapseShape.Of(typeof(Shapes).GetMethod(nameof(Shapes.React))!, States, new SynapseAttribute(typeof(Charging), "week/2026-45")).Key);

    [Fact]
    public void PublicOfRequiresTheAttribute() =>
        Assert.Throws<SynapseShapeException>(() => SynapseShape.Of(typeof(Shapes).GetMethod(nameof(Shapes.React))!, States));

    [Fact]
    public void PublicOfReadsTheMethodAttribute() =>
        Assert.Equal(SynapseKind.Reaction, SynapseShape.Of(typeof(Registered).GetMethod(nameof(Registered.React))!, States).Kind);
}
