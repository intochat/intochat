using Microsoft.Extensions.Configuration;
using IntoChat.OS.Host.Configuration;

namespace IntoChat.OS.Aspire.Hosting.Tests.Unit;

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
    public void SovereignTopologyUsesLocalModuleDefaultsWhileKeepingRelateAndMeshEnabled()
    {
        Assert.True(IntoChatOSNames.IsSovereignTopology("sovereign"));
        Assert.True(IntoChatOSNames.IsSovereignTopology(" SOVEREIGN "));
        Assert.False(IntoChatOSNames.IsSovereignTopology("local"));
        Assert.True(IntoChatOSNames.UsesLocalModuleDefaults(IntoChatOSNames.TopologySovereign));

        var configuration = new ConfigurationManager();
        configuration.AddInMemoryCollection(new Dictionary<string, string?> { [IntoChatOSNames.TopologyKey] = IntoChatOSNames.TopologySovereign });
        LocalRunDefaults.Apply(configuration);

        Assert.False(LocalRunDefaults.IsEnabled(configuration, "postgres"));
        Assert.False(LocalRunDefaults.IsEnabled(configuration, "clickhouse"));
        Assert.True(LocalRunDefaults.IsEnabled(configuration, "relate"));
        Assert.True(LocalRunDefaults.IsEnabled(configuration, "mesh"));
        Assert.True(LocalRunDefaults.IsEnabled(configuration, "compute-fabric"));
    }

    [Fact]
    public void AnExplicitEnabledBeatsTheLocalDefault()
    {
        var configuration = new ConfigurationManager();
        configuration.AddInMemoryCollection(new Dictionary<string, string?> { [LocalRunDefaults.EnabledKey("postgres")] = "true" });
        LocalRunDefaults.Apply(configuration);

        Assert.True(LocalRunDefaults.IsEnabled(configuration, "postgres"));
        Assert.False(LocalRunDefaults.IsEnabled(configuration, "clickhouse"));
    }

    // The Aspire CLI hands the AppHost a JSON stream source; reloading every source would read that consumed stream again.
    [Fact]
    public void DefaultsApplyBesideAOneShotStreamSource()
    {
        var configuration = new ConfigurationManager();
        using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(
            $$"""{ "IntoChatOS": { "Modules": { "postgres": { "Enabled": "true" } } } }"""));
        configuration.AddJsonStream(stream);
        stream.Dispose();

        LocalRunDefaults.Apply(configuration);

        Assert.True(LocalRunDefaults.IsEnabled(configuration, "postgres"));
        Assert.False(LocalRunDefaults.IsEnabled(configuration, "clickhouse"));
    }

    [Fact]
    public void LocalDisabledModulesContainsNoDeletedGhostModules()
    {
        Assert.DoesNotContain("qdrant", IntoChatOSNames.LocalDisabledModules, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("supabase", IntoChatOSNames.LocalDisabledModules, StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void CloudKeepsEveryModuleOn()
    {
        var configuration = new ConfigurationManager();
        configuration.AddInMemoryCollection(new Dictionary<string, string?> { [IntoChatOSNames.TopologyKey] = "cloud" });
        LocalRunDefaults.Apply(configuration);

        Assert.True(LocalRunDefaults.IsEnabled(configuration, "postgres"));
    }

    [Fact]
    public void OnlySettingsThatDifferFromTheDefaultAreProjected()
    {
        var configuration = new ConfigurationManager();
        configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [LocalRunDefaults.EnabledKey("postgres")] = "true",
            [LocalRunDefaults.EnabledKey("clickhouse")] = "false",
            [LocalRunDefaults.EnabledKey("github")] = "false",
        });

        Assert.Equal(
            [LocalRunDefaults.EnabledKey("github"), LocalRunDefaults.EnabledKey("postgres")],
            DeploymentProfile.ExplicitModuleSettings(configuration, IntoChatOSNames.TopologyLocal));
    }
}
