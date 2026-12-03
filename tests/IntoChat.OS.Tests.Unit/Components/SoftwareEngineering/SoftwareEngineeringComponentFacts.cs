using System.Text.Json;
using DigitalBrain.Invocation;
using DigitalBrain.Testing;
using DigitalBrain.UI;
using IntoChat.OS.Apps.Ino;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Linear;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using IntoChat.OS.Modules.RelateDb;
using IntoChat.OS.Modules.UI;
using IntoChat.SoftwareEngineering;
using IntoChat.SoftwareEngineering.Contracts;
using IntoChat.SoftwareEngineering.Screens;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit.Components.SoftwareEngineering;

public sealed class SoftwareEngineeringComponentFacts
{
    private static void ConfigureScreenBaseline(TestOS os)
    {
        os.RegisterCatalog();
        os.Register(typeof(UiModule).Assembly);
        os.Register(typeof(SoftwareEngineeringModule).Assembly);
    }

    public static IEnumerable<TheoryDataRow<ScreenOperationCase>> ArchitectWorkbenchOperations
        => ScreenBaseline.Cases(typeof(ArchitectWorkbenchScreen), ConfigureScreenBaseline);

    public static IEnumerable<TheoryDataRow<ScreenOperationCase>> ScrumBoardOperations
        => ScreenBaseline.Cases(typeof(ScrumBoardScreen), ConfigureScreenBaseline);

    public static IEnumerable<TheoryDataRow<ScreenOperationCase>> DeveloperWorkbenchOperations
        => ScreenBaseline.Cases(typeof(DeveloperWorkbenchScreen), ConfigureScreenBaseline);

    public static IEnumerable<TheoryDataRow<ScreenOperationCase>> QaWorkbenchOperations
        => ScreenBaseline.Cases(typeof(QaWorkbenchScreen), ConfigureScreenBaseline);

    [Theory, MemberData(nameof(ArchitectWorkbenchOperations))]
    public Task ArchitectWorkbenchScreenBaseline(ScreenOperationCase operation) => ScreenBaseline.RunAsync(operation);

    [Theory, MemberData(nameof(ScrumBoardOperations))]
    public Task ScrumBoardScreenBaseline(ScreenOperationCase operation) => ScreenBaseline.RunAsync(operation);

    [Theory, MemberData(nameof(DeveloperWorkbenchOperations))]
    public Task DeveloperWorkbenchScreenBaseline(ScreenOperationCase operation) => ScreenBaseline.RunAsync(operation);

    [Theory, MemberData(nameof(QaWorkbenchOperations))]
    public Task QaWorkbenchScreenBaseline(ScreenOperationCase operation) => ScreenBaseline.RunAsync(operation);

    [Fact]
    public void SoftwareEngineeringModule_registers_compiled_apps_and_shipped_experience()
    {
        var services = new ServiceCollection();
        SoftwareEngineeringModule.ConfigureServices(services, new ConfigurationBuilder().Build());
        using var sp = services.BuildServiceProvider();

        var appRegistrations = sp.GetServices<CompiledAppsRegistration>().ToArray();
        Assert.Contains(appRegistrations, r => r.Assembly == typeof(SoftwareEngineeringModule).Assembly);

        var expRegistrations = sp.GetServices<ShippedExperienceRegistration>().ToArray();
        Assert.Contains(expRegistrations, r => r.Bundle.Manifest.ExperienceId == SweExperienceDefaults.ExperienceId);
    }

