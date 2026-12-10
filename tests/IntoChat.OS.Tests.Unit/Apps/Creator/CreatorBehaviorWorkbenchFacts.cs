using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using DigitalBrain.UI;
using DigitalBrain.Units;
using IntoChat.OS.Apps.Creator;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Apps.Social;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.OS.Apps.Tests.Unit.Creator;

public sealed class CreatorBehaviorWorkbenchFacts
{
    private static readonly BrainId Brain = new("local");

    private static TestOS CreateOs()
    {
        var config = new ConfigurationBuilder().Build();
        var services = new ServiceCollection();
        AppsModule.ConfigureServices(services, config);
        RoslynModule.ConfigureServices(services, config);
        services.RemoveAll<ISecretRedactor>();
        services.AddSingleton<ISecretRedactor>(NoopSecretRedactor.Instance);
        var provider = services.BuildServiceProvider();

        return TestOS.Local(o =>
        {
            o.DefaultBrain = Brain;
            o.Services = provider;
        })
        .RegisterCatalog()
        .Register(typeof(IntoChat.OS.Modules.UI.UiModule).Assembly, [typeof(IntoChat.OS.Modules.UI.UiModule)]);
    }

    private static async Task DispatchAsync<TSignal>(InstalledApp<CreatorApp> creator, TSignal signal) where TSignal : Signal
    {
        var alias = typeof(TSignal).GetCustomAttributes(typeof(SignalAttribute), false).Cast<SignalAttribute>().Single().Alias;
        await creator.Screen.Dispatch(new Command(".", alias, JsonSerializer.SerializeToElement(signal, JsonSerializerOptions.Web)));
        await creator.OS.Idle();
    }

    [Fact]
    public async Task CreatorRunScenarios_executes_feature_scenarios_deterministically_through_TestOS()
    {
        await using var os = CreateOs();
        using var person = os.Edge.Enter(TestCallers.Stand(os.Edge.Person("local", "local", Brain), DigitalBrain.Access.Standing.Owner));
        var creator = await os.Install<CreatorApp>();

        // Warm JIT/Roslyn/TestOS once before measuring scenario execution latency.
        await DispatchAsync(creator, new CreatorRunScenarios(CreatorBehaviorCatalog.DefaultRouterId));
        await DispatchAsync(creator, new CreatorRunScenarios(CreatorBehaviorCatalog.DefaultRouterId));

        var report = creator.App.State.LastScenarioRun;
        Assert.NotNull(report);
        Assert.True(report.Passed, report.Summary);
        Assert.Equal(3, report.TotalCount);
        Assert.Equal(3, report.PassedCount);
        Assert.True(report.ElapsedMs < 5000.0, $"Expected real TestOS scenario run < 5000ms, actual {report.ElapsedMs:0.0}ms.");
        Assert.All(report.Scenarios, sc => Assert.NotEmpty(sc.CausalTrace));
    }

    [Fact]
    public async Task CreatorRunScenarios_FailsWhenCSharpScriptDoesNotProduceExpectedOutcome()
    {
        await using var os = CreateOs();
        using var person = os.Edge.Enter(TestCallers.Stand(os.Edge.Person("local", "local", Brain), DigitalBrain.Access.Standing.Owner));
        var creator = await os.Install<CreatorApp>();

        const string noOpScript = """
            using DigitalBrain;
            using IntoChat.OS.Modules.Flutter.Conversations;

            await foreach (var _ in Brain.On<UserMessagePosted>(ct: ct)) { /* do nothing */ }
            """;

        await DispatchAsync(creator, new CreatorEditBehaviorScript(CreatorBehaviorCatalog.DefaultRouterId, noOpScript));
        await DispatchAsync(creator, new CreatorRunScenarios(CreatorBehaviorCatalog.DefaultRouterId));

        var report = creator.App.State.LastScenarioRun;
        Assert.NotNull(report);
        Assert.False(report.Passed);
        Assert.True(report.FailedCount > 0);
    }

