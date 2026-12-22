using System.Runtime.CompilerServices;
using DigitalBrain;
using IntoChat.OS.Access;
using IntoChat.OS.Testing;
using IntoChat.CreativeStudio.Screens;
using IntoChat.OS.Apps.Settings;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.Apps.Tests.Unit;

// Guests and ordinary cloud users never see the developer tools or the toy calculator in the launcher; a local install keeps them,
// and in the cloud Developer Mode lists a dashboard-backed tool only when its dashboard is served.
public sealed class CloudCatalogIsolationFacts
{
    private const string Guest = "try-0123456789abcdef0123456789abcdef";
    private static readonly string[] Hidden = ["creator", "orleans", "aspire", "devui", "widgetbook", "gallery", "calculator"];
    private static EdgeAuthority Edge => IntoChat.OS.Tests.TestEdge.Authority;

    [Fact]
    public async Task AGuestSeesNoDeveloperToolsEvenOnALocalInstall()
    {
        var tiles = await List(Guest, Edge.Guest(Guest, Guest, new BrainId(Guest)), new() { ["IntoChatOS:DeveloperMode"] = "true" });

        Assert.DoesNotContain(tiles, tile => Hidden.Contains(tile.Id));
        Assert.Contains(tiles, tile => tile.Id == "figcraft");
        Assert.Contains(tiles, tile => tile.Id == "gridcraft");
    }

    [Fact]
    public async Task AStandardCloudUserSeesNoDeveloperTools()
    {
        var tiles = await List("alice", Edge.Person("alice", "alice", new BrainId("alice")), new() { ["IntoChatOS:Topology"] = "cloud" });

        Assert.DoesNotContain(tiles, tile => Hidden.Contains(tile.Id));
        Assert.Contains(tiles, tile => tile.Id == "figcraft");
        Assert.Contains(tiles, tile => tile.Id == "gridcraft");
    }

    [Fact]
    public async Task ALocalOwnerKeepsTheDeveloperTools()
    {
        var tiles = await List("local", Edge.Person("local", "local", new BrainId("local")), []);

        Assert.Contains(tiles, tile => tile.Id == "gallery");
    }

    [Theory]
    [InlineData("orleans", false)]
    [InlineData("aspire", false)]
    [InlineData("devui", false)]
    [InlineData("gallery", true)]
    public void CloudDeveloperModeListsADashboardToolOnlyWhenItsDashboardIsServed(string id, bool visible)
    {
        var bare = Policy(new() { ["IntoChatOS:Topology"] = "cloud", ["IntoChatOS:DeveloperMode"] = "true" });
        var served = Policy(new()
        {
            ["IntoChatOS:Topology"] = "cloud",
            ["IntoChatOS:DeveloperMode"] = "true",
            ["OrleansDashboard:Enabled"] = "true",
            ["IntoChatOS:AspireDashboardUrl"] = "https://dashboard.example",
            ["IntoChatOS:DevUI:Enabled"] = "true",
        });
        var owner = Edge.Person("alice", "alice", new BrainId("alice"));

        Assert.Equal(visible, bare.Visible(id, "Developer", owner, "alice"));
        Assert.True(served.Visible(id, "Developer", owner, "alice"));
        Assert.False(served.Visible(id, "Developer", Edge.Guest(Guest, Guest, new BrainId(Guest)), Guest));
    }

    [Fact]
    public void ProductAppsAreAlwaysListed()
    {
        var policy = Policy(new() { ["IntoChatOS:Topology"] = "cloud" });

        Assert.True(policy.Visible("photocraft", "Studio", Edge.Guest(Guest, Guest, new BrainId(Guest)), Guest));
        Assert.True(policy.Visible("customer-researcher", "Workspace", null, "alice"));

        // Claimed in-place Day-0 brain (`brainId = "try-..."`, `principalId = "ext-alice"`) is an owner, NOT a guest:
        var localDevPolicy = Policy(new() { ["IntoChatOS:DeveloperMode"] = "true" });
        var claimedOwner = Edge.Person("ext-alice", "acct-alice", new BrainId(Guest));
        Assert.True(localDevPolicy.Visible("gallery", "Developer", claimedOwner, Guest));
    }

    private static AppVisibilityPolicy Policy(Dictionary<string, string?> settings)
        => new(new ConfigurationBuilder().AddInMemoryCollection(settings).Build());

    private static async Task<AppTile[]> List(string brain, Caller caller, Dictionary<string, string?> settings)
    {
        using var entered = Edge.Enter(caller);
        RuntimeHelpers.RunModuleConstructor(typeof(SettingsApp).Assembly.ManifestModule.ModuleHandle);
        RuntimeHelpers.RunModuleConstructor(typeof(FigCraftStudioScreen).Assembly.ManifestModule.ModuleHandle);
        RuntimeHelpers.RunModuleConstructor(typeof(IntoChat.SoftwareEngineering.SoftwareEngineeringModule).Assembly.ManifestModule.ModuleHandle);
        RuntimeHelpers.RunModuleConstructor(typeof(AppsModule).Assembly.ManifestModule.ModuleHandle);
        RuntimeHelpers.RunModuleConstructor(typeof(IntoChat.Aspire.Screens.AspireApp).Assembly.ManifestModule.ModuleHandle);

        var sp = new ServiceCollection()
            .AddSingleton(new FeatureCatalog([typeof(AppsModule).Assembly, typeof(SettingsApp).Assembly, typeof(FigCraftStudioScreen).Assembly, typeof(IntoChat.SoftwareEngineering.SoftwareEngineeringModule).Assembly]))
            .AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(settings).Build())
            .BuildServiceProvider();
        await using var os = TestOS.Local(o => o.Services = sp);
        os.Register<InstalledAppsNeuron>();
        return await os.Get<IInstalledApps>(new NeuronId(new BrainId(brain), "apps.installed", IInstalledApps.DefaultKey)).List();
    }
}