    [Fact]
    public async Task FeatureCatalog_excludes_swe_screens_from_BootSet_and_Listings_while_keeping_Find_compiled()
    {
        var services = new ServiceCollection();
        SoftwareEngineeringModule.ConfigureServices(services, new ConfigurationBuilder().Build());
        using var sp = services.BuildServiceProvider();

        var catalog = FeatureCatalog.From(sp);
        var bootSet = await catalog.BootSet();
        var listings = await catalog.Listings();

        foreach (var screenKey in SoftwareEngineeringExperience.ScreenAppKeys)
        {
            Assert.DoesNotContain(bootSet, item => string.Equals(item.Name, screenKey, StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(listings, item => string.Equals(item.Name, screenKey, StringComparison.OrdinalIgnoreCase));

            var found = await catalog.Find(ShippedApps.Publisher, screenKey);
            Assert.NotNull(found);
            Assert.Equal(screenKey, found!.Name);
            Assert.False(string.IsNullOrWhiteSpace(found.CompiledType));
        }
    }

    [Fact]
    public void SoftwareEngineeringExperience_bundle_compiles_all_5_scripts_has_null_dock_on_4_screens_and_embeds_3_features()
    {
        // Ensure referenced runtime contract assemblies are loaded in the default context prior to dynamic script compilation.
        _ = typeof(UiModule).Assembly;
        _ = typeof(IRelateGraph).Assembly;
        _ = typeof(ILinearTeam).Assembly;
        _ = typeof(IMemory).Assembly;
        _ = typeof(IExperienceStore).Assembly;
        _ = typeof(SoftwareEngineeringModule).Assembly;

        var bundle = SoftwareEngineeringExperience.ToExperienceBundle();
        Assert.Equal("into-chat/software-engineering", bundle.Manifest.ExperienceId);
        Assert.Equal(64, bundle.Sha256.Length);
        Assert.Equal(bundle.Sha256, bundle.ComputeSha256());

        string[] expectedScreens = ["swe-board", "swe-arch", "swe-dev", "swe-qa"];
        Assert.Equal(expectedScreens, bundle.ScreenAppKeys);

        AppBundle[] roleBundles =
        [
            ScrumBoardScreen.Bundle,
            ArchitectWorkbenchScreen.Bundle,
            DeveloperWorkbenchScreen.Bundle,
            QaWorkbenchScreen.Bundle,
        ];
        foreach (var appBundle in roleBundles)
        {
            Assert.Null(appBundle.Manifest.Dock);
            Assert.False(appBundle.Manifest.Studio);
            Assert.Equal(AppLaunch.Maximized, appBundle.Manifest.Launch);
        }

        Assert.Equal(3, bundle.FeatureFiles.Length);
        string[] expectedFeatures = ["swe-intake.feature", "swe-delivery.feature", "swe-qa-release.feature"];
        Assert.Equal(expectedFeatures, bundle.FeatureFiles.Select(static f => f.Path));
        foreach (var feature in bundle.FeatureFiles)
        {
            Assert.NotNull(SoftwareEngineeringExperience.TryReadEmbeddedResource(feature.Path));
            Assert.Contains("Feature:", feature.Content, StringComparison.Ordinal);
            Assert.Contains("Scenario:", feature.Content, StringComparison.Ordinal);
        }

        Assert.Equal(5, bundle.Scripts.Length);
        string[] expectedScriptIds = ["swe/intake", "swe/architect", "swe/scrum-master", "swe/developer", "swe/qa-release"];
        Assert.Equal(expectedScriptIds, bundle.Scripts.Select(static s => s.ScriptId));

        foreach (var script in bundle.Scripts)
        {
            Assert.False(string.IsNullOrWhiteSpace(script.Source));
            Assert.DoesNotContain("FallbackBehavior", script.Source, StringComparison.Ordinal);

            var compiled = AppPackageCompiler.Shared.CompileBehaviorScript(script.ScriptId, script.Source);
            Assert.True(
                compiled.Succeeded && compiled.Errors.Length == 0,
                $"Expected '{script.ScriptId}' to compile with 0 errors, got: {string.Join("; ", compiled.Errors)}");
            Assert.NotEmpty(compiled.AssemblyBytes);
            Assert.NotEmpty(compiled.Capabilities.SubscribedSignals);
        }
    }

    [Fact]
    public void InoArcSidebar_keeps_fresh_brain_clean_and_renders_SoftwareEngineering_hub_and_pr_rooms_when_active()
    {
        var now = new DateTimeOffset(2026, 12, 2, 16, 0, 0, TimeSpan.Zero);
        var mainEntry = new ThreadEntry("main", "Ino", now, Archived: false, Preview: "Ready");
        var freshShelf = new ThreadShelf(
            Favourites: [],
            Pinned: [mainEntry],
            Folders: [],
            Entries: [mainEntry],
            TotalUnread: 0);

        var freshNode = InoArcSidebar.RenderSidebar(
            new InoAppState(),
            freshShelf,
            archived: null,
            currentId: "main",
            hostBrainId: "owner");
        var freshJson = JsonSerializer.Serialize(freshNode, RuntimeProtocol.OptionsFor(typeof(Node)));

        Assert.DoesNotContain(InoArcSidebar.SweExperienceHubTitle, freshJson, StringComparison.Ordinal);
        Assert.DoesNotContain(InoArcSidebar.OpenSweBoardKey, freshJson, StringComparison.Ordinal);
        Assert.DoesNotContain(InoArcSidebar.SweHubBoardKey, freshJson, StringComparison.Ordinal);

        var activePrRoom = new ThreadEntry("pr-42-review", "#pr-42-review", now.AddMinutes(-2), Archived: false, Kind: ThreadKind.Squad);
        var archivedPrRoom = new ThreadEntry("pr-41-review", "#pr-41-review", now.AddHours(-1), Archived: true, Kind: ThreadKind.Squad);
        var sweShelf = new ThreadShelf(
            Favourites: [],
            Pinned: [mainEntry],
            Folders: [InoArcSidebar.SweExperienceHubTitle],
            Entries: [mainEntry, activePrRoom, archivedPrRoom],
            TotalUnread: 0);
        var sweState = new InoAppState(
            "main",
            "Ino",
            "Ready",
            "idle",
            [],
            GrantSummaries: ["software-engineering"])
        {
            HistoryOpen = true,
        };

        var activeNode = InoArcSidebar.RenderSidebar(
            sweState,
            sweShelf,
            archived: new ThreadPage([archivedPrRoom], 1),
            currentId: "main",
            hostBrainId: "owner");
        var activeJson = JsonSerializer.Serialize(activeNode, RuntimeProtocol.OptionsFor(typeof(Node)));

        Assert.Contains(InoArcSidebar.SweExperienceHubTitle, activeJson, StringComparison.Ordinal);
        Assert.Contains(InoArcSidebar.OpenSweBoardKey, activeJson, StringComparison.Ordinal);
        Assert.Contains("Team Board", activeJson, StringComparison.Ordinal);
        Assert.Contains("@architect", activeJson, StringComparison.Ordinal);
        Assert.Contains("@scrum-master", activeJson, StringComparison.Ordinal);
        Assert.Contains("@developer", activeJson, StringComparison.Ordinal);
        Assert.Contains("@qa", activeJson, StringComparison.Ordinal);
        Assert.Contains("session-swe-pr-pr-42-review", activeJson, StringComparison.Ordinal);
        Assert.DoesNotContain("session-swe-pr-pr-41-review", activeJson, StringComparison.Ordinal);
        Assert.Contains("ino:archived:pr-41-review", activeJson, StringComparison.Ordinal);
    }
}
