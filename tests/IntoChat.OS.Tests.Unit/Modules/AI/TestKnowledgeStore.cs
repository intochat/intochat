using DigitalBrain;
using DigitalBrain.Testing;
using IntoChat.OS.Modules.AI.Memory;

namespace IntoChat.OS.Tests.Unit.Modules.AI;

// One real KnowledgeStoreNeuron on its own TestOS, called as a person of its brain: for facts about the store alone.
internal sealed class TestKnowledgeStore : IAsyncDisposable
{
    private static readonly BrainId Brain = new("knowledge-harness");
    private readonly TestOS _os = TestOS.Local().Register<KnowledgeStoreNeuron>();
    private readonly IDisposable _caller;

    public TestKnowledgeStore(string key = "harness")
    {
        _caller = _os.Edge.Enter(_os.Edge.Person("tester", "tester", Brain));
        Store = _os.Get<IKnowledgeStore>(new NeuronId(Brain, "ai.knowledge-store", key));
    }

    public IKnowledgeStore Store { get; }

    public async ValueTask DisposeAsync()
    {
        _caller.Dispose();
        await _os.DisposeAsync();
    }
}
