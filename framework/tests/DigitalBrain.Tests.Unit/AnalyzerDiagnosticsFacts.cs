using System.Collections.Immutable;
using DigitalBrain.Analyzers;
using DigitalBrain.Analyzers.Neurons;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Xunit;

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
    public async Task OrleansAttributeAnalyzerFlagsGenerateSerializerOnSignal()
    {
        const string source = """
            using DigitalBrain;
            using Orleans;

            namespace Orleans
            {
                [System.AttributeUsage(System.AttributeTargets.Class)]
                public sealed class GenerateSerializerAttribute : System.Attribute;
            }

            [GenerateSerializer]
            public sealed record BadSignal(string Name) : Signal;
            """;

        var diagnostics = await RunAnalyzerAsync(source, new OrleansAttributeAnalyzer(), TestContext.Current.CancellationToken);
        Assert.Contains(diagnostics, static d => d.Id == "DB0003");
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
