using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.Apps;

// ConnectedDatabase is kept so stored states still load; nothing writes or reads it since connect-db was retired (OWED.md).
public sealed record InoDataState(string? ConnectedDatabase, InoCard[] Charts)
{
    public InoDataState() : this(null, []) { }
}

[DigitalBrain.Signal("ino.data.changed")]
public sealed record InoDataChanged(long Revision) : DigitalBrain.Signal;

[NeuronAlias("data", Formerly = ["ino.data", "IntoChat.OS.Modules.Apps.IInoData"]), DefaultNeuronType("ino.data"), DefaultNeuronKey(DefaultKey)]
public interface IData
{
    const string DefaultKey = "ino/data";

    // The card is the result table; it carries the result's chart (ChartKind, ChartPoints) as well.
    Task<InoToolResult> Query(string sql);

    Task<InoToolResult> Chart(string spec);

    [DigitalBrain.Contracts.ReadOnlyCall]
    Task<InoDataState> Read();
}
