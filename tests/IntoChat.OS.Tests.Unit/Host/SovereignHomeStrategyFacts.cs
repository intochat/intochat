using DigitalBrain.Identity.Local.Custody;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Strategies;
using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.Tests.Unit.Host;

public sealed class SovereignHomeStrategyFacts
{
    [Theory]
    [InlineData(":amnesic:")]
    [InlineData(":memory:")]
    public void AmnesicTokensResolveToInMemoryEphemeralRamCustody(string token)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection([new KeyValuePair<string, string?>(IntoChatOSNames.HomeKey, token)])
            .Build();

        var home = SovereignHome.Resolve(config, _ => false);

        Assert.Equal(SovereignPersistenceMode.PortableAmnesic, home.Mode);
        Assert.True(home.IsInMemory);
        Assert.Equal(MasterKeyCustodyKind.EphemeralRam, home.DefaultCustodyKind);
        Assert.Contains("Mode=Memory;Cache=Shared", home.SystemSqliteConnectionString, StringComparison.Ordinal);
    }

    [Fact]
    public void RemovableDriveResolvesToPortableStatefulWithPortableFido2Custody()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection([new KeyValuePair<string, string?>(IntoChatOSNames.HomeKey, @"F:\IntoChat\state")])
            .Build();

        var home = SovereignHome.Resolve(config, isRemovableDriveProbe: path => path.StartsWith(@"F:\", StringComparison.OrdinalIgnoreCase));

        Assert.Equal(SovereignPersistenceMode.PortableStateful, home.Mode);
        Assert.False(home.IsInMemory);
        Assert.Equal(MasterKeyCustodyKind.PortableFido2, home.DefaultCustodyKind);
        Assert.Equal(@"F:\IntoChat\state\custody.icp2", home.PortableCustodyHeaderPath);
        Assert.Equal(@"F:\IntoChat\state\brains\main\brain.vault.db", home.BrainVaultDbPath("main"));
    }

    [Fact]
    public void FixedDriveResolvesToInstalledMainOsWithTpmCustody()
    {
        var fixedPath = Path.Combine(Path.GetTempPath(), "intochat-fixed-os-test");
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection([new KeyValuePair<string, string?>(IntoChatOSNames.HomeKey, fixedPath)])
            .Build();

        var home = SovereignHome.Resolve(config, isRemovableDriveProbe: _ => false);

        Assert.Equal(SovereignPersistenceMode.InstalledMainOs, home.Mode);
        Assert.False(home.IsInMemory);
        Assert.Equal(MasterKeyCustodyKind.Tpm, home.DefaultCustodyKind);
    }
}
