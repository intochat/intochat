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

    [Fact]
    public void TheHomeKeyComesBeforeTheLauncherVariableAndBothBeforeTheDefault()
    {
        var root = Path.Combine(Path.GetTempPath(), "intochat-home-order");
        var fromKey = Path.Combine(root, "key");
        var fromLauncher = Path.Combine(root, "launcher");
        var profile = Path.Combine(root, "profile");

        Assert.Equal(fromKey, ResolveWith(fromKey, fromLauncher, profile).RootPath);
        Assert.Equal(fromLauncher, ResolveWith(null, fromLauncher, profile).RootPath);
        Assert.Equal(fromLauncher, ResolveWith("  ", fromLauncher, profile).RootPath);

        var byDefault = ResolveWith(null, null, profile);
        Assert.Equal(Path.Combine(profile, ".intochat"), byDefault.RootPath);
        Assert.Null(byDefault.Requested);
        Assert.Equal(byDefault.RootPath, byDefault.ForChildProcess);
    }

    [Fact]
    public void WithNothingSetEverySystemUsesTheFolderInTheUserProfile()
    {
        var home = SovereignHome.Resolve(new ConfigurationBuilder().Build(), static _ => false, static _ => null);

        Assert.Equal(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".intochat"),
            home.RootPath);
    }

    [Theory]
    [InlineData(":amnesic:")]
    [InlineData(":memory:")]
    public void AnAmnesicTokenInTheLauncherVariableIsNeverAFolderName(string token)
    {
        var home = ResolveWith(null, token, Path.Combine(Path.GetTempPath(), "intochat-home-token"));

        Assert.True(home.IsInMemory);
        Assert.True(Path.IsPathFullyQualified(home.RootPath));
        Assert.DoesNotContain(':', home.RootPath[Path.GetPathRoot(home.RootPath)!.Length..]);
        Assert.Equal(token, home.Requested);
        Assert.Equal(token, home.ForChildProcess);
    }

    [Fact]
    public void AChildGetsTheTokenWhenOnlyTheBootModeAsksForAmnesicAndAFullPathOtherwise()
    {
        var profile = Path.Combine(Path.GetTempPath(), "intochat-home-child");
        var amnesic = SovereignHome.Resolve(
            key => key == IntoChatOSNames.BootModeKey ? "ephemeral" : null, static _ => false, static _ => null, profile);
        Assert.Equal(SovereignHome.AmnesicToken, amnesic.ForChildProcess);

        Assert.Equal(Path.Combine(profile, "brain"), ResolveWith("~/brain", null, profile).ForChildProcess);
        Assert.Equal(Path.GetFullPath("brain"), ResolveWith("brain", null, profile).ForChildProcess);
    }

    private static SovereignHome ResolveWith(string? key, string? launcherVariable, string profile)
        => SovereignHome.Resolve(
            name => name == IntoChatOSNames.HomeKey ? key : null,
            static _ => false,
            name => name == SovereignHome.LauncherVariable ? launcherVariable : null,
            profile);
}
