using System.Reflection;
using System.Runtime.CompilerServices;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Testing;
using IntoChat.CreativeStudio.Screens;
using IntoChat.OS.Apps;
using IntoChat.OS.Apps.Ino;
using IntoChat.OS.Apps.Settings;
using IntoChat.OS.Apps.Usage;
using IntoChat.OS.Modules.ArtCraft;
using IntoChat.OS.Tests.Support;
using IntoChat.OS.UI;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;

namespace IntoChat.OS.Modules.Apps.Tests.Unit;

// The owner's dogfood defects, each pinned so it cannot come back: what a guest and a cloud user find in All Apps, every Craft
// studio page and its real 404s, Usage folded into Settings > Billing & Usage, the friend @handle entry Chat's Add Friend opens,
// and the chrome strings people read. The vault, guest tables, Postgres DDL and parameterless open each have their own facts
// (GuestSecretVaultFacts, GuestTablesFacts, the live Postgres TableStore fact, AppOpenFacts); this class covers what spans apps.
public sealed class CloudProductReadinessGauntletFacts : IDisposable
{
    private const string Guest = "try-0123456789abcdef0123456789abcdef";
    private static readonly string[] DevAndToyApps = ["creator", "orleans", "aspire", "devui", "widgetbook", "gallery", "calculator"];
    private static readonly string[] CoreApps = ["ino", "settings", "tasks"];
    private static EdgeAuthority Edge => IntoChat.OS.Tests.TestEdge.Authority;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly string webRoot = Path.Combine(Path.GetTempPath(), "readiness-gauntlet-" + Guid.NewGuid().ToString("N"));

    public static TheoryData<string> Studios => [.. ArtCraftCatalog.All.Select(static s => s.Id)];

    public void Dispose()
    {
        if (Directory.Exists(webRoot)) { Directory.Delete(webRoot, recursive: true); }
    }

    [Theory]
    [InlineData("guest")]
    [InlineData("cloud")]
    public async Task AllAppsListsEveryStudioAndTheCoreAppsAndNoDeveloperToyOrFoldedApp(string who)
    {
        var tiles = who == "guest"
            ? await List(Guest, Edge.Guest(Guest, Guest, new BrainId(Guest)), new() { ["IntoChatOS:Topology"] = "cloud" })
            : await List("alice", Edge.Person("alice", "alice", new BrainId("alice")), new() { ["IntoChatOS:Topology"] = "cloud" });
        var ids = tiles.Select(static t => t.Id).ToHashSet(StringComparer.Ordinal);

        Assert.Equal(17, ArtCraftCatalog.All.Count);
        Assert.Contains("creative-studio", ids);
        Assert.Contains("marketplace", ids);
        Assert.Contains("friends", ids);
        Assert.All(CoreApps, app => Assert.Contains(app, ids));
        Assert.All(DevAndToyApps, app => Assert.DoesNotContain(app, ids));
        Assert.DoesNotContain("usage", ids);
        Assert.Equal("Chat", Assert.Single(tiles, static t => t.Id == "ino").Title);
    }

    [Fact]
    public void UsageIsFoldedIntoBillingAndStillOpensById()
    {
        var local = new AppVisibilityPolicy();
        var owner = Edge.Person("local", "local", new BrainId("local"));

        Assert.False(local.Visible("usage", "System", owner, "local"));
        Assert.Equal("app.usage", typeof(UsageApp).GetCustomAttribute<ScreenAttribute>()!.Alias);
        Assert.Equal(SettingsWorkspaceAndSystemView.UsageDetailsUri, AppSignals.OpenApp("usage").Arg);
        Assert.Equal("Billing & Usage", Assert.Single(SettingsApp.SearchIndex, static e => e.SectionId == "billing").Title);
        Assert.Equal("billing", SettingsAppState.NormalizeSection("compute"));
    }

    // The shell's intent gate admits a folded app by id; its mirror must list exactly the server's folded apps.
    [Fact]
    public void TheShellsFoldedAppsMirrorTheServersFoldedApps()
    {
        var mirror = File.ReadAllText(Assert.Single(Directory.EnumerateFiles(Path.Combine(TestHome.RepoRoot(), "ui", "lib"), "folded_apps.dart", SearchOption.AllDirectories)));
        var listed = System.Text.RegularExpressions.Regex.Match(mirror, @"foldedApps = \{(?<ids>[^}]*)\}").Groups["ids"].Value
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(static id => id.Trim('\'')).Order().ToArray();

        Assert.Equal(AppVisibilityPolicy.FoldedApps.Order().ToArray(), listed);
    }

    [Fact]
    public void ChatsAddFriendLandsOnTheTeamSectionThatTakesAnAtHandleAndAFriendCode()
    {
        Assert.Equal("team", SettingsAppState.NormalizeSection("friends"));
        Assert.Equal("Friends & Rooms", InoArcSidebar.FriendsSectionTitle);
        Assert.Equal("app.ino", typeof(InoApp).GetCustomAttribute<ScreenAttribute>()!.Alias);
        Assert.Equal("Chat", typeof(InoApp).GetCustomAttribute<ScreenAttribute>()!.Title);
        Assert.NotEqual(SettingsControls.FriendHandle, SettingsControls.FriendRedeem);
    }

