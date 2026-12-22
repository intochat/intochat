using System.Collections.Immutable;
using DigitalBrain.Analyzers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace DigitalBrain.Tests.Unit;

public sealed class AnalyzerDiagnosticsFacts
{
    [Fact]
    public async Task TurnContinuationAnalyzerFlagsConfigureAwaitFalseInNeuronProcessAsync()
    {
        const string source = """
            using System;
            using System.Collections.Generic;
            using System.Runtime.CompilerServices;
            using System.Threading;
            using System.Threading.Tasks;
            using DigitalBrain;

            public sealed class BadNeuron(NeuronId id) : INeuron
            {
                public NeuronId Id { get; } = id;

                public async IAsyncEnumerable<Signal> ProcessAsync(
                    ReadOnlyMemory<Signal> signals,
                    [EnumeratorCancellation] CancellationToken ct = default)
                {
                    await Task.Delay(1, ct).ConfigureAwait(false);
                    yield break;
                }
            }
            """;

        var diagnostics = await RunAnalyzerAsync(source, new TurnContinuationAnalyzer(), TestContext.Current.CancellationToken);
        Assert.Contains(diagnostics, static d => d.Id == "DB0050");
    }

    [Fact]
    public async Task TurnContinuationAnalyzerFlagsTurnBoundAndGrainButAllowsPlainClass()
    {
        const string source = """
            using System.Threading.Tasks;

            namespace Orleans { public abstract class Grain; }
            namespace IntoChat.OS.Kernel
            {
                [System.AttributeUsage(System.AttributeTargets.Class)]
                public sealed class TurnBoundAttribute : System.Attribute;
            }

            [IntoChat.OS.Kernel.TurnBound]
            public sealed class TurnBoundWorker { public Task BadAsync() => Task.Delay(1).ConfigureAwait(false); }
            public sealed class BadGrain : Orleans.Grain { public Task BadAsync() => Task.Delay(1).ConfigureAwait(false); }
            public sealed class PlainWorker { public Task OkAsync() => Task.Delay(1).ConfigureAwait(false); }
            """;

        var diagnostics = await RunAnalyzerAsync(source, new TurnContinuationAnalyzer(), TestContext.Current.CancellationToken);
        var db0050 = diagnostics.Where(static d => d.Id == "DB0050").ToArray();
        Assert.Equal(2, db0050.Length);
        Assert.DoesNotContain(db0050, static d => d.GetMessage(System.Globalization.CultureInfo.InvariantCulture).Contains("OkAsync", StringComparison.Ordinal));
    }

    [Fact]
    public async Task PillarPurityAnalyzerFlagsGenerateSerializerOnSignalNeuronAndSynapse()
    {
        const string source = """
            using System;
            using System.Collections.Generic;
            using System.Threading;
            using DigitalBrain;
            using Orleans;
            namespace Orleans { [AttributeUsage(AttributeTargets.Class)] public sealed class GenerateSerializerAttribute : Attribute; }
            [GenerateSerializer] public sealed record BadSignal(string Name) : Signal;
            [GenerateSerializer] public sealed class BadNeuron(NeuronId id) : INeuron
            {
                public NeuronId Id { get; } = id;
                public IAsyncEnumerable<Signal> ProcessAsync(ReadOnlyMemory<Signal> s, CancellationToken ct = default) => throw new NotImplementedException();
            }
            [GenerateSerializer] public sealed class BadSynapse(SynapseId id, NeuronId target) : ISynapse
            {
                public SynapseId Id { get; } = id;
                public NeuronId Target { get; } = target;
                public ReadOnlyMemory<Signal> Transmit(ReadOnlyMemory<Signal> s) => s;
            }
            """;

        var diagnostics = await RunAnalyzerAsync(source, new PillarPurityAnalyzer(), TestContext.Current.CancellationToken);
        Assert.Equal(3, diagnostics.Count(static d => d.Id == "DB0003"));
    }

    private static async Task<ImmutableArray<Diagnostic>> RunAnalyzerAsync(
        string source,
        DiagnosticAnalyzer analyzer,
        CancellationToken ct)
    {
        var tree = CSharpSyntaxTree.ParseText(source, cancellationToken: ct);
        var refs = AppDomain.CurrentDomain.GetAssemblies()
            .Where(static a => !a.IsDynamic && !string.IsNullOrWhiteSpace(a.Location))
            .Select(static a => MetadataReference.CreateFromFile(a.Location))
            .Cast<MetadataReference>()
            .Append(MetadataReference.CreateFromFile(typeof(IBrain).Assembly.Location));

        var compilation = CSharpCompilation.Create(
            "AnalyzerTestAssembly",
            [tree],
            refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        var withAnalyzers = compilation.WithAnalyzers([analyzer]);
        return await withAnalyzers.GetAnalyzerDiagnosticsAsync(ct);
    }
}
