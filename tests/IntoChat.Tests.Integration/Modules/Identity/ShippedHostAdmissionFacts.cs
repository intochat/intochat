using DigitalBrain;
using IntoChat.Capabilities.Identity;
using IntoChat.Testing;
using IntoChat.Modules.Apps;
using IntoChat.Tests.Integration.Journeys;
using IntoChat.Tests.Support.Fakes;

namespace IntoChat.Tests.Integration.Modules.Identity;

// The ArtCraft engine and the installed-modules list keep no grant check of their own: the one grant admission path
// (GrantAccessAdmissionStage, which the AccessGate runs in the host grain on the silo and in TestOS) decides every app call.
// An app the brain granted nothing is refused, an empty grant list included; owner-declared grants admit only the named app;
// a studio of another brain is refused at the cross-brain wall.
public sealed class ShippedHostAdmissionFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [MemberData(nameof(NeuronRuntimeKinds.Both), MemberType = typeof(NeuronRuntimeKinds))]
    public async Task ShippedHostsEnforceExplicitGrantsAndCrossBrainIsolationForDataDoor(NeuronRuntimeKind kind)
    {
        await using var os = await Journey.Start(kind, f => f.Grants(), Ct);
        var ada = os.Person("ada");
        var bob = os.Person("bob");
        var store = os.Fake<InMemoryGrantStore>();

        var door = new NeuronId(ada.Brain, "ino.data", IData.DefaultKey);
        const string inline = "Pipeline: North: 100, South: 250";
        using (ada.EnterAsApp("data"))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => ada.Get<IData>(door).Query(inline));
        }
        store.Add(Grant.Tuple($"brain:{ada.Brain.Value}", $"app:{ada.Brain.Value}/apps/data", $"ino.data/{ada.Brain.Value}/{IData.DefaultKey}", GrantRelations.Run));
        using (ada.EnterAsApp("markdraw"))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => ada.Get<IData>(door).Query(inline));
        }
        using (ada.EnterAsApp("data"))
        {
            var answered = await ada.Get<IData>(door).Query(inline);
            Assert.True(answered.Ok, answered.Text);
            Assert.Equal(2, answered.Card!.ChartPoints!.Length);
        }

        // Cross-brain wall
        store.Add(Grant.Tuple($"brain:{bob.Brain.Value}", $"app:{bob.Brain.Value}/apps/data", $"ino.data/{bob.Brain.Value}/{IData.DefaultKey}", GrantRelations.Run));
        using (bob.EnterAsApp("data"))
        {
            await Assert.ThrowsAnyAsync<UnauthorizedAccessException>(() => bob.Get<IData>(door).Query(inline));
        }
    }
}
