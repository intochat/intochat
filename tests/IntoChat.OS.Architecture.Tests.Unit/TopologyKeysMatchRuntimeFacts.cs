using DigitalBrain.Runtime.Orleans;
using Microsoft.Extensions.Configuration;
using OsNames = IntoChat.OS.Host.Configuration.IntoChatOSNames;

namespace IntoChat.OS.Architecture.Tests.Unit;

// The os configuration names stay dependency-free for deployments, so they hold the runtime's strings rather than referencing
// them (03-12, R4-09): this fact keeps the two in step.
public sealed class TopologyKeysMatchRuntimeFacts
{
    [Fact]
    public void TheOsTopologyNamesAreTheRuntimeNames()
    {
        var runtime = IntoChat.OS.Kernel.Composition.Kernel.OsRuntimeOptions.Value;
        Assert.Equal(OsNames.TopologyKey, runtime.TopologyKey);
        Assert.Equal(OsNames.HomeKey, runtime.HomeKey);
        Assert.Equal(OsNames.BindKey, runtime.BindKey);
        Assert.Equal(OsNames.CloudStorageConfigurationKey, runtime.CloudStorageKey);
        Assert.Equal(OsNames.CloudKeyVaultConfigurationKey, runtime.CloudKeyVaultKey);
        Assert.Equal(OsNames.MasterKeyConfigurationKey, runtime.MasterKeyKey);
        Assert.Equal(OsNames.PlatformGrainStorage, runtime.PlatformGrainStorage);
        Assert.Equal(OsNames.ClusterGrainStorage, runtime.ClusterGrainStorage);
        Assert.Equal(OsNames.GrainStateContainer, runtime.GrainStateContainer);
        Assert.Equal(OsNames.TopologySovereign, runtime.BareMetalTopologyValue);
    }

    [Fact]
    public void TheOsTopologyValuesAreTheRuntimeValues()
    {
        var runtime = IntoChat.OS.Kernel.Composition.Kernel.OsRuntimeOptions.Value;
        Assert.Equal(OsNames.TopologyLocal, Topology.Local.ToConfigValue());
        Assert.Equal(OsNames.TopologyLocalCloud, Topology.LocalCloud.ToConfigValue());
        Assert.Equal(OsNames.TopologyCloud, Topology.Cloud.ToConfigValue());
        Assert.True(TopologyValidator.TryParse(OsNames.TopologySovereign, out var parsed, out var isAlias, runtime));
        Assert.Equal(Topology.BareMetal, parsed);
        Assert.False(isAlias);
    }

    [Fact]
    public void PosixEnvironmentVariablesRoundTripWithConfigurationPath()
    {
        Assert.Equal(
            OsNames.MasterKeyConfigurationKey,
            OsNames.MasterKeyEnvironmentVariable.Replace("__", ConfigurationPath.KeyDelimiter, StringComparison.Ordinal));
        Assert.Equal(
            OsNames.SocketPathKey,
            OsNames.SocketPathEnvironmentVariable.Replace("__", ConfigurationPath.KeyDelimiter, StringComparison.Ordinal));
        Assert.Equal(
            OsNames.BootModeKey,
            OsNames.BootModeEnvironmentVariable.Replace("__", ConfigurationPath.KeyDelimiter, StringComparison.Ordinal));

        Assert.Equal(OsNames.SocketPathKey, ConfigurationPath.Combine("IntoChatOS", "SocketPath"));
        Assert.Equal(OsNames.BootModeKey, ConfigurationPath.Combine("IntoChatOS", "Boot", "Mode"));
    }
}
