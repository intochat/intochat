using DigitalBrain.Analyzers.Neurons;

namespace DigitalBrain.Analyzers.Tests.Unit.Neurons;

public sealed class BareInvariantAnalyzerFacts
{
    private const string Enable = "root = true\n[*]\ndotnet_diagnostic.DB0040.severity = warning\n";

    private const string SampleSource = """
        using System;
        using System.Threading.Tasks;
        using DigitalBrain;
        namespace DigitalBrain.Rules { public sealed class RuleViolationException(string message) : System.Exception(message); }
        public sealed record Placed : Signal;
        public abstract class Base : Neuron { }
        public sealed class Cart : Base
        {
            public Task Add(int quantity)
            {
                if (quantity > 10) {|DB0040:throw new InvalidOperationException($"Cart holds at most ten, not {quantity}");|}
                return Task.CompletedTask;
            }
            public int Take(string name) => name.Length > 3 ? name.Length : {|DB0040:throw new ArgumentException("Name too short", nameof(name))|};
            public void Read() { {|DB0040:throw new System.IO.InvalidDataException("Corrupt cart");|} }
            [On] private void When(Placed placed) { {|DB0040:throw new InvalidOperationException("Order already placed");|} }

            public void Guards(string name, object item)
            {
                ArgumentNullException.ThrowIfNull(item);
                ArgumentException.ThrowIfNullOrWhiteSpace(name);
                if (name == "root") throw new UnauthorizedAccessException("Only the owner may add");
                if (name == "x") throw new ArgumentException(nameof(name));
                try { Console.WriteLine(name); }
                catch (FormatException error) { throw new InvalidOperationException("Could not print", error); }
            }

            private void A() => throw new InvalidOperationException("private");
            protected void B() => throw new InvalidOperationException("protected");
            internal void C() => throw new InvalidOperationException("internal");
            public static void Verify(int q) { if (q > 10) { throw new InvalidOperationException("Too many"); } }
            [Scenario("Cart holds ten")] public void Holds(int q) { if (q > 10) { throw new InvalidOperationException("Too many"); } }
            public void RuleThrow() => throw new DigitalBrain.Rules.RuleViolationException("Cart is full");
        }
        public sealed class Plain { public void Add() => throw new InvalidOperationException("Not a neuron"); }
        """;

    private static Task Diagnostics(string source)
    {
        var test = Verify<BareInvariantAnalyzer>.Create(source);
        test.TestState.AnalyzerConfigFiles.Add(("/.editorconfig", Enable));
        return test.RunAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public Task AnalyzerReportsBareInvariantsInPublicAndOnMethodsAndExemptsGuardsPrivatesStaticsScenariosAndRules()
    {
        Assert.False(Rules.BareInvariant.IsEnabledByDefault);
        return Diagnostics(SampleSource);
    }
}
