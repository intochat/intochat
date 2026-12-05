using IntoChat.OS.Tests;
using DigitalBrain.Testing;
using IntoChat.OS.Modules.Identity.Contracts.Handles;

namespace IntoChat.OS.Authority.Tests.Flows;

public sealed class HandleFlowFacts(IdentityFixture fixture) : IClassFixture<IdentityFixture>
{
    public static TheoryData<NeuronRuntimeKind> Kinds => IdentityFixture.Kinds;

    [Theory, MemberData(nameof(Kinds))]
    public async Task AHandleClaimedInOneBrainResolvesFromAnother(NeuronRuntimeKind kind)
    {
        var runtime = await fixture.Runtime(kind);
        var handle = IHandleDirectory.Normalize("alice-" + kind.ToString().ToLowerInvariant());
        var id = runtime.Id(IHandleDirectory.TypeName, "handles/" + handle);

        var claimer = runtime.Get<IHandleDirectory>(id);
        using (runtime.Edge.Enter(runtime.Edge.Person("alice", "alice", new DigitalBrain.BrainId("brain-alice"))))
        {
            Assert.True(await claimer.Claim("brain-alice"));
        }

        using (runtime.Edge.Enter(runtime.Edge.Person("bob", "bob", new DigitalBrain.BrainId("brain-bob"))))
        {
            Assert.False(await claimer.Claim("brain-bob"));
        }

        using var person = runtime.As(Who.Person);
        var resolver = runtime.Get<IHandleDirectory>(id);
        Assert.Equal("brain-alice", await resolver.Resolve());
    }
}
