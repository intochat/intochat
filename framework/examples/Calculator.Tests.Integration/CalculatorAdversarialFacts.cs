using System.Collections.Concurrent;
using DigitalBrain;
using DigitalBrain.Contracts;
using DigitalBrain.Examples.Calculator;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using DigitalBrain.UI;
using DigitalBrain.Units;

namespace Calculator.Tests.Integration;

public sealed record InteractiveState
{
    public int Count { get; init; }
}

[Signal("interactive.increment")]
public sealed record InteractiveIncrement(int Amount = 1) : Signal;

[Neuron("app.interactive-adversarial")]
public sealed class InteractiveAdversarialScreen : Screen<InteractiveState>
{
    protected override View Render(InteractiveState state)
        => new("Interactive", new Column([
            new Heading($"Count: {state.Count}"),
            new Button("btn-inc", "Increment", Sends(new InteractiveIncrement(1)))
        ]));

    [On]
    public Task When(InteractiveIncrement signal) => Show(State with { Count = State.Count + signal.Amount });
}

public sealed class CalculatorAdversarialFacts(CalculatorRuntimeFixture fixture) : IClassFixture<CalculatorRuntimeFixture>
{
    [Theory]
    [InlineData(NeuronRuntimeKind.TestOS, 50, "1")]
    [InlineData(NeuronRuntimeKind.TestOS, 100, "2")]
    [InlineData(NeuronRuntimeKind.Silo, 50, "1")]
    [InlineData(NeuronRuntimeKind.Silo, 100, "2")]
    public async Task ConcurrentRequests_PressesSerializedWithoutRaceCondition(NeuronRuntimeKind kind, int count, string key)
    {
        var ct = TestContext.Current.CancellationToken;
        var runtime = await fixture.Runtime(kind);
        using var person = runtime.Edge.Enter(runtime.Edge.Person("person", "person-account", runtime.Brain));
        var screen = runtime.Get<IScreen>(runtime.Id("app.calculator", $"presses-{count}-{Guid.NewGuid():N}"));

        Assert.Equal(1, (await screen.Read())!.Generation);
        using var barrier = new Barrier(count);
        await Task.WhenAll(Enumerable.Range(0, count).Select(_ => Task.Run(async () =>
        {
            barrier.SignalAndWait(ct);
            await screen.Request<CalculatorPress>(new CalculatorPress(key));
        }, ct)));
        await runtime.Idle();

        var finalView = await screen.Read();
        Assert.NotNull(finalView);
        Assert.Contains(new string(key[0], count), finalView.View.GetRawText());
        Assert.Equal(1 + count, finalView.Generation);
    }

    [Theory, MemberData(nameof(NeuronRuntimeKinds.Both), MemberType = typeof(NeuronRuntimeKinds))]
    public async Task ConcurrentCommands_FromOneView_AreEachHandledOnce(NeuronRuntimeKind kind)
    {
        var runtime = await fixture.Runtime(kind);
        using var person = runtime.Edge.Enter(runtime.Edge.Person("person", "person-account", runtime.Brain));
        var screen = runtime.Get<IScreen>(runtime.Id("app.interactive-adversarial", "command-race-" + Guid.NewGuid().ToString("N")));

        var initialView = await screen.Read();
        Assert.NotNull(initialView);
        Assert.Equal(1, initialView.Generation);
        Assert.Contains("Count: 0", initialView.View.GetRawText());

        const int concurrentCallers = 20;
        var command = initialView.CommandAt("btn-inc");
        var failures = new ConcurrentBag<Exception>();
        await Task.WhenAll(Enumerable.Range(0, concurrentCallers).Select(_ => DispatchSafeAsync(screen, command, failures)));
        await runtime.Idle();

        Assert.Empty(failures);
        var finalView = await screen.Read();
        Assert.NotNull(finalView);
        Assert.Equal(1 + concurrentCallers, finalView.Generation);
        Assert.Contains($"Count: {concurrentCallers}", finalView.View.GetRawText());
    }

    [Theory, MemberData(nameof(NeuronRuntimeKinds.Both), MemberType = typeof(NeuronRuntimeKinds))]
    public async Task ChainedSequentialCommands_IncrementGenerationPredictably(NeuronRuntimeKind kind)
    {
        var runtime = await fixture.Runtime(kind);
        using var person = runtime.Edge.Enter(runtime.Edge.Person("person", "person-account", runtime.Brain));
        var screen = runtime.Get<IScreen>(runtime.Id("app.interactive-adversarial", "chained-activations-" + Guid.NewGuid().ToString("N")));

        var view = await screen.Read();
        Assert.NotNull(view);
        Assert.Equal(1, view.Generation);

        for (var i = 0; i < 5; i++)
        {
            await screen.Click("btn-inc");
            view = await screen.Read();
            Assert.NotNull(view);
            Assert.Equal(2 + i, view.Generation);
            Assert.Contains($"Count: {i + 1}", view.View.GetRawText());
        }
    }

    [Theory, MemberData(nameof(NeuronRuntimeKinds.Both), MemberType = typeof(NeuronRuntimeKinds))]
    public async Task Durability_StateAndGenerationSurvive(NeuronRuntimeKind kind)
    {
        var runtime = await fixture.Runtime(kind);
        using var person = runtime.Edge.Enter(runtime.Edge.Person("person", "person-account", runtime.Brain));
        var screenId = runtime.Id("app.interactive-adversarial", "durability-" + Guid.NewGuid().ToString("N"));
        var screen = runtime.Get<IScreen>(screenId);

        await AssertGenerationAndCountAsync(screen, 1, 0);
        for (var step = 1; step <= 3; step++)
        {
            await screen.Click("btn-inc");
            await AssertGenerationAndCountAsync(screen, 1 + step, step);
        }

        await AssertGenerationAndCountAsync(runtime.Get<IScreen>(screenId), 4, 3);
    }

    private static async Task DispatchSafeAsync(IScreen screen, Command command, ConcurrentBag<Exception> failures)
    {
        try
        {
            await screen.Dispatch(command);
        }
        catch (Exception ex)
        {
            failures.Add(ex);
        }
    }

    private static async Task AssertGenerationAndCountAsync(IScreen screen, long expectedGeneration, int expectedCount)
    {
        var view = await screen.Read();
        Assert.NotNull(view);
        Assert.Equal(expectedGeneration, view.Generation);
        Assert.Contains($"Count: {expectedCount}", view.View.GetRawText());
    }
}
