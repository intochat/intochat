using DigitalBrain.Analyzers.Neurons;
using Microsoft.CodeAnalysis;

namespace DigitalBrain.Analyzers.Tests.Unit.Neurons;

public sealed class TurnContinuationAnalyzerFacts
{
    private static Task Diagnostics(string source) => Verify<TurnContinuationAnalyzer>.Diagnostics(source);

    [Fact]
    public void IsAnErrorOnByDefault()
    {
        Assert.Equal("DB0050", Rules.TurnContinuation.Id);
        Assert.Equal(DiagnosticSeverity.Error, Rules.TurnContinuation.DefaultSeverity);
        Assert.True(Rules.TurnContinuation.IsEnabledByDefault);
    }

    [Fact]
    public Task ReportsConfigureAwaitFalseOnEveryAwaitableInANeuron() => Diagnostics("""
        using System.Collections.Generic;
        using System.Threading.Tasks;
        using DigitalBrain;
        public sealed class Memory : Neuron
        {
            public async Task<int> Recall(Task<int> read, ValueTask write, IAsyncEnumerable<int> notes)
            {
                await Task.Delay(1){|DB0050:.ConfigureAwait(false)|};
                await write{|DB0050:.ConfigureAwait(false)|};
                await foreach (var note in notes{|DB0050:.ConfigureAwait(false)|}) { }
                await Task.Yield();
                return await read{|DB0050:.ConfigureAwait(continueOnCapturedContext: false)|};
            }
        }
        """);

    [Fact]
    public Task ReportsThroughABaseClassANestedTypeAndALambda() => Diagnostics("""
        using System;
        using System.Threading.Tasks;
        using DigitalBrain;
        public abstract class AiNeuron<TState> : Neuron where TState : class { }
        public sealed record MemoryState;
        public sealed class Memory : AiNeuron<MemoryState>
        {
            private readonly Func<Task> _later = async () => await Task.Delay(1){|DB0050:.ConfigureAwait(false)|};

            public async Task Remember() => await Task.Delay(1){|DB0050:.ConfigureAwait(false)|};

            private sealed class Sync
            {
                public async Task Run() => await Task.Delay(1){|DB0050:.ConfigureAwait(false)|};
            }
        }
        """);

    [Fact]
    public Task ReportsConfigureAwaitOptionsThatLeaveTheContext() => Diagnostics("""
        using System.Threading.Tasks;
        using DigitalBrain;
        public sealed class Memory : Neuron
        {
            public async Task Remember()
            {
                await Task.Delay(1){|DB0050:.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing)|};
                await Task.Delay(1).ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.SuppressThrowing);
            }
        }
        """);

    [Fact]
    public Task StayingOnTheTurnAndCodeOutsideATurnAreNotReported() => Diagnostics("""
        using System.Threading.Tasks;
        using DigitalBrain;
        public sealed class Memory : Neuron
        {
            public async Task Remember(bool flag)
            {
                await Task.Delay(1);
                await Task.Delay(1).ConfigureAwait(true);
                await Task.Delay(1).ConfigureAwait(flag);
            }
        }
        public sealed class Embeddings
        {
            public async Task Index() => await Task.Delay(1).ConfigureAwait(false);
        }
        """);

    [Fact]
    public Task ReportsInsideATurnBoundType() => Diagnostics("""
        using System.Threading.Tasks;
        namespace DigitalBrain.Kernel
        {
            [System.AttributeUsage(System.AttributeTargets.Class)] internal sealed class TurnBoundAttribute : System.Attribute;

            [TurnBound]
            internal sealed class Delivery
            {
                public async Task Nudged() => await Task.Delay(1){|DB0050:.ConfigureAwait(false)|};
            }

            internal sealed class Journal
            {
                public async Task Append() => await Task.Delay(1).ConfigureAwait(false);
            }
        }
        """);
}
