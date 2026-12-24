using IntoChat.Apps.Settings;
using IntoChat.Invocation;
using IntoChat.UI;

namespace IntoChat.Modules.Apps.Tests.Unit;

public sealed class AppManifestDigestFacts
{
    private sealed record LegacyAppManifest(
        string Title,
        string Description,
        AppOperation[] Operations,
        AppSetting[] Settings,
        AppSlot[] Slots,
        string? Icon = null,
        AppToolbarEntry[]? Toolbar = null,
        AppRequirements? Requires = null,
        bool Headless = false,
        double? SideWidth = null,
        int? Dock = null,
        bool Studio = false,
        string? Category = null);

    [Fact]
    public void WindowedLaunchIsOmittedFromSerializedJsonAndPreservesDigest()
    {
        var manifest = new SoftwareScreenSpec(
            Title: "Notes",
            Description: "d",
            Operations: [new("add", "Adds")],
            Settings: [],
            Slots: [],
            Icon: "notebook",
            Dock: 2,
            Category: "Workspace",
            Launch: AppLaunch.Windowed);

        var legacy = new LegacyAppManifest(
            Title: "Notes",
            Description: "d",
            Operations: [new("add", "Adds")],
            Settings: [],
            Slots: [],
            Icon: "notebook",
            Dock: 2,
            Category: "Workspace");

        var currentJson = RuntimeProtocol.SerializeToElement(manifest, typeof(SoftwareScreenSpec)).GetRawText();
        var legacyJson = RuntimeProtocol.SerializeToElement(legacy, typeof(LegacyAppManifest)).GetRawText();

        Assert.Equal(legacyJson, currentJson);
        Assert.DoesNotContain("launch", currentJson, StringComparison.OrdinalIgnoreCase);

        var defaultBundle = new SoftwareAppPackage("notes", "1.0.0", manifest, "spec", new() { ["a.cs"] = "A" });
        var explicitWindowed = defaultBundle with { Manifest = manifest with { Launch = AppLaunch.Windowed } };
        Assert.Equal(AppPublicationDigest.Of(defaultBundle), AppPublicationDigest.Of(explicitWindowed));
    }

    [Fact]
    public void MaximizedLaunchRoundTripsAndChangesDigest()
    {
        var baseManifest = new SoftwareScreenSpec(
            Title: "Canvas",
            Description: "Full viewport canvas.",
            Operations: [new("open", "Open canvas.")],
            Settings: [],
            Slots: [],
            Category: "Studio",
            Launch: AppLaunch.Windowed);

        var maximizedManifest = baseManifest with { Launch = AppLaunch.Maximized };

        var element = RuntimeProtocol.SerializeToElement(maximizedManifest, typeof(SoftwareScreenSpec));
        var roundTripped = RuntimeProtocol.Deserialize(element, typeof(SoftwareScreenSpec)) as SoftwareScreenSpec;

        Assert.NotNull(roundTripped);
        Assert.Equal(AppLaunch.Maximized, roundTripped.Launch);

        var windowedBundle = new SoftwareAppPackage("canvas", "1.0.0", baseManifest, "spec", new());
        var maximizedBundle = new SoftwareAppPackage("canvas", "1.0.0", maximizedManifest, "spec", new());
        Assert.NotEqual(AppPublicationDigest.Of(windowedBundle), AppPublicationDigest.Of(maximizedBundle));
    }

    [Fact]
    public void FeatureCatalogUsesScreenComponentManifestAsBase()
    {
        var discovered = FeatureCatalog.DiscoverScreens(typeof(SettingsApp).Assembly);
        var settings = discovered.Single(static c => c.Bundle.Name == "settings");

        Assert.Equal("Settings", settings.Bundle.Manifest.Title);
        Assert.NotEmpty(settings.Bundle.Manifest.Operations);
    }
}
