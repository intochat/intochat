using System.Reflection;
using DigitalBrain;
using DigitalBrain.Invocation;
using IntoChat.OS.Host.Cluster;

namespace IntoChat.OS.Modules.Microsoft.Orleans.Tests.Unit;

public sealed class OrleansContractsFacts
{
    [Fact]
    public void ClusterChanged_round_trips_through_the_runtime_protocol()
    {
        var snapshot = new ClusterSnapshot([new SiloView("silo-1", "https://silo-1:443", "Active", "Primary", "abc123")], 7);
        var signal = new ClusterChanged(snapshot);

        Assert.Equal("orleans.cluster.changed", typeof(ClusterChanged).GetCustomAttribute<SignalAttribute>(false)!.Alias);

        var json = RuntimeProtocol.SerializeToUtf8Bytes(signal, typeof(ClusterChanged));
        var back = Assert.IsType<ClusterChanged>(RuntimeProtocol.Deserialize(json, typeof(ClusterChanged)));

        Assert.Equal(7, back.Snapshot.Version);
        Assert.Equal(snapshot.Silos[0], back.Snapshot.Silos[0]);
    }
}
