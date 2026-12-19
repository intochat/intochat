using System.Threading.Tasks;
using DigitalBrain.Analyzers.Neurons;
using Xunit;

namespace DigitalBrain.Analyzers.Tests.Unit.Neurons;

public sealed class ReentrancyJustificationAnalyzerFacts
{
    [Fact]
    public Task Reentrant_with_justification_reports_nothing() => Verify<ReentrancyJustificationAnalyzer>.Diagnostics("""
        using DigitalBrain;
        [Reentrant(Justification = "Idempotent read cache allows concurrent interleaving safely.")]
        public sealed class SafeCacheNeuron : Neuron { }
        """);

    [Fact]
    public Task Reentrant_without_justification_reports_DB0032() => Verify<ReentrancyJustificationAnalyzer>.Diagnostics("""
        using DigitalBrain;
        [Reentrant]
        public sealed class {|DB0032:UnsafeNeuron|} : Neuron { }
        """);

    [Theory]
    [InlineData("")]
    [InlineData("   short   ")]
    [InlineData("too short")]
    public Task Reentrant_with_short_justification_reports_DB0032(string justification) => Verify<ReentrancyJustificationAnalyzer>.Diagnostics($$"""
        using DigitalBrain;
        [Reentrant(Justification = "{{justification}}")]
        public sealed class {|DB0032:ShortNeuron|} : Neuron { }
        """);

    [Fact]
    public Task Reentrant_without_justification_in_test_project_is_excluded()
    {
        var test = Verify<ReentrancyJustificationAnalyzer>.Create("""
            using DigitalBrain;
            [Reentrant]
            public sealed class MockNeuron : Neuron { }
            """);
        test.TestState.AnalyzerConfigFiles.Add(("/.editorconfig", "is_global = true\nbuild_property.IsTestProject = true\n"));
        return test.RunAsync(TestContext.Current.CancellationToken);
    }
}