    [Fact]
    public async Task CreatorHotMountBehavior_mounts_and_unmounts_on_IBehaviorHost()
    {
        await using var os = CreateOs();
        using var person = os.Edge.Enter(TestCallers.Stand(os.Edge.Person("local", "local", Brain), DigitalBrain.Access.Standing.Owner));
        var creator = await os.Install<CreatorApp>();

        await DispatchAsync(creator, new CreatorNewBehavior("custom/ping-reply", "custom"));
        await DispatchAsync(creator, new CreatorHotMountBehavior("custom/ping-reply", "custom"));

        var mountedEntry = Assert.Single(creator.App.State.Behaviors, b => b.ScriptId == "custom/ping-reply");
        Assert.True(mountedEntry.IsMounted, creator.App.State.Status);
        Assert.NotNull(mountedEntry.MountedSha256);

        var host = os.ForBrain(Brain).Get<IBehaviorHost>();
        var liveList = await host.ListMounted(TestContext.Current.CancellationToken);
        Assert.Contains(liveList, m => m.ScriptId == "custom/ping-reply" && m.Sha256 == mountedEntry.MountedSha256);

        await DispatchAsync(creator, new CreatorUnmountBehavior("custom/ping-reply"));

        var unmountedEntry = Assert.Single(creator.App.State.Behaviors, b => b.ScriptId == "custom/ping-reply");
        Assert.False(unmountedEntry.IsMounted);
        Assert.DoesNotContain(await host.ListMounted(TestContext.Current.CancellationToken), m => m.ScriptId == "custom/ping-reply");
    }

