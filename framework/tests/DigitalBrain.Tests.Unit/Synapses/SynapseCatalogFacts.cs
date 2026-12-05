using System.Reflection;
using System.Reflection.Emit;
using DigitalBrain.Time;
using DigitalBrain.Units;

namespace DigitalBrain.Tests.Unit.Synapses;

[State("other")]
public sealed record OtherState(int X = 0)
{
    public OtherState() : this(0) { }
}

[State("optionalonly")]
public sealed record OptionalOnly(int X = 0);

[State("stats")]
public sealed record StatsState(int Runs = 0)
{
    public StatsState() : this(0) { }
}

public static class MorningStats
{
    [Synapse(typeof(Tick), "stats", Every = "07:00")]
    public static Task<StatsState> Refresh(Tick t, StatsState s) => Task.FromResult(s with { Runs = s.Runs + 1 });

    [Synapse("stats")]
    public static string Show(StatsState s) => s.Runs.ToString(System.Globalization.CultureInfo.InvariantCulture);
}

public sealed class SynapseCatalogFacts
{
    private static Type Dynamic(string alias)
    {
        var module = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("Dyn" + Guid.NewGuid().ToString("N")), AssemblyBuilderAccess.Run).DefineDynamicModule("m");
        var type = module.DefineType("DynState", TypeAttributes.Public | TypeAttributes.Sealed);
        type.DefineDefaultConstructor(MethodAttributes.Public);
        type.SetCustomAttribute(new CustomAttributeBuilder(typeof(StateAttribute).GetConstructor([typeof(string)])!, [alias]));
        return type.CreateType();
    }

    [Fact]
    public void ScanFindsStatesAndSynapsesOfThisAssembly()
    {
        var c = SynapseCatalog.Scan(typeof(SynapseCatalogFacts).Assembly);
        Assert.Equal(typeof(WeekSpend), c.States["week"]);
        Assert.Contains(c.Synapses, d => d.Name.EndsWith(".React", StringComparison.Ordinal));
        Assert.Equal(2, c.For("week").Count(d => d.Function.DeclaringType == typeof(Registered)));
    }

    [Fact]
    public void AStateWithoutParameterlessConstructorIsRefusedByName()
    {
        var e = Assert.Throws<SynapseShapeException>(() => SynapseCatalog.Scan([typeof(NoDefault)]));
        Assert.Contains("NoDefault", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AStateWithOnlyOptionalConstructorParametersIsRefusedByName()
    {
        var e = Assert.Throws<SynapseShapeException>(() => SynapseCatalog.Scan([typeof(OptionalOnly)]));
        Assert.Contains("OptionalOnly", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void NeedsOfDerivesTheInstallSentence()
    {
        var needs = SynapseCatalog.Scan(typeof(SynapseCatalogFacts).Assembly).NeedsOf("stats");
        Assert.Equal("stats wants to: run daily at 07:00 UTC; react to 1 signal; show a view.", needs.Sentence());
        Assert.Equal(["Refresh"], needs.Reactions);
    }

    [Fact]
    public void NeedsOfListsReactionsAndViews()
    {
        var needs = SynapseCatalog.Scan([typeof(WeekSpend), typeof(Registered)]).NeedsOf("week");
        Assert.True(needs.HasView);
        Assert.Equal(["React"], needs.Reactions);
    }

    [Fact]
    public void NeedsOfAnUnknownAliasThrows() =>
        Assert.Throws<SynapseShapeException>(() => SynapseCatalog.Scan(typeof(SynapseCatalogFacts).Assembly).NeedsOf("nobody"));

    [Fact]
    public void ADuplicateAliasIsRefused()
    {
        var e = Assert.Throws<SynapseShapeException>(() => SynapseCatalog.Scan([typeof(WeekSpend), Dynamic("week")]));
        Assert.Contains("'week'", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void MergeUnitesCatalogsAndRefusesDuplicateAliases()
    {
        var a = SynapseCatalog.Scan([typeof(WeekSpend), typeof(Registered)]);
        Assert.Throws<SynapseShapeException>(() => a.Merge(SynapseCatalog.Scan([Dynamic("week")])));
        var merged = a.Merge(SynapseCatalog.Scan([typeof(OtherState)]));
        Assert.Equal(2, merged.States.Count);
        Assert.Equal(2, merged.Synapses.Count);
    }
}
