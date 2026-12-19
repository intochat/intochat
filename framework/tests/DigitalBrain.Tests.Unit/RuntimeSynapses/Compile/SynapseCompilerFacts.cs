using DigitalBrain.Neurons;
using DigitalBrain.Units;
using System.Collections.Immutable;
using DigitalBrain.Runtime.Synapses;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace DigitalBrain.Runtime.Synapses.Tests.Unit.Compile;

public sealed class SynapseCompilerFacts
{
    internal const string Budget = """
        namespace Me.Budget;

        [Signal("payments.charging")]
        public sealed record Charging(decimal Amount) : Signal;

        [Signal("weeklycap.week-rolled")]
        public sealed record WeekRolled(DateOnly Week) : Signal;

        [State("week")]
        public sealed record WeekSpend(DateOnly Week = default, decimal Spent = 0)
        {
            public WeekSpend() : this(default, 0) { }
        }

        public static class Budget
        {
            [Synapse(typeof(Charging), "week")]
            public static WeekSpend WeeklyCap(Charging s, WeekSpend t) =>
                t with { Spent = t.Spent + s.Amount };

            [Synapse(typeof(WeekRolled), "week")]
            public static WeekSpend NewWeek(WeekRolled s, WeekSpend t) => new(s.Week);

            [Synapse("week")]
            public static View Show(WeekSpend t) =>
                new("This week", new Column([new StatCardNode("spent", "Spent", $"{t.Spent} of 300")]));
        }
        """;

    private static SynapseSource Source(string text, string key = "Me.Budget") =>
        new(key, new Dictionary<string, string> { ["Budget.cs"] = text }, null);

    [Fact]
    public void CompilerEmitsDeterministicCachedAssembliesHashesKeysAndHandlesConcurrency()
    {
        var refs = ReferenceSet.FromDefaultContext();
        var compiler = new SynapseCompiler(refs);
        var first = compiler.Compile(Source(Budget));
        var second = compiler.Compile(Source(Budget));

        Assert.True(first.Success, string.Join("\n", first.Diagnostics));
        Assert.NotEmpty(first.Assembly);
        Assert.NotEmpty(first.Symbols);
        Assert.StartsWith("synapse.Me.Budget.", first.AssemblyName, StringComparison.Ordinal);
        Assert.Equal(64, first.Hash.Length);
        Assert.EndsWith(first.Hash[..8], first.AssemblyName, StringComparison.Ordinal);
        Assert.Same(first, second);
        Assert.Equal(1, compiler.Emits);

        var otherCompiler = new SynapseCompiler(refs).Compile(Source(Budget));
        Assert.Equal(first.Assembly, otherCompiler.Assembly);
        Assert.Equal(first.Symbols, otherCompiler.Symbols);

        var keyB = compiler.Compile(Source(Budget, "B"));
        Assert.NotEqual(first.Hash, keyB.Hash);
        Assert.StartsWith("synapse.B.", keyB.AssemblyName, StringComparison.Ordinal);

        var smaller = new ReferenceSet(refs.References.Skip(1).ToArray());
        Assert.NotEqual(refs.Fingerprint, smaller.Fingerprint);
        Assert.NotEqual(first.Hash, new SynapseCompiler(smaller).Compile(Source(Budget)).Hash);
        AssertConcurrentCompilation(refs);
    }

    private static void AssertConcurrentCompilation(ReferenceSet refs)
    {
        var concurrentCompiler = new SynapseCompiler(refs);
        Parallel.For(0, 12, i =>
        {
            var build = concurrentCompiler.Compile(Source($$"""
                namespace Me.Budget{{i}};
                [State("state{{i}}")]
                public sealed record Spend{{i}}(decimal Spent = 0) { public Spend{{i}}() : this(0) { } }
                """, $"Me.Budget{i}"));
            Assert.True(build.Success, string.Join("\n", build.Diagnostics));
        });
        Assert.Equal(12, concurrentCompiler.Emits);
    }

    [Fact]
    public void CompilerEnforcesSyntaxShapeCrossAssemblyStatusOnSpecAnalyzerCrashAndAssemblySizeGuardrails()
    {
        var refs = ReferenceSet.FromDefaultContext();
        var compiler = new SynapseCompiler(refs);
        AssertSyntaxAndDiagnosticRules(compiler);
        AssertCrashSizeAndCrossAssemblyRules(refs, compiler);
    }

