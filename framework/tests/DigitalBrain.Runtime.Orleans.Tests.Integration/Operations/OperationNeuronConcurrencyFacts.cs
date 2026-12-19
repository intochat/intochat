using System.Text;
using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Kernel;
using DigitalBrain.Operations;
using DigitalBrain.Testing;

namespace DigitalBrain.Runtime.Orleans.Tests.Integration.Operations;

public sealed class OperationNeuronConcurrencyFacts(OperationSilo silo) : IClassFixture<OperationSilo>
{
    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

    [Fact]
    public async Task DetachedBackgroundRunner_WithRapidConcurrentProgressAndCancel_ZeroStaleVersionExceptions()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        var folder = SeedStressFolder(silo.Connections.A);
        silo.Connections.B.Delay = TimeSpan.FromMilliseconds(20);
        try
        {
            const string brain = "op-stress-detach";
            var operation = await silo.Operations(brain).Start(WritePlan.Copy(folder, silo.Connections.B.Inner.Root), ct);
            var neuron = silo.Entity(brain, operation.Id);
            await AsyncWait.EventuallyAsync(async () => (await silo.Signals(brain, operation.Id, ct)).OfType<OperationProgress>().Count() >= 2, ct: ct);

            await BombardGrainAsync(neuron);
            var finalResult = await ((OperationHandle)operation).Completion.WaitAsync(TimeSpan.FromSeconds(30), ct);
            Assert.True(finalResult is OperationResult.Cancelled or OperationResult.Succeeded);

            var finalState = (await neuron.Get())!;
            Assert.Equal(OperationPhase.Done, finalState.Phase);
            Assert.NotNull(finalState.Result);
            await AssertDoneLastSignalAsync(brain, operation.Id, ct);
        }
        finally
        {
            silo.Connections.B.Delay = TimeSpan.Zero;
        }
    }

    private static ItemId SeedStressFolder(DigitalBrain.Testing.Conformance.Storage.InMemoryStorage a)
    {
        var folder = a.AddFolder(a.Root, "stress-files-" + Guid.NewGuid().ToString("N")[..8]);
        for (var i = 0; i < 50; i++)
        {
            a.AddFile(folder, $"file_{i:D3}.txt", Bytes($"Stress test content {i}"));
        }
        return folder;
    }

    private static Task BombardGrainAsync(IOperationNeuron neuron)
    {
        var tasks = Enumerable.Range(0, 20).Select(async idx =>
        {
            await Task.Yield();
            for (var step = 0; step < 10; step++)
            {
                await (idx % 4 == 0 ? neuron.RequestCancel() : neuron.Progress(0.01 * (idx + step)));
                await Task.Yield();
            }
        });
        return Task.WhenAll(tasks);
    }

    private async Task AssertDoneLastSignalAsync(string brain, OperationId opId, CancellationToken ct)
    {
        var signals = await silo.Signals(brain, opId, ct);
        Assert.IsType<OperationStarted>(signals[0]);
        Assert.IsType<OperationDone>(signals[^1]);
        Assert.Single(signals.OfType<OperationDone>());
        var doneIndex = signals.FindIndex(s => s is OperationDone);
        Assert.Empty(signals.Skip(doneIndex + 1).OfType<OperationProgress>());
    }

    [Fact]
    public async Task GrainConcurrency_RapidConcurrentCompleteCancelAndProgress_SealsCleanly()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        const string brain = "op-stress-race";
        var a = silo.Connections.A;

        for (var run = 0; run < 5; run++)
        {
            var folder = a.AddFolder(a.Root, $"race-{run}");
            var operation = await silo.Operations(brain).Start(WritePlan.CreateFolder(folder, "sub"), ct);
            var neuron = silo.Entity(brain, operation.Id);
            await Task.WhenAll(Enumerable.Range(0, 30).Select(idx => DispatchRaceStepAsync(neuron, idx)));

            var state = (await neuron.Get())!;
            Assert.Equal(OperationPhase.Done, state.Phase);
            Assert.NotNull(state.Result);

            var signals = await silo.Signals(brain, operation.Id, ct);
            Assert.Single(signals.OfType<OperationDone>());
            Assert.IsType<OperationDone>(signals[^1]);
        }
    }

    private static async Task<object> DispatchRaceStepAsync(IOperationNeuron neuron, int idx)
    {
        await Task.Yield();
        if (idx < 10) { return await neuron.Complete(new OperationResult.Succeeded()); }
        if (idx < 20) { return await neuron.RequestCancel(); }
        return await neuron.Progress(0.1 * (idx - 20));
    }

    [Fact]
    public async Task InvalidTransitions_OnLiveOrleansGrain_AreSafelyIgnoredWithoutCorruptingState()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        const string brain = "op-invalid-turns";
        var operation = await silo.Operations(brain).Start(WritePlan.CreateFolder(silo.Connections.A.Root, "test-invalid"), ct);
        var neuron = silo.Entity(brain, operation.Id);

        var completedState = await neuron.Complete(new OperationResult.Succeeded());
        Assert.Equal(OperationPhase.Done, completedState.Phase);
        var signalsBefore = (await silo.Signals(brain, operation.Id, ct)).Count;

        var repeatComplete = await neuron.Complete(new OperationResult.Failed("err", "should be ignored"));
        Assert.Equal(OperationPhase.Done, repeatComplete.Phase);
        Assert.IsType<OperationResult.Succeeded>(repeatComplete.Result);
        Assert.Equal(signalsBefore, (await silo.Signals(brain, operation.Id, ct)).Count);

        Assert.False(await neuron.Progress(0.8));
        Assert.False(await neuron.RequestCancel());
        await neuron.Prepared(null);
        Assert.Equal(OperationPhase.Done, (await neuron.Get())!.Phase);
        Assert.Equal(signalsBefore, (await silo.Signals(brain, operation.Id, ct)).Count);
    }
}
