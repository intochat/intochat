using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.Apps.Signals;

namespace IntoChat.OS.Modules.Apps;

[Neuron("apps.ino-records")]
internal sealed class InoRecordsNeuron : Neuron<InoRecords>, IInoRecords
{
    public Task<InoRecords> Read() => Task.FromResult(State);

    public async Task Write(InoRecords records)
    {
        ArgumentNullException.ThrowIfNull(records);
        ArgumentNullException.ThrowIfNull(records.Links);
        AppRecordsOwner.Require(Id.FullKey(), Context.Caller);
        await Save(records with { Links = [.. records.Links.TakeLast(IInoRecords.MaxLinksKept)] }, new InoRecordsChanged());
    }
}

internal static class AppRecordsOwner
{
    public static void Require(string key, Caller? caller)
    {
        if (caller is null || !BrainKey.BelongsTo(key, caller.Brain.Value)) { throw Refused(); }
        var allowed = caller.Actor switch
        {
            Actor.Person or Actor.Kernel => true,
            Actor.App app => !string.IsNullOrEmpty(app.Key) && key.StartsWith(app.Key + "/", StringComparison.Ordinal),
            _ => false,
        };
        if (!allowed) { throw Refused(); }
    }

    private static UnauthorizedAccessException Refused() => new("Only the owning brain and app may write these records.");
}
