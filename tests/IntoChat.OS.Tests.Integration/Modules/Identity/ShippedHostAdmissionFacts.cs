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
    public async Task ShippedHostsEnforceExplicitGrantsAndCrossBrainIsolationAcrossArtCraftInstalledModulesAndDataDoor(NeuronRuntimeKind kind)
    {
        await using var os = await Journey.Start(kind, f => f.Grants(), Ct);
        var ada = os.Person("ada");
        var bob = os.Person("bob");
        var store = os.Fake<InMemoryGrantStore>();

        // 1. ArtCraft engine admission
        foreach (var app in new[] { "bookmarks", ShippedApps.PhotoCraft })
        {
            using (ada.EnterAsApp(app))
            {
                var denied = await Assert.ThrowsAsync<UnauthorizedAccessException>(
                    () => ada.Get<IArtCraftEngine>(Engine(ada.Brain)).Execute(ShippedApps.PhotoCraft, "remove background", null, "/work/a.png", "mcp"));
                Assert.Contains("requires a valid grant", denied.Message, StringComparison.OrdinalIgnoreCase);
            }
        }

        store.Add(Grant.Tuple($"brain:{ada.Brain.Value}", $"app:{ada.Brain.Value}/apps/{ShippedApps.PhotoCraft}", $"apps.artcraft-engine/{ada.Brain.Value}/apps/artcraft-engine", GrantRelations.Run));
        using (ada.EnterAsApp("bookmarks"))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => ada.Get<IArtCraftEngine>(Engine(ada.Brain)).Execute(ShippedApps.PhotoCraft, "remove background", null, "/work/a.png", "mcp"));
        }
        using (ada.EnterAsApp(ShippedApps.PhotoCraft))
        {
            var result = await ada.Get<IArtCraftEngine>(Engine(ada.Brain)).Execute(ShippedApps.PhotoCraft, "remove background", null, "/work/a.png", "mcp");
            Assert.Equal("layer.removeBackground", result.CommandId);
            Assert.False(result.IsValidCommand);
        }

        // Cross-brain wall
        store.Add(Grant.Tuple($"brain:{bob.Brain.Value}", $"app:{bob.Brain.Value}/apps/{ShippedApps.PhotoCraft}", $"apps.artcraft-engine/{bob.Brain.Value}/apps/artcraft-engine", GrantRelations.Run));
        using (bob.EnterAsApp(ShippedApps.PhotoCraft))
        {
            await Assert.ThrowsAnyAsync<UnauthorizedAccessException>(() => bob.Get<IArtCraftEngine>(Engine(ada.Brain)).Execute(ShippedApps.PhotoCraft, "remove background", null, "/work/a.png", "mcp"));
        }

        // 2. Installed modules admission
        using (ada.EnterAsApp(ShippedApps.Settings))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => ada.Get<IInstalledModules>(InstalledModules(ada.Brain)).List());
        }
        store.Add(Grant.Tuple($"brain:{ada.Brain.Value}", $"app:{ada.Brain.Value}/apps/{ShippedApps.Settings}", $"apps.installed-modules/{ada.Brain.Value}/apps/installed-modules", GrantRelations.Run));
        using (ada.EnterAsApp("bookmarks"))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => ada.Get<IInstalledModules>(InstalledModules(ada.Brain)).List());
        }
        using (ada.EnterAsApp(ShippedApps.Settings))
        {
            Assert.NotEmpty(await ada.Get<IInstalledModules>(InstalledModules(ada.Brain)).List());
        }

        // 3. Data Studio -> IData door admission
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
    }
}