    private static void AssertSyntaxAndDiagnosticRules(SynapseCompiler compiler)
    {
        var syntax = compiler.Compile(Source("namespace Me.Budget;\n\npublic static class Broken\n{\n    public static int X() => ;\n}\n"));
        Assert.False(syntax.Success);
        var cs1525 = Assert.Single(syntax.Diagnostics, d => d.Id == "CS1525");
        Assert.Equal(("Budget.cs", 5), (cs1525.File, cs1525.Line));

        var db0041 = compiler.Compile(Source("namespace Me.Budget;\n[Signal(\"payments.charging\")] public sealed record Charging(decimal Amount) : Signal;\npublic static class Gates { [Synapse(typeof(Charging), \"week\")] public static WeekSpend Cap(Charging s, string t) => new(); }"));
        Assert.False(db0041.Success);
        Assert.Single(db0041.Diagnostics, d => d.Id == "DB0041");

        var db0043 = compiler.Compile(Source("namespace Me.Budget;\n[Signal(\"payments.charging\")] public sealed record Charging(decimal Amount) : Signal;\n[State(\"week\")] public sealed record WeekSpend(decimal Spent = 0, string Status = \"\") { public WeekSpend() : this(0, \"\") { } }\npublic static class Reactions { [Synapse(typeof(Charging), \"week\")] public static WeekSpend Charge(Charging s, WeekSpend t) => t; }"));
        Assert.True(db0043.Success);
        Assert.Single(db0043.Diagnostics, d => d.Id == "DB0043");

        var db0044 = compiler.Compile(Source("namespace Me.Budget;\nusing DigitalBrain.Neurons;\n[State(\"week\")] public sealed record WeekSpend(decimal Spent = 0) { public WeekSpend() : this(0) { } }\npublic static class Reactions { [On] public static void Roll() { } }"));
        Assert.False(db0044.Success);
        Assert.Contains(db0044.Diagnostics, d => d.Id == "DB0044");
    }

    private static void AssertCrashSizeAndCrossAssemblyRules(ReferenceSet refs, SynapseCompiler compiler)
    {
        var noSpec = compiler.Compile(Source("namespace Me.Budget;\npublic sealed class Sneaky : Screen<object> { protected override View Render(object state) => new(\"test\", new Column([])); }"));
        Assert.False(noSpec.Success);
        Assert.Contains(noSpec.Diagnostics, d => d.Id.StartsWith("DB00", StringComparison.Ordinal));

        var crashed = new SynapseCompiler(refs, [new ThrowingAnalyzer()]).Compile(Source(Budget));
        Assert.False(crashed.Success);
        Assert.Contains(crashed.Diagnostics, d => d.Id == "AD0001");

        var largeLiteral = new string('A', (SynapseCompiler.MaxAssemblyBytes / 2) + 4096);
        var oversized = compiler.Compile(Source($$"""
            namespace Me.Budget;
            [State("week")] public sealed record WeekSpend(decimal Spent = 0) { public WeekSpend() : this(0) { } public static string Payload => "{{largeLiteral}}"; }
            """, "Me.Oversized"));
        Assert.False(oversized.Success);
        Assert.Single(oversized.Diagnostics, d => d.Id == "DB0048");

        AssertCrossAssemblyRejected(refs, compiler);
    }

    private static void AssertCrossAssemblyRejected(ReferenceSet refs, SynapseCompiler compiler)
    {
        var library = compiler.Compile(Source(Budget, "Me.Library"));
        var libraryPath = Path.Combine(Path.GetTempPath(), $"synapse.Me.Library.{Guid.NewGuid():N}.dll");
        File.WriteAllBytes(libraryPath, library.Assembly.ToArray());
        try
        {
            var withLib = new ReferenceSet([.. refs.References, MetadataReference.CreateFromImage(library.Assembly, filePath: libraryPath)]);
            var db0042 = new SynapseCompiler(withLib).Compile(Source("namespace Me.Other;\nusing Me.Budget;\npublic static class Gates { [Synapse(typeof(Charging), \"week\")] public static WeekSpend Cap(Charging s, WeekSpend t) => t; }", "Me.Other"));
            Assert.False(db0042.Success);
            Assert.Contains(db0042.Diagnostics, d => d.Id == "DB0042");
        }
        finally
        {
            if (File.Exists(libraryPath)) { File.Delete(libraryPath); }
        }
    }

    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    private sealed class ThrowingAnalyzer : DiagnosticAnalyzer
    {
        private static readonly DiagnosticDescriptor Rule = new("TEST0001", "t", "t", "t", DiagnosticSeverity.Warning, true);

        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Rule];

        public override void Initialize(AnalysisContext context)
        {
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.EnableConcurrentExecution();
            context.RegisterSyntaxTreeAction(_ => throw new InvalidOperationException("boom"));
        }
    }
}
