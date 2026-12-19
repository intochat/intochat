using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.Apps;

public sealed record InoRecords(InoLink[] Links)
{
    public InoRecords() : this([]) { }
}

public sealed record InoLink(string Request, string App, string Input);

[NeuronAlias("apps.ino-records"), DefaultNeuronType("apps.ino-records")]
public interface IInoRecords
{
    const string Key = "apps/ino/records";
    const int MaxLinksKept = 200;

    [DigitalBrain.Contracts.ReadOnlyCall] Task<InoRecords> Read();
    Task Write(InoRecords records);
}

[DigitalBrain.Signal("apps.ino-records-changed")]
public sealed record InoRecordsChanged : DigitalBrain.Signal;
