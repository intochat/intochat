using System.Collections.Immutable;
using System.Diagnostics;
using IntoChat.Generators.Testing;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Reqnroll;

namespace IntoChat.Tests.Unit.Generators;

public sealed class StopwatchAssertionAnalyzerFacts
{
    [Fact]
    public async Task FlagsDirectStopwatchElapsedAssertionInFactMethod()
    {
        const string source = """
            using System.Diagnostics;
            using Xunit;

            public sealed class SampleFacts
            {
                [Fact]
                public void ChecksElapsed()
                {
                    var sw = Stopwatch.StartNew();
                    sw.Stop();
                    Assert.True(sw.ElapsedMilliseconds <= 50);
                }
            }
            """;

        var diagnostics = await AnalyzeAsync(source, includeTestReferences: true);
        var diag = Assert.Single(diagnostics);
        Assert.Equal(StopwatchAssertionAnalyzer.DiagnosticId, diag.Id);
        Assert.Contains("ElapsedMilliseconds", diag.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task FlagsFieldCarriedStopwatchElapsedAssertionInReqnrollThenStep()
    {
        const string source = """
            using System.Diagnostics;
            using Reqnroll;
            using Xunit;

            [Binding]
            public sealed class SampleSteps
            {
                private long _latencyMs;

                [When("something runs")]
                public void WhenSomethingRuns()
                {
                    var sw = Stopwatch.StartNew();
                    sw.Stop();
                    _latencyMs = sw.ElapsedMilliseconds;
                }

                [Then("it completes fast")]
                public void ThenItCompletesFast()
                {
                    Assert.True(_latencyMs <= 50, $"Took {_latencyMs}ms");
                }
            }
            """;

        var diagnostics = await AnalyzeAsync(source, includeTestReferences: true);
        var diag = Assert.Single(diagnostics);
        Assert.Equal(StopwatchAssertionAnalyzer.DiagnosticId, diag.Id);
    }

    [Fact]
    public async Task AllowsStopwatchPollingLoopAndFailureMessageInterpolationInTests()
    {
        const string source = """
            using System;
            using System.Diagnostics;
            using Xunit;

            public sealed class PollingFacts
            {
                [Fact]
                public void PollsWithoutAssertingOnElapsed()
                {
                    var sw = Stopwatch.StartNew();
                    var ready = false;
                    while (sw.Elapsed < TimeSpan.FromSeconds(5))
                    {
                        ready = true;
                        break;
                    }

                    Assert.True(ready, $"Timed out after {sw.Elapsed}.");
                }
            }
            """;

        var diagnostics = await AnalyzeAsync(source, includeTestReferences: true);
        Assert.Empty(diagnostics);
    }

    [Fact]
    public async Task AllowsStopwatchTelemetryTimingInProductionAssemblies()
    {
        const string source = """
            using System.Diagnostics;

            public sealed class ProductionService
            {
                public double RecordLatency()
                {
                    var sw = Stopwatch.StartNew();
                    sw.Stop();
                    return sw.Elapsed.TotalMilliseconds;
                }
            }
            """;

        var diagnostics = await AnalyzeAsync(source, includeTestReferences: false);
        Assert.Empty(diagnostics);
    }

    private static async Task<ImmutableArray<Diagnostic>> AnalyzeAsync(string source, bool includeTestReferences)
    {
        var syntaxTree = CSharpSyntaxTree.ParseText(source, cancellationToken: TestContext.Current.CancellationToken);
        var tpa = (string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!;
        var references = new List<MetadataReference>();
        foreach (var path in tpa.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var fileName = Path.GetFileName(path);
            if (!includeTestReferences
                && (fileName.StartsWith("xunit", StringComparison.OrdinalIgnoreCase)
                    || fileName.StartsWith("Reqnroll", StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            references.Add(MetadataReference.CreateFromFile(path));
        }

        var compilation = CSharpCompilation.Create(
            assemblyName: includeTestReferences ? "Sample.Tests.Unit" : "Sample.Production",
            syntaxTrees: [syntaxTree],
            references: references,
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        var compilerErrors = compilation.GetDiagnostics(TestContext.Current.CancellationToken)
            .Where(static d => d.Severity == DiagnosticSeverity.Error)
            .ToArray();
        Assert.Empty(compilerErrors);

        var analyzers = ImmutableArray.Create<DiagnosticAnalyzer>(new StopwatchAssertionAnalyzer());
        var withAnalyzers = compilation.WithAnalyzers(analyzers);
        var diagnostics = await withAnalyzers.GetAnalyzerDiagnosticsAsync(TestContext.Current.CancellationToken);
        return [.. diagnostics.Where(static d => d.Id == StopwatchAssertionAnalyzer.DiagnosticId)];
    }
}