    [Theory]
    [InlineData("try-4f2a", ActorDisplay.Guest)]
    [InlineData("ino", ActorDisplay.Ino)]
    [InlineData("app.ino", ActorDisplay.Ino)]
    [InlineData("owner", ActorDisplay.You)]
    public void PeopleAreShownByNameNeverByARawPrincipal(string principal, string shown)
        => Assert.Equal(shown, ActorDisplay.Name(principal));

    [Theory]
    [InlineData("Claude 4.5 Sonnet")]
    [InlineData("Creator ↗")]
    public void NoMockModelOrDeveloperLinkShipsInAppsOrTheShell(string text)
    {
        var root = TestHome.RepoRoot();
        static string ProjectDir(string project) => Path.GetDirectoryName(IntoChat.OS.Aspire.Hosting.Tests.Unit.DeploymentSnapshot.ProjectPath(project))!;
        var offenders = new[] { (ProjectDir("IntoChat.OS.Apps"), "*.cs"), (ProjectDir("IntoChat.OS.UI"), "*.cs"), (Path.Combine(root, "ui", "lib"), "*.dart") }
            .SelectMany(scan => Directory.EnumerateFiles(scan.Item1, scan.Item2, SearchOption.AllDirectories))
            .Where(file => File.ReadAllText(file).Contains(text, StringComparison.Ordinal))
            .Select(file => Path.GetRelativePath(root, file))
            .ToArray();

        Assert.Empty(offenders);
    }

    [Theory]
    [MemberData(nameof(Studios))]
    public async Task EveryStudioPageCarriesItsBaseAndTheVfsBridge(string studio)
    {
        var context = Context();
        var body = await Execute(await ArtCraftWebEndpoints.ServeStudioPageAsync(studio, context, new Env(webRoot), Ct), context);

        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
        Assert.StartsWith("text/html", context.Response.ContentType, StringComparison.Ordinal);
        Assert.Contains("data-artcraft-vfs-bridge", body, StringComparison.Ordinal);
        // The hub routes a bare open to itself; every studio's page is based at its own folder.
        Assert.Contains($"<base href=\"/artcraft/{studio}/\">", body, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Studios))]
    public async Task EveryStudioAnswersAMissingModuleWithA404NeverThePage(string studio)
    {
        foreach (var asset in new[] { "app/missing-module.js", "missing_bg.wasm" })
        {
            var context = Context();
            await Execute(await ArtCraftWebEndpoints.ServeStudioAssetAsync(studio, asset, context, new Env(webRoot), Ct), context);

            Assert.Equal(StatusCodes.Status404NotFound, context.Response.StatusCode);
            Assert.DoesNotContain("text/html", context.Response.ContentType ?? "", StringComparison.Ordinal);
        }
    }

    private static DefaultHttpContext Context()
    {
        var context = new DefaultHttpContext { RequestServices = new ServiceCollection().AddLogging().BuildServiceProvider() };
        context.Response.Body = new MemoryStream();
        return context;
    }

    private static async Task<string> Execute(IResult result, HttpContext context)
    {
        await result.ExecuteAsync(context);
        context.Response.Body.Position = 0;
        return await new StreamReader(context.Response.Body).ReadToEndAsync(Ct);
    }

    private static async Task<AppTile[]> List(string brain, Caller caller, Dictionary<string, string?> settings)
    {
        using var entered = Edge.Enter(caller);
        RuntimeHelpers.RunModuleConstructor(typeof(SettingsApp).Assembly.ManifestModule.ModuleHandle);
        RuntimeHelpers.RunModuleConstructor(typeof(CreativeStudioApp).Assembly.ManifestModule.ModuleHandle);
        RuntimeHelpers.RunModuleConstructor(typeof(AppsModule).Assembly.ManifestModule.ModuleHandle);
        RuntimeHelpers.RunModuleConstructor(typeof(IntoChat.Aspire.Screens.AspireApp).Assembly.ManifestModule.ModuleHandle);

        var sp = new ServiceCollection()
            .AddSingleton(new FeatureCatalog([typeof(AppsModule).Assembly, typeof(SettingsApp).Assembly, typeof(CreativeStudioApp).Assembly]))
            .AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(settings).Build())
            .BuildServiceProvider();
        await using var os = TestOS.Local(o => o.Services = sp);
        os.Register<InstalledAppsNeuron>();
        return await os.Get<IInstalledApps>(new NeuronId(new BrainId(brain), "apps.installed", IInstalledApps.DefaultKey)).List();
    }

    private sealed class Env(string webRoot) : IWebHostEnvironment
    {
        public string WebRootPath { get; set; } = webRoot;
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string ApplicationName { get; set; } = "tests";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public string ContentRootPath { get; set; } = webRoot;
        public string EnvironmentName { get; set; } = "Test";
    }
}
