using DigitalBrain;
using IntoChat.Software.Settings.Notifications;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Orleans;
using IntoChat.Sdk.UI.Rules;
using IntoChat.Sdk.UI.Synapses;

await foreach (var ev in Brain.On<DataQueryRequested>(ct: ct))
{
    var req = ev.Signal;
    var readOnly = string.Equals(req.SourceKind, "sqlite", StringComparison.OrdinalIgnoreCase);
    await Brain.SendAsync(new DataQueryTableReady(req.SourceKind, req.QueryText, readOnly), ct);
}

public sealed record DataQueryRequested(string SourceKind, string QueryText) : Signal;

public sealed record DataQueryTableReady(string SourceKind, string QueryText, bool ReadOnly) : Signal;
