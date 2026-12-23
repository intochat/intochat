using IntoChat.Capabilities.Identity;
using IntoChat.Modules.AI.Memory;
using IntoChat.Testing;
using IntoChat.Tests.Integration.Journeys;
using IntoChat.Tests.Support.Fakes;

namespace IntoChat.Tests.Integration.Modules.Identity;

// The installed-modules list keeps no grant check of its own: the one grant admission path
// (GrantAccessAdmissionStage, which the AccessGate runs in the host grain on the silo and in TestOS) decides every app call.
// An app the brain granted nothing is refused, an empty grant list included; owner-declared grants admit only the named app;
// an app of another brain is refused at the cross-brain wall.
public sealed class ShippedHostAdmissionFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [MemberData(nameof(NeuronRuntimeKinds.Both), MemberType = typeof(NeuronRuntimeKinds))]
    public async Task ShippedHostsEnforceExplicitGrantsAndCrossBrainIsolationForBrainMemoryDoor(NeuronRuntimeKind kind)
    {
        await using var os = await Journey.Start(kind, f => f.Grants(), Ct);
        var ada = os.Person("ada");
        var bob = os.Person("bob");
        var store = os.Fake<InMemoryGrantStore>();

        var door = new NeuronId(ada.Brain, IBrainMemory.NeuronType, IBrainMemory.DefaultKey);
        var dataKey = IntoChat.Host.Primitives.AppRef.Of(ada.Brain, "data").Key;
        var markdrawKey = IntoChat.Host.Primitives.AppRef.Of(ada.Brain, "markdraw").Key;
        var bobDataKey = IntoChat.Host.Primitives.AppRef.Of(bob.Brain, "data").Key;
        using (ada.EnterAsApp(dataKey))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => ada.Get<IBrainMemory>(door).SearchMemory("pipeline", ct: Ct));
        }
        store.Add(Grant.Tuple($"brain:{ada.Brain.Value}", $"app:{dataKey}", $"{IBrainMemory.NeuronType}/{ada.Brain.Value}/{IBrainMemory.DefaultKey}", GrantRelations.Run));
        using (ada.EnterAsApp(markdrawKey))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => ada.Get<IBrainMemory>(door).SearchMemory("pipeline", ct: Ct));
        }
        using (ada.EnterAsApp(dataKey))
        {
            var hits = await ada.Get<IBrainMemory>(door).SearchMemory("pipeline", ct: Ct);
            Assert.NotNull(hits);
        }

        // Cross-brain wall
        store.Add(Grant.Tuple($"brain:{bob.Brain.Value}", $"app:{bobDataKey}", $"{IBrainMemory.NeuronType}/{bob.Brain.Value}/{IBrainMemory.DefaultKey}", GrantRelations.Run));
        using (bob.EnterAsApp(bobDataKey))
        {
            await Assert.ThrowsAnyAsync<UnauthorizedAccessException>(() => bob.Get<IBrainMemory>(door).SearchMemory("pipeline", ct: Ct));
        }
    }
}
