using IntoChat.Host.Configuration;
using IntoChat.Modules.Configuration;
using Microsoft.Extensions.Configuration;

namespace IntoChat.Aspire.Hosting.Tests.Unit;

public sealed class DeploymentProfileFacts
{
    [Theory]
    [InlineData(null, "local")]
    [InlineData(" Local ", "local")]
    [InlineData("local+cloud", "local+cloud")]
    [InlineData("local-cloud", null)]
    [InlineData("CLOUD", "cloud")]
    [InlineData("sovereign", "sovereign")]
    [InlineData(" SOVEREIGN ", "sovereign")]
    [InlineData("mars", null)]
    public void TopologyHasOneCanonicalSpelling(string? value, string? canonical)
        => Assert.Equal(canonical, IntoChatOSNames.CanonicalTopology(value));

    [Fact]
    public void SovereignTopologyUsesLocalOptInSoftwareDefaultsWhileKeepingRelateAndMeshEnabled()
    {
        Assert.True(IntoChatOSNames.IsSovereignTopology("sovereign"));
        Assert.True(IntoChatOSNames.IsSovereignTopology(" SOVEREIGN "));
        Assert.False(IntoChatOSNames.IsSovereignTopology("local"));
        Assert.True(IntoChatOSNames.UsesLocalModuleDefaults(IntoChatOSNames.TopologySovereign));

        var configuration = new ConfigurationManager();
        configuration.AddInMemoryCollection(new Dictionary<string, string?> { [IntoChatOSNames.TopologyKey] = IntoChatOSNames.TopologySovereign });
        ModuleConfiguration.ApplyTopologyDefaults(configuration);

        Assert.False(ModuleConfiguration.IsEnabled(configuration, "postgres"));
        Assert.False(ModuleConfiguration.IsEnabled(configuration, "artcraft"));
        Assert.True(ModuleConfiguration.IsEnabled(configuration, "relate"));
        Assert.True(ModuleConfiguration.IsEnabled(configuration, "mesh"));
        Assert.True(ModuleConfiguration.IsEnabled(configuration, "compute-fabric"));
    }

    [Fact]
    public void AnExplicitEnabledBeatsTheLocalDefault()
    {
        var configuration = new ConfigurationManager();
        configuration.AddInMemoryCollection(new Dictionary<string, string?> { [ModuleConfiguration.EnabledKey("postgres")] = "true" });
        ModuleConfiguration.ApplyTopologyDefaults(configuration);

        Assert.True(ModuleConfiguration.IsEnabled(configuration, "postgres"));
        Assert.False(ModuleConfiguration.IsEnabled(configuration, "artcraft"));
    }

    [Fact]
    public void DefaultsApplyBesideAOneShotStreamSource()
    {
        var configuration = new ConfigurationManager();
        using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(
            $$"""{ "IntoChatOS": { "Modules": { "postgres": { "Enabled": "true" } } } }"""));
        configuration.AddJsonStream(stream);
        stream.Dispose();

        ModuleConfiguration.ApplyTopologyDefaults(configuration);

        Assert.True(ModuleConfiguration.IsEnabled(configuration, "postgres"));
        Assert.False(ModuleConfiguration.IsEnabled(configuration, "artcraft"));
    }

    [Fact]
    public void LocalOptInSoftwareContainsNoDeletedGhostPackages()
    {
        Assert.DoesNotContain("qdrant", ModuleConfiguration.LocalOptInSoftware, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("supabase", ModuleConfiguration.LocalOptInSoftware, StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void CloudKeepsEverySoftwarePackageOn()
    {
        var configuration = new ConfigurationManager();
        configuration.AddInMemoryCollection(new Dictionary<string, string?> { [IntoChatOSNames.TopologyKey] = "cloud" });
        ModuleConfiguration.ApplyTopologyDefaults(configuration);

        Assert.True(ModuleConfiguration.IsEnabled(configuration, "postgres"));
    }

    [Fact]
    public void OnlySettingsThatDifferFromTheDefaultAreProjected()
    {
        var configuration = new ConfigurationManager();
        configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [ModuleConfiguration.EnabledKey("postgres")] = "true",
            [ModuleConfiguration.EnabledKey("artcraft")] = "false",
            [ModuleConfiguration.EnabledKey("github")] = "false",
        });

        Assert.Equal(
            [ModuleConfiguration.EnabledKey("github"), ModuleConfiguration.EnabledKey("postgres")],
            DeploymentProfile.ExplicitModuleSettings(configuration, IntoChatOSNames.TopologyLocal));
    }
}
