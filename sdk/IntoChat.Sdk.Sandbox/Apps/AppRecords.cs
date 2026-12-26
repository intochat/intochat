using Orleans.Concurrency;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Catalog;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Sdk.Sandbox.Packages;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Sandbox.Software;
using IntoChat.Sdk.Tools;

namespace IntoChat.Sdk.Sandbox.Apps;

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

    [ReadOnly] Task<InoRecords> Read();
    Task Write(InoRecords records);
}

[IntoChat.Signal("apps.ino-records-changed")]
public sealed record InoRecordsChanged : DigitalBrain.Signal;
