using DigitalBrain;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Testing;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Tests.Integration.Journeys;
using IntoChat.OS.Tests.Support.Fakes;
using Xunit;

namespace IntoChat.OS.Tests.Integration.Modules.Identity;

// The ArtCraft engine and the installed-modules list keep no grant check of their own: the one grant admission path
// (GrantAccessAdmissionStage, which the AccessGate runs in the host grain on the silo and in TestOS) decides every app call.
// An app the brain granted nothing is refused, an empty grant list included; owner-declared grants admit only the named app;
// a studio of another brain is refused at the cross-brain wall.
public sealed class ShippedHostAdmissionFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static NeuronId Engine(BrainId brain) => new(brain, "apps.artcraft-engine", "apps/artcraft-engine");
    private static NeuronId InstalledModules(BrainId brain) => new(brain, "apps.installed-modules", "apps/installed-modules");

    [Theory]
    [MemberData(nameof(NeuronRuntimeKinds.Both), MemberType = typeof(NeuronRuntimeKinds))]
    public async Task AnAppWithNoGrantIsRefusedTheArtCraftEngineAndTheShippedStudioIsAdmitted(NeuronRuntimeKind kind)
    {
        await using var os = await Journey.Start(kind, f => f.Grants(), Ct);
        var ada = os.Person("ada");

        // The brain holds no grant at all: the grant filter refuses, it does not fall back to letting a shipped studio in.
        foreach (var app in new[] { "bookmarks", ShippedApps.PhotoCraft })
        {
            using (ada.EnterAsApp(app))
            {
                var denied = await Assert.ThrowsAsync<UnauthorizedAccessException>(
                    () => ada.Get<IArtCraftEngine>(Engine(ada.Brain)).Execute(ShippedApps.PhotoCraft, "remove background", null, "/work/a.png", "mcp"));
                Assert.Contains("requires a valid grant", denied.Message, StringComparison.OrdinalIgnoreCase);
            }
        }

        var store = os.Fake<InMemoryGrantStore>();
        store.Add(Grant.Tuple(
            $"brain:{ada.Brain.Value}",
            $"app:{ada.Brain.Value}/apps/{ShippedApps.PhotoCraft}",
            $"apps.artcraft-engine/{ada.Brain.Value}/apps/artcraft-engine",
            GrantRelations.Run));

        using (ada.EnterAsApp("bookmarks"))
        {
            var denied = await Assert.ThrowsAsync<UnauthorizedAccessException>(
                () => ada.Get<IArtCraftEngine>(Engine(ada.Brain)).Execute(ShippedApps.PhotoCraft, "remove background", null, "/work/a.png", "mcp"));
            Assert.Contains("requires a valid grant", denied.Message, StringComparison.OrdinalIgnoreCase);
        }

        using (ada.EnterAsApp(ShippedApps.PhotoCraft))
        {
            var result = await ada.Get<IArtCraftEngine>(Engine(ada.Brain)).Execute(ShippedApps.PhotoCraft, "remove background", null, "/work/a.png", "mcp");
            // Admitted: the engine ran the command's resolution; no studio server is hosted here, so the result says it did not run.
            Assert.Equal("layer.removeBackground", result.CommandId);
            Assert.False(result.IsValidCommand);
        }
    }

    [Theory]
    [MemberData(nameof(NeuronRuntimeKinds.Both), MemberType = typeof(NeuronRuntimeKinds))]
    public async Task AnAppWithNoGrantIsRefusedTheInstalledModulesAndSettingsIsAdmitted(NeuronRuntimeKind kind)
    {
        await using var os = await Journey.Start(kind, f => f.Grants(), Ct);
        var ada = os.Person("ada");

        foreach (var app in new[] { "bookmarks", ShippedApps.Settings })
        {
            using (ada.EnterAsApp(app))
            {
                var denied = await Assert.ThrowsAsync<UnauthorizedAccessException>(
                    () => ada.Get<IInstalledModules>(InstalledModules(ada.Brain)).List());
                Assert.Contains("requires a valid grant", denied.Message, StringComparison.OrdinalIgnoreCase);
            }
        }

        var store = os.Fake<InMemoryGrantStore>();
        store.Add(Grant.Tuple(
            $"brain:{ada.Brain.Value}",
            $"app:{ada.Brain.Value}/apps/{ShippedApps.Settings}",
            $"apps.installed-modules/{ada.Brain.Value}/apps/installed-modules",
            GrantRelations.Run));

        using (ada.EnterAsApp("bookmarks"))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => ada.Get<IInstalledModules>(InstalledModules(ada.Brain)).List());
        }

        using (ada.EnterAsApp(ShippedApps.Settings))
        {
            Assert.NotEmpty(await ada.Get<IInstalledModules>(InstalledModules(ada.Brain)).List());
        }
    }

    // Data Studio queries through the data door (IData, ino/data) on its shipped grant, not through its workspace-files slot.
    [Theory]
    [MemberData(nameof(NeuronRuntimeKinds.Both), MemberType = typeof(NeuronRuntimeKinds))]
    public async Task DataStudioReachesTheDataDoorOnlyByItsShippedGrant(NeuronRuntimeKind kind)
    {
        await using var os = await Journey.Start(kind, f => f.Grants(), Ct);
        var ada = os.Person("ada");
        var door = new NeuronId(ada.Brain, "ino.data", IData.DefaultKey);
        const string inline = "Pipeline: North: 100, South: 250";

        using (ada.EnterAsApp("data"))
        {
            var denied = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => ada.Get<IData>(door).Query(inline));
            Assert.Contains("requires a valid grant", denied.Message, StringComparison.OrdinalIgnoreCase);
        }

        var store = os.Fake<InMemoryGrantStore>();
        store.Add(Grant.Tuple(
            $"brain:{ada.Brain.Value}",
            $"app:{ada.Brain.Value}/apps/data",
            $"ino.data/{ada.Brain.Value}/{IData.DefaultKey}",
            GrantRelations.Run));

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
    }

    [Theory]
    [MemberData(nameof(NeuronRuntimeKinds.Both), MemberType = typeof(NeuronRuntimeKinds))]
    public async Task AStudioOfAnotherBrainIsRefusedTheEngine(NeuronRuntimeKind kind)
    {
        await using var os = await Journey.Start(kind, f => f.Grants(), Ct);
        var ada = os.Person("ada");
        var bob = os.Person("bob");
        var store = os.Fake<InMemoryGrantStore>();
        store.Add(Grant.Tuple(
            $"brain:{bob.Brain.Value}",
            $"app:{bob.Brain.Value}/apps/{ShippedApps.PhotoCraft}",
            $"apps.artcraft-engine/{bob.Brain.Value}/apps/artcraft-engine",
            GrantRelations.Run));

        using (bob.EnterAsApp(ShippedApps.PhotoCraft))
        {
            await Assert.ThrowsAnyAsync<UnauthorizedAccessException>(
                () => bob.Get<IArtCraftEngine>(Engine(ada.Brain)).Execute(ShippedApps.PhotoCraft, "remove background", null, "/work/a.png", "mcp"));
        }
    }
}
