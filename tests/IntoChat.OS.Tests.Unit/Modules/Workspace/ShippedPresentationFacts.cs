using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.Apps.Tests.Unit;

// What the desktop's tabs and dock and an Ino chat card show for each shipped app, read from its manifest. A label or icon that changes
// here changes on screen, so each is pinned.
public sealed class ShippedPresentationFacts
{
    private static FeatureCatalog CreateCatalog()
        => new(
        [
            typeof(AppsModule).Assembly,
            typeof(IntoChat.OS.Apps.Settings.SettingsApp).Assembly,
            typeof(IntoChat.Markdraw.MarkdrawModule).Assembly,
            typeof(IntoChat.CreativeStudio.CreativeStudioModule).Assembly,
            typeof(IntoChat.SoftwareEngineering.SoftwareEngineeringModule).Assembly,
        ]);

    [Fact]
    public async Task EveryShippedAppShowsItsManifestTitleAndIcon()
    {
        var catalog = CreateCatalog();
        var manifests = await ShippedManifests.Of(catalog);
        (string App, string Title, string Icon)[] expected =
        [
            ("figcraft", "FigCraft", "artcraft:figcraft"), ("gridcraft", "GridCraft", "artcraft:gridcraft"),
            ("creator", "Creator", "cpu"), ("data", "Data Studio", "bar-chart-2"),
            ("devui", "DevUI", "terminal"), ("engineer", "Engineer", "code-2"),
            ("files", "Files", "folder"),
            ("gallery", "UI Kit", "layout-grid"), ("media", "Gallery", "image"), ("ino", "Chat", "message-square"), ("markdraw", "Markdraw", "pen-tool"),
            ("marketplace", "Marketplace", "store"), ("post", "Post", "grid"), ("settings", "Settings", "settings"),
            ("tasks", "Tasks", "tasks"),
        ];
        foreach (var (app, title, icon) in expected)
        {
            Assert.Equal(title, manifests.Title(app));
            Assert.Equal(icon, manifests.Icon(app));
        }
        // An app the catalog does not ship (the circle tab) is titled from its id.
        Assert.Equal("Circle", manifests.Title("circle"));
        Assert.Same(manifests, await ShippedManifests.Of(catalog));
    }

    [Fact]
    public async Task OnlyCreatorAndGalleryWidenTheSidePanel()
    {
        var catalog = CreateCatalog();
        var widths = (await catalog.Bundles()).ToDictionary(entry => entry.Key.Name, entry => ShippedManifests.SideWidth(entry.Value.Manifest), StringComparer.Ordinal);
        Assert.Equal(340d, widths["creator"]);
        Assert.Equal(268d, widths["gallery"]);
        Assert.All(widths.Where(entry => entry.Key is not ("creator" or "gallery")), entry => Assert.Equal(ShippedManifests.DefaultSideWidth, entry.Value));
    }

    [Fact]
    public async Task TheDockHoldsTheShellAppsInTheirOrderAndThreeAppsAreStudios()
    {
        var catalog = CreateCatalog();
        var manifests = await ShippedManifests.Of(catalog);
        Assert.Equal(["ino", "files", "marketplace", "settings"], manifests.DockApps());
        var studioApps = manifests.Studios().Select(studio => studio.App).ToArray();
        Assert.Contains("figcraft", studioApps);
        Assert.Contains("gridcraft", studioApps);
        Assert.Contains("photocraft", studioApps);
        Assert.Contains("data", studioApps);
        Assert.Contains("markdraw", studioApps);
        Assert.DoesNotContain("creative-studio", studioApps);
        Assert.DoesNotContain("artcraft", studioApps);
        // A routed prompt goes to a studio that declares edit, and only with the dot after the app.
        Assert.Equal("figcraft", manifests.StudioFor("routed:figcraft.edit"));
        Assert.Equal("gridcraft", manifests.StudioFor("routed:gridcraft."));
        Assert.Null(manifests.StudioFor("routed:figcraft"));
        Assert.Null(manifests.StudioFor("routed:data.query"));
        Assert.Null(manifests.StudioFor("routed:markdraw."));
        Assert.Null(manifests.StudioFor("routed:creator.new"));
    }

    [Fact]
    public void AppsModuleRegistersHostedAppTypesForCompiledShippedAppsOnly()
    {
        var services = new ServiceCollection();
        services.AddSingleton(new CompiledAppsRegistration(typeof(IntoChat.OS.Apps.Settings.SettingsApp).Assembly));
        services.AddSingleton(new CompiledAppsRegistration(typeof(IntoChat.OS.Apps.Creator.CreatorApp).Assembly));
        AppsModule.ConfigureServices(services, new ConfigurationBuilder().Build());
        using var provider = services.BuildServiceProvider();

        var hosted = provider.GetRequiredService<IntoChat.OS.Host.Kernel.IHostedAppTypes>();
        Assert.True(hosted.IsHostLoaded("owner/apps/ino"));
        Assert.True(hosted.IsHostLoaded("local/apps/settings"));
        Assert.True(hosted.IsHostLoaded("ino"));
        Assert.True(hosted.IsHostLoaded("creator"));

        Assert.False(hosted.IsHostLoaded("owner/apps/btcalert"));
        Assert.False(hosted.IsHostLoaded("btcalert"));
        Assert.False(hosted.IsHostLoaded("owner/units/btcalert"));
        Assert.False(hosted.IsHostLoaded("owner/apps/ino/view"));
        Assert.False(hosted.IsHostLoaded(""));
    }
}