    [Fact]
    public void BuildExperienceBundle_AndWorkbenchPreview_MatchCanonicalExperienceBundleSha256()
    {
        var router = CreatorBehaviorCatalog.BuiltInBehaviors()[0];
        CreatorBehaviorEntry[] entries = [router];
        var expected = CreatorBehaviorCatalog.BuildExperienceBundle(
            publisher: "alice",
            slug: "standup-digest",
            version: "1.2.0",
            title: "Standup Digest",
            summary: "Daily standup summaries",
            entries: entries,
            requiredContracts: router.ScopedContracts);

        Assert.Equal(expected.ComputeSha256(), expected.Sha256);
        Assert.Equal(expected.Sha256, expected.Manifest.Sha256);

        var sheet = new CreatorShareSheetState(
            IsOpen: true,
            Step: 3,
            PublisherHandle: "alice",
            ExperienceId: "standup-digest",
            Title: "Standup Digest",
            Description: "Daily standup summaries",
            Version: "1.2.0",
            IncludedScriptIds: [router.ScriptId],
            RequiredRights: router.ScopedContracts);
        var state = new CreatorWorkspaceState
        {
            Behaviors = [router],
            SelectedBehaviorId = router.ScriptId,
            ShareSheet = sheet,
        };

        var preview = CreatorWorkbenchView.RenderWorkbench(state);
        var renderedText = string.Join('\n', AllStrings(preview));
        Assert.Contains($"Bundle SHA-256: {expected.Sha256[..16]}", renderedText, StringComparison.Ordinal);

        // Guarded empty publisher/experienceId never throws during Step 3 preview rendering.
        var blankState = state with
        {
            ShareSheet = sheet with { PublisherHandle = "", ExperienceId = "", Version = "" },
        };
        var blankPreview = CreatorWorkbenchView.RenderWorkbench(blankState);
        Assert.Contains("Bundle SHA-256:", string.Join('\n', AllStrings(blankPreview)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task PublishExperienceBundle_PublishesCanonicalSha256_ToMarketplaceAndPosts()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var os = CreateOs();
        using var person = os.Edge.Enter(TestCallers.Stand(os.Edge.Person("local", "local", Brain), DigitalBrain.Access.Standing.Owner));
        var creator = await os.Install<CreatorApp>();

        await DispatchAsync(creator, new CreatorOpenShareExperienceSheet(ExperienceId: "my-exp", Publisher: "local"));
        await DispatchAsync(creator, new CreatorPublishExperienceBundle(
            Handle: "local/my-exp",
            Title: "My Local Experience",
            Description: "Deterministic behavior pack",
            Version: "1.0.0",
            ScriptIds: [CreatorBehaviorCatalog.DefaultRouterId]));

        var sheet = creator.App.State.ShareSheet;
        Assert.Null(sheet.Error);
        Assert.False(string.IsNullOrWhiteSpace(sheet.PublishedDigest));
        Assert.StartsWith("Published Experience local/my-exp", creator.App.State.Status, StringComparison.Ordinal);

        var marketplace = os.Get<IMarketplace>(new NeuronId(new BrainId("system"), "apps.marketplace", "main"));
        var stored = await marketplace.ReadExperience("local/my-exp");
        Assert.NotNull(stored);
        Assert.Equal(stored!.ComputeSha256(), stored.Sha256);
        Assert.Equal(stored.Sha256, sheet.PublishedDigest);

        var posts = os.Get<IPosts>(NeuronId.Parse("local/social.posts/default"));
        var post = Assert.Single((await posts.Since(0, ct)).Posts);
        var manifestFile = Assert.Single(post.SharedApp!.Files, f => f.Path == "EXPERIENCE.txt");
        Assert.Contains($"Digest: {stored.Sha256}", manifestFile.Content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PublishExperienceBundle_SurfacesUpsertExperienceError_AndDoesNotReportPublished()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var os = CreateOs();
        using var person = os.Edge.Enter(TestCallers.Stand(os.Edge.Person("local", "local", Brain), DigitalBrain.Access.Standing.Owner));
        var creator = await os.Install<CreatorApp>();

        await DispatchAsync(creator, new CreatorOpenShareExperienceSheet(ExperienceId: "spoofed", Publisher: "bob"));
        await DispatchAsync(creator, new CreatorPublishExperienceBundle(
            Handle: "bob/spoofed",
            Title: "Spoofed Experience",
            Description: "Should be rejected by Marketplace",
            Version: "1.0.0",
            ScriptIds: [CreatorBehaviorCatalog.DefaultRouterId]));

        var sheet = creator.App.State.ShareSheet;
        Assert.True(sheet.IsOpen);
        Assert.Equal(3, sheet.Step);
        Assert.False(string.IsNullOrWhiteSpace(sheet.Error));
        Assert.Contains("bob", sheet.Error, StringComparison.OrdinalIgnoreCase);
        Assert.Null(sheet.PublishedDigest);
        Assert.StartsWith("Could not publish bob/spoofed:", creator.App.State.Status, StringComparison.Ordinal);

        var posts = os.Get<IPosts>(NeuronId.Parse("local/social.posts/default"));
        Assert.Empty((await posts.Since(0, ct)).Posts);
    }

    [Fact]
    public void MergeCatalog_PopulatesCSharpSourceFromMountedManifest_UnlessUnsavedEdits()
    {
        const string realSource = "// real mounted behavior source\nreturn;";
        var sha = CreatorBehaviorCatalog.ComputeSha256(realSource);
        var mounted = new BehaviorScriptManifest(
            ScriptId: "custom/live",
            Sha256: sha,
            ScopedContracts: ["IntoChat.OS.Modules.Flutter.Conversations.IConversation"],
            SubscribedSignals: ["conversation.user-message-posted"],
            Status: BehaviorMountStatus.Mounted,
            Cursors: [],
            ExperienceId: "custom",
            CSharpSource: realSource);

        var merged = CreatorBehaviorCatalog.MergeCatalog([], [mounted]);
        var entry = Assert.Single(merged, b => b.ScriptId == "custom/live");
        Assert.Equal("mounted", entry.Origin);
        Assert.True(entry.IsMounted);
        Assert.Equal(realSource, entry.CSharpSource);

        var unsavedDraft = entry with { CSharpSource = "// local unsaved edit", HasUnsavedEdits = true };
        var preserved = CreatorBehaviorCatalog.MergeCatalog([unsavedDraft], [mounted]);
        var kept = Assert.Single(preserved, b => b.ScriptId == "custom/live");
        Assert.Equal("// local unsaved edit", kept.CSharpSource);
    }

    [Fact]
    public async Task Creator_MarketplaceTab_BrowsesInstallsAndSyncsSkillIntoISkillRegistry()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var os = CreateOs();
        using var person = os.Edge.Enter(TestCallers.Stand(os.Edge.Person("local", "local", Brain), DigitalBrain.Access.Standing.Owner));
        var creator = await os.Install<CreatorApp>();

        // 1. Create a custom skill with a BDD .feature test and publish it to Marketplace.
        await DispatchAsync(creator, new CreatorNewBehavior("custom/pr-naming-guard", "pr-naming-guard"));
        const string featureSpec = """
            Feature: Explicit PR Variable Naming
              Scenario: PR review verifies explicit variable names
                Given a pull request is opened
                Then variable naming is checked
            """;
        const string csharpSkill = """
            using DigitalBrain;
            using IntoChat.OS.Modules.Flutter.Conversations;

            await foreach (var ev in Brain.On<UserMessagePosted>(ct: ct))
            {
                if (ev.Signal.Text == "ping") { }
            }
            """;
        await DispatchAsync(creator, new CreatorEditBehaviorFeature("custom/pr-naming-guard", featureSpec));
        await DispatchAsync(creator, new CreatorEditBehaviorScript("custom/pr-naming-guard", csharpSkill));
        await DispatchAsync(creator, new CreatorOpenShareExperienceSheet("pr-naming-guard", "local"));
        await DispatchAsync(creator, new CreatorPublishExperienceBundle(
            Handle: "local/pr-naming-guard",
            Title: "PR Naming Guard",
            Description: "Checks explicit variable and function names on PRs",
            Version: "1.0.0",
            ScriptIds: ["custom/pr-naming-guard"]));

        Assert.Null(creator.App.State.ShareSheet.Error);

        // 2. Switch Creator's left sidebar to Marketplace -> browse and select the published skill package.
        await DispatchAsync(creator, new CreatorSetSidebarTab("marketplace"));
        Assert.Equal("marketplace", creator.App.State.SidebarTab);
        Assert.Contains(creator.App.State.MarketplaceSkills, m => m.ExperienceId == "local/pr-naming-guard" && m.Title == "PR Naming Guard");

        await DispatchAsync(creator, new CreatorSelectMarketplaceSkill("local/pr-naming-guard"));
        Assert.NotNull(creator.App.State.SelectedMarketplaceSkill);
        var bundleSha = creator.App.State.SelectedMarketplaceSkill!.Sha256;

        // 3. Click Install -> opens inline approval -> confirm with SHA-256 -> mounts on IBehaviorHost AND syncs ISkill!
        await DispatchAsync(creator, new CreatorInstallMarketplaceSkill("local/pr-naming-guard"));
        Assert.Equal("local/pr-naming-guard", creator.App.State.PendingMarketplaceConsentId);

        await DispatchAsync(creator, new CreatorInstallMarketplaceSkill("local/pr-naming-guard", bundleSha));
        Assert.Null(creator.App.State.PendingMarketplaceConsentId);
        Assert.Equal("skills", creator.App.State.SidebarTab);
        Assert.Equal("custom/pr-naming-guard", creator.App.State.SelectedBehaviorId);

        var host = os.ForBrain(Brain).Get<IBehaviorHost>();
        Assert.Contains(await host.ListMounted(ct), m => m.ScriptId == "custom/pr-naming-guard");

        var skill = os.ForBrain(Brain).Get<IntoChat.OS.Modules.Behaviors.ISkill>("custom/pr-naming-guard");
        var snapshot = await skill.Read(ct);
        Assert.True(snapshot.Version >= 1);
        Assert.True(snapshot.IsMounted);
        Assert.Equal("PR Naming Guard", snapshot.Title);
        Assert.Contains("Explicit PR Variable Naming", snapshot.FeatureText, StringComparison.Ordinal);
        Assert.Contains("Brain.On<UserMessagePosted>", snapshot.CSharpSource, StringComparison.Ordinal);
    }

    private static IEnumerable<string> AllStrings(object? value) => value switch
    {
        null => [],
        string text => [text],
        System.Collections.IEnumerable items => items.Cast<object?>().SelectMany(AllStrings),
        Node or View => value.GetType().GetProperties()
            .Where(p => p.GetIndexParameters().Length == 0)
            .SelectMany(p => AllStrings(p.GetValue(value))),
        _ => [],
    };

    private sealed class NoopSecretRedactor : ISecretRedactor
    {
        public static NoopSecretRedactor Instance { get; } = new();

        public ValueTask<string?> Redact(string? text, CancellationToken cancellationToken)
            => ValueTask.FromResult(text);

        public ValueTask<int> TailLength(CancellationToken cancellationToken)
            => ValueTask.FromResult(0);
    }
}
