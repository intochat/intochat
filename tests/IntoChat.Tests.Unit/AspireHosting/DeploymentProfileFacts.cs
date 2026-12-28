using IntoChat.Host.Configuration;
using IntoChat.Configuration;
using IntoChat.Software;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Sdk.Tools;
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
        OsTopologyDefaults.ApplyTopologyDefaults(configuration);

        Assert.False(SoftwareConfiguration.IsEnabled(configuration, "postgres", "postgres"));
        Assert.True(SoftwareConfiguration.IsEnabled(configuration, "artcraft", "suite"));
        Assert.True(SoftwareConfiguration.IsEnabled(configuration, "relatedb", "relate"));
        Assert.True(SoftwareConfiguration.IsEnabled(configuration, "intochat", "mesh"));
    }

    [Fact]
    public void AnExplicitEnabledBeatsTheLocalDefault()
    {
        var configuration = new ConfigurationManager();
        configuration.AddInMemoryCollection(new Dictionary<string, string?> { [SoftwareConfiguration.EnabledKey("postgres", "postgres")] = "true" });
        OsTopologyDefaults.ApplyTopologyDefaults(configuration);

        Assert.True(SoftwareConfiguration.IsEnabled(configuration, "postgres", "postgres"));
        Assert.True(SoftwareConfiguration.IsEnabled(configuration, "artcraft", "suite"));
        Assert.False(SoftwareConfiguration.IsEnabled(configuration, "microsoft", "playwright"));
    }

    [Fact]
    public void DefaultsApplyBesideAOneShotStreamSource()
    {
        var configuration = new ConfigurationManager();
        using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(
            $$"""{ "IntoChatOS": { "Software": { "postgres": { "postgres": { "Enabled": "true" } } } } }"""));
        configuration.AddJsonStream(stream);
        stream.Dispose();

        OsTopologyDefaults.ApplyTopologyDefaults(configuration);

        Assert.True(SoftwareConfiguration.IsEnabled(configuration, "postgres", "postgres"));
        Assert.True(SoftwareConfiguration.IsEnabled(configuration, "artcraft", "suite"));
        Assert.False(SoftwareConfiguration.IsEnabled(configuration, "microsoft", "playwright"));
    }

    [Fact]
    public void LocalOptInSoftwareContainsNoDeletedGhostPackages()
    {
        Assert.DoesNotContain("qdrant", OsTopologyDefaults.LocalOptInSoftware.Select(static s => s.Name), StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("supabase", OsTopologyDefaults.LocalOptInSoftware.Select(static s => s.Name), StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void CloudKeepsEverySoftwarePackageOn()
    {
        var configuration = new ConfigurationManager();
        configuration.AddInMemoryCollection(new Dictionary<string, string?> { [IntoChatOSNames.TopologyKey] = "cloud" });
        OsTopologyDefaults.ApplyTopologyDefaults(configuration);

        Assert.True(SoftwareConfiguration.IsEnabled(configuration, "postgres", "postgres"));
    }

    [Fact]
    public void OnlySettingsThatDifferFromTheDefaultAreProjected()
    {
        var configuration = new ConfigurationManager();
        configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [SoftwareConfiguration.EnabledKey("postgres", "postgres")] = "true",
            [SoftwareConfiguration.EnabledKey("microsoft", "playwright")] = "false",
            [SoftwareConfiguration.EnabledKey("github", "github")] = "false",
        });

        Assert.Equal(
            [SoftwareConfiguration.EnabledKey("github", "github"), SoftwareConfiguration.EnabledKey("postgres", "postgres")],
            DeploymentProfile.ExplicitSoftwareSettings(configuration, IntoChatOSNames.TopologyLocal));
    }
}
