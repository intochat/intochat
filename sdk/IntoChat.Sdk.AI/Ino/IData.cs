using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Tools;
using Orleans.Concurrency;

namespace IntoChat.Sdk.AI.Ino;

public sealed record InoDataState(string? ConnectedDatabase, InoCard[] Charts)
{
    public InoDataState() : this(null, []) { }
}

[IntoChat.Signal("ino.data.changed")]
public sealed record InoDataChanged(long Revision) : DigitalBrain.Signal;

[NeuronAlias("data", Formerly = ["ino.data", "IntoChat.OS.Modules.Apps.IInoData", "IntoChat.Modules.Apps.IInoData"]), DefaultNeuronType("ino.data"), DefaultNeuronKey(DefaultKey)]
public interface IData
{
    const string DefaultKey = "ino/data";

    Task<InoToolResult> Query(string sql);

    Task<InoToolResult> Chart(string spec);

    [ReadOnly]
    Task<InoDataState> Read();
}
