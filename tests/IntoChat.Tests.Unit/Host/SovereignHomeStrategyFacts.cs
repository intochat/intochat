using IntoChat.Host.Custody;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Sdk.Secrets;
using IntoChat.Host.Configuration;
using IntoChat.Host.Strategies;
using Microsoft.Extensions.Configuration;

namespace IntoChat.Tests.Unit.Host;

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
    }

    [Fact]
    public void RemovableDriveResolvesToPortableStatefulWithPortableFido2Custody()
    {
        var removablePath = Path.Combine(Path.GetTempPath(), "intochat-removable-usb", "state");
        var normalizedRoot = Path.GetFullPath(removablePath);
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection([new KeyValuePair<string, string?>(IntoChatOSNames.HomeKey, removablePath)])
            .Build();

        var home = SovereignHome.Resolve(config, isRemovableDriveProbe: path => path.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase));

        Assert.Equal(SovereignPersistenceMode.PortableStateful, home.Mode);
        Assert.False(home.IsInMemory);
        Assert.Equal(MasterKeyCustodyKind.File, home.DefaultCustodyKind);
        Assert.Equal(Path.Combine(normalizedRoot, "custody.icp2"), home.PortableCustodyHeaderPath);
        Assert.Equal(Path.Combine(normalizedRoot, "brains", "main", "brain.vault.db"), home.BrainVaultDbPath("main"));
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
