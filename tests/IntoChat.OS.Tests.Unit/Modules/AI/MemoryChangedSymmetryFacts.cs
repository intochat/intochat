using DigitalBrain;
using DigitalBrain.Testing;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Memory;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit.Modules.AI;

public sealed class MemoryChangedSymmetryFacts
{
    private static readonly BrainId Brain = new("memory-changed-symmetry");

    private static TestOS CreateOs()
    {
        var services = new ServiceCollection()
            .AddSingleton<IMemoryEmbedder>(new HybridMemoryEmbedder())
            .BuildServiceProvider();
        return TestOS.Local(options =>
        {
            options.DefaultBrain = Brain;
            options.Services = services;
        }).Register(typeof(AIModule).Assembly);
    }

    [Fact]
    public async Task RememberFactLinkEntitiesAndDeleteIncrementRevisionAndEmitMemoryChanged()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var os = CreateOs();
        var memoryId = new NeuronId(Brain, "ai.memory", IMemory.DefaultKey);

        using var streamCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        await using var stream = os.Brain.On<MemoryChanged>(ct: streamCts.Token).GetAsyncEnumerator(streamCts.Token);

        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", Brain));
        var memory = os.Get<IMemory>(memoryId);
        var initialRevision = (await memory.Read()).Revision;

        var fact = await memory.RememberFact("stack", "RelateDB embeds Cypher 25.", importance: 7);
        Assert.Equal(initialRevision + 1, (await memory.Read()).Revision);
        Assert.True(await stream.MoveNextAsync().AsTask().WaitAsync(ct));
        Assert.Equal(initialRevision + 1, stream.Current.Signal.Revision);

        await memory.LinkEntities("service:api", "reads_from", "db:relate");
        Assert.Equal(initialRevision + 2, (await memory.Read()).Revision);
        Assert.True(await stream.MoveNextAsync().AsTask().WaitAsync(ct));
        Assert.Equal(initialRevision + 2, stream.Current.Signal.Revision);

        Assert.True(await memory.Delete(fact.Id, ct));
        Assert.Equal(initialRevision + 3, (await memory.Read()).Revision);
        Assert.True(await stream.MoveNextAsync().AsTask().WaitAsync(ct));
        Assert.Equal(initialRevision + 3, stream.Current.Signal.Revision);

        // Deleting a missing item does not mutate state or emit MemoryChanged.
        Assert.False(await memory.Delete("missing-fact-id", ct));
        Assert.Equal(initialRevision + 3, (await memory.Read()).Revision);

        var journalSignals = os.Journal(Brain).Signals(memoryId)
            .Select(static entry => entry.Signal)
            .OfType<MemoryChanged>()
            .ToArray();
        Assert.Equal(3, journalSignals.Length);
        Assert.Equal([initialRevision + 1, initialRevision + 2, initialRevision + 3], journalSignals.Select(static s => s.Revision).ToArray());

        await streamCts.CancelAsync();
    }
}
