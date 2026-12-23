namespace IntoChat.Modules.Apps.Tests.Integration;

// The catalog is the compiled apps the module assemblies ship; nothing is read from a folder.
public sealed class FeatureCatalogFacts
{
    [Fact]
    public async Task TheCatalogListsTheCompiledAppsOfItsAssemblies()
    {
        var catalog = new FeatureCatalog([typeof(WorkspaceModule).Assembly]);

        Assert.Same(typeof(WorkspaceModule).Assembly, catalog.Origin("os", "devui"));
        Assert.Contains(await catalog.Listings(), listing => listing.Publisher == "os" && listing.Name == "devui");
    }

    [Fact]
    public async Task AnAssemblyListedTwiceShipsItsAppsOnce()
    {
        var catalog = new FeatureCatalog([typeof(WorkspaceModule).Assembly, typeof(WorkspaceModule).Assembly]);

        Assert.Single(await catalog.Listings(), listing => listing.Name == "devui");
    }

    [Fact]
    public async Task ACatalogWithoutAssembliesHasNoApps()
    {
        var catalog = new FeatureCatalog([]);

        Assert.Empty(await catalog.Listings());
        Assert.Null(await catalog.Find("os", "devui"));
    }

    [Fact]
    public async Task AnAppWhoseRequiredNeuronTypeIsNotHostedIsExcludedFromBootSet()
    {
        var catalog = new FeatureCatalog(
            [typeof(IntoChat.Apps.ShellModule).Assembly],
            isNeuronTypeHosted: _ => true);

        Assert.IsType<AppAvailability.Ready>(await catalog.Availability("os", "settings"));
        Assert.Contains(await catalog.BootSet(), item => item.Name == "settings");

        var restrictedCatalog = new FeatureCatalog(
            [typeof(IntoChat.Apps.ShellModule).Assembly],
            isNeuronTypeHosted: neuronType => !string.Equals(neuronType, "app.devui", StringComparison.Ordinal));

        var devuiAvailability = await restrictedCatalog.Availability("os", "devui");
        var missing = Assert.IsType<AppAvailability.NeedsProvisioning>(devuiAvailability);
        Assert.Contains("app.devui", missing.MissingNeuronTypes);
        Assert.DoesNotContain(await restrictedCatalog.BootSet(), item => item.Name == "devui");
        Assert.Contains(await restrictedCatalog.BootSet(), item => item.Name == "settings");
    }
}
