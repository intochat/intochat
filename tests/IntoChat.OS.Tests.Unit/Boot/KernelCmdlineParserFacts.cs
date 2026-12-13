using DigitalBrain.Runtime.Orleans;
using IntoChat.OS.Host.Boot;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Kernel.Composition.Kernel;
using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.Tests.Unit.Boot;

public sealed class KernelCmdlineParserFacts
{
    [Theory]
    [InlineData("intochat.mode=ephemeral quiet", SovereignBootMode.Ephemeral, null)]
    [InlineData("rd.luks=0 intochat.mode=portable intochat.slot=a", SovereignBootMode.Portable, "a")]
    [InlineData("nvidia-drm.modeset=1 intochat.mode=installed intochat.slot=b", SovereignBootMode.Installed, "b")]
    [InlineData("intochat.mode=installer", SovereignBootMode.Installer, null)]
    [InlineData("intochat.mode=\"installed\" intochat.slot=\"A\"", SovereignBootMode.Installed, "a")]
    public void ParsesValidBootModes(string cmdline, SovereignBootMode expected, string? expectedSlot)
    {
        var parsed = KernelCmdlineParser.Parse(cmdline, ["--pid1"]);
        Assert.Equal(expected, parsed.Mode);
        Assert.Equal(expectedSlot, parsed.ActiveSlot);
        Assert.True(parsed.Pid1Requested);
    }

    [Fact]
    public void EmptyCmdlineWithoutPid1DefaultsToDesktopHost()
    {
        var parsed = KernelCmdlineParser.Parse("", []);
        Assert.Equal(SovereignBootMode.DesktopHost, parsed.Mode);
        Assert.Null(parsed.ActiveSlot);
        Assert.Null(parsed.VerityRootHash);
        Assert.False(parsed.Pid1Requested);
    }

    [Fact]
    public void Pid1WithoutBootModeFailsClosed()
    {
        Assert.Throws<InvalidOperationException>(() => KernelCmdlineParser.Parse("quiet splash", ["--pid1"]));
    }

    [Theory]
    [InlineData("intochat.mode=compromised")]
    [InlineData("intochat.mode=\"unterminated")]
    [InlineData("intochat.mode=ephemeral intochat.mode=installed")]
    [InlineData("intochat.mode=installed intochat.slot=c")]
    [InlineData("intochat.mode=installed intochat.verity_roothash=deadbeef")]
    public void Pid1RejectsMalformedQuotesConflictingDuplicatesAndUnknownModes(string cmdline)
    {
        Assert.Throws<InvalidOperationException>(() => KernelCmdlineParser.Parse(cmdline, ["--pid1"]));
    }

    [Fact]
    public void NonPid1LastWinsOnDuplicateIdenticalOrUpdatedValidModesAndExtractsVerityHash()
    {
        const string hash = "843fc46ed9ac76eb60c4fb065bdab437a0b608ed0ba9e07f6a7d3be9662bc7d2";
        var parsed = KernelCmdlineParser.Parse(
            $"quiet label=\"IntoChat Sovereign OS\" intochat.mode=ephemeral intochat.mode=portable intochat.verity_roothash={hash}",
            []);
        Assert.Equal(SovereignBootMode.Portable, parsed.Mode);
        Assert.Equal(hash, parsed.VerityRootHash);
    }
}

public sealed class BareMetalProfileFacts
{
    [Fact]
    public void BareMetalProfileBindsHardwareCustodyUnixSocketConfinedProcessLocalJailAndNativeDrm()
    {
        var profile = new BareMetalProfile(OsRuntimeOptions.Value);
        Assert.Equal(Topology.BareMetal, profile.Topology);
        Assert.Equal(ClusteringBinding.Localhost, profile.Bindings.Clustering);
        Assert.Equal(GrainStoreBinding.File, profile.Bindings.GrainStores);
        Assert.Equal(RemindersBinding.File, profile.Bindings.Reminders);
        Assert.Equal(SecretsBinding.HardwareCustody, profile.Bindings.Secrets);
        Assert.Equal(HttpBinding.UnixSocket, profile.Bindings.Http);
        Assert.Equal(SandboxBinding.ConfinedProcess, profile.Bindings.Sandbox);
        Assert.Equal(ModelBinding.LocalJail, profile.Bindings.Model);
        Assert.Equal(UiBinding.NativeDrm, profile.Bindings.Ui);
        Assert.Equal(ClusterStoreBinding.HostBound, profile.Bindings.ClusterStore);
    }

    [Fact]
    public void BareMetalProfileRefusesNonZeroOrleansGatewayPort()
    {
        var profile = new BareMetalProfile(OsRuntimeOptions.Value);
        var invalidConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [IntoChatOSNames.TopologyKey] = IntoChatOSNames.TopologySovereign,
                [TopologyContext.GatewayPortKey] = "30000",
            })
            .Build();

        var issue = Assert.Single(profile.Validate(invalidConfig, []));
        Assert.Equal(TopologyContext.GatewayPortKey, issue.Key);

        var validConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [IntoChatOSNames.TopologyKey] = IntoChatOSNames.TopologySovereign,
                [TopologyContext.GatewayPortKey] = "0",
            })
            .Build();

        Assert.Empty(profile.Validate(validConfig, []));
    }
}
