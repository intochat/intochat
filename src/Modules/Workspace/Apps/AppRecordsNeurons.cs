namespace IntoChat.OS.Modules.Apps;

// The store behind Ino's records.
[DigitalBrain.Neurons.Neuron("apps.ino-records")]
internal sealed class InoRecordsNeuron : DigitalBrain.Neurons.Neuron<InoRecords>, IInoRecords
{
    public Task<InoRecords> Read() => Task.FromResult(State);

    public async Task Write(InoRecords records)
    {
        ArgumentNullException.ThrowIfNull(records);
        ArgumentNullException.ThrowIfNull(records.Links);
        AppRecordsOwner.Require(Id.FullKey(), Context.Caller);
        // Ino keeps the newest links only.
        await Save(records with { Links = [.. records.Links.TakeLast(IInoRecords.MaxLinksKept)] }, new InoRecordsChanged());
    }
}

// Only the owning app ({brain}/apps/{app}/…), its brain's person or its brain's platform writes; every other caller kind, another
// brain and a call with no stamped caller are refused.
internal static class AppRecordsOwner
{
    public static void Require(string key, DigitalBrain.Access.Caller? caller)
    {
        if (caller is null) { throw Refused(); }
        if (!DigitalBrain.Brains.BrainKey.BelongsTo(key, caller.Brain.Value)) { throw Refused(); }
        var allowed = caller.Actor switch
        {
            DigitalBrain.Access.Actor.Person or DigitalBrain.Access.Actor.Kernel => true,
            DigitalBrain.Access.Actor.App app => !string.IsNullOrEmpty(app.Key) && key.StartsWith(app.Key + "/", System.StringComparison.Ordinal),
            _ => false,
        };
        if (!allowed) { throw Refused(); }
    }

    private static System.UnauthorizedAccessException Refused() => new("Only the owning brain and app may write these records.");
}
