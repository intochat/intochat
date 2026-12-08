using DigitalBrain;
using IntoChat.OS.Modules.AI.Memory;

namespace IntoChat.OS.Modules.AI.Tests.Unit;

public sealed class GraphRecallFacts(AiFixture fixture) : IClassFixture<AiFixture>
{
    private static readonly BrainId FactsBrain = new("facts");

    [Fact]
    public async Task AFactTwoRelationsAwayIsRecalledViaEntitySpreadingActivation()
    {
        using var person = IntoChat.OS.Tests.TestEdge.Authority.Enter(IntoChat.OS.Tests.TestEdge.Authority.Person("facts", "facts", new BrainId("facts")));
        var memory = fixture.Runtime.Get<IMemory>(new NeuronId(FactsBrain, "ai.memory", "memory"));

        await memory.RememberFact("pr-42", "PR 42 failed CI", 5);
        await memory.RememberFact("owner-ada", "Ada owns the repository", 5);
        await memory.RememberFact("lunch", "Lunch is at noon", 5);
        await memory.LinkEntities("pr-42", "in", "repo-main");
        await memory.LinkEntities("repo-main", "owned_by", "owner-ada");

        var hits = await memory.Recall("pr-42", 5);

        Assert.Contains(hits, static hit => hit.Text.Contains("PR 42 failed CI", StringComparison.Ordinal));
        Assert.Contains(hits, static hit => hit.Text.Contains("Ada owns the repository", StringComparison.Ordinal));
        Assert.DoesNotContain(hits, static hit => hit.Text.Contains("Lunch is at noon", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AMemoryFactLivesInScopedMemoryAndIsRecalledOnce()
    {
        using var person = IntoChat.OS.Tests.TestEdge.Authority.Enter(IntoChat.OS.Tests.TestEdge.Authority.Person("facts", "facts", new BrainId("facts")));
        var memory = fixture.Runtime.Get<IMemory>(new NeuronId(FactsBrain, "ai.memory", "memory/bots/sync-testos"));

        var fact = await memory.RememberFact("deploy", "Rollout needs a confirmation", 7);
        var snapshot = await memory.Read();

        Assert.Single(snapshot.Facts);
        var hits = await memory.Recall("confirmation rollout", 5);
        Assert.Single(hits, hit => hit.Id == fact.Id);
    }
}
