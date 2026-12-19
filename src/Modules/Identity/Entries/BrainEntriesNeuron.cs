using System.Text;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Capabilities.Connections.Sealing;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Runtime.Orleans.Capabilities;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.Identity.Contracts.Entries;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Identity.Entries;

[GenerateSerializer, Alias("brain.entry")]
internal sealed record StoredEntry(
    [property: Id(0)] string Name,
    [property: Id(1)] EntryKind Kind,
    [property: Id(2)] string? Value,
    [property: Id(3)] SealedSecret? Sealed,
    [property: Id(4)] string? Tail,
    [property: Id(5)] DateTimeOffset UpdatedAt);

[GenerateSerializer, Alias("brain.entries-state")]
internal sealed class BrainEntriesState
{
    [Id(0)] public StoredEntry[] Entries { get; set; } = [];
    [Id(1)] public long Version { get; set; }
}

[GrainType("brain.entries")]
internal sealed class BrainEntriesNeuron(
    [PersistentState(BrainEntriesNeuron.StateName, IntoChatOSNames.PlatformGrainStorage)] IPersistentState<BrainEntriesState> store,
    IBrainSecretSealer sealer,
    IReadOnlyList<IntegrationSchema> integrations,
    TimeProvider clock,
    ILogger<BrainEntriesNeuron> logger,
    ICallerAmbient callers) : Grain, IBrainEntries
{
    internal const string StateName = "entries";

    public Task<EntrySummary[]> List()
    {
        RefuseAppCalls();
        return Task.FromResult<EntrySummary[]>([.. store.State.Entries
            .OrderBy(entry => entry.Name, StringComparer.Ordinal)
            .Select(entry => new EntrySummary(entry.Name, entry.Kind, IsSet: true,
                entry.Kind == EntryKind.Variable ? entry.Value : null,
                entry.Kind == EntryKind.Secret ? entry.Tail : null,
                entry.UpdatedAt))]);
    }

    public async Task Put(string name, EntryKind kind, string value)
    {
        RefuseAppCalls();
        Validate(name, kind, value);
        var brain = this.GetPrimaryKeyString();
        var now = clock.GetUtcNow();
        var entry = kind == EntryKind.Secret
            ? new StoredEntry(name, kind, null, await sealer.Seal(brain, name, value), Tail(value), now)
            : new StoredEntry(name, kind, value, null, null, now);
        store.State.Entries = [.. store.State.Entries.Where(existing => existing.Name != name), entry];
        store.State.Version++;
        await store.WriteStateAsync();
        Audit("put", name, kind);
    }

    public async Task Remove(string name)
    {
        RefuseAppCalls();
        if (!store.State.Entries.Any(entry => entry.Name == name)) { return; }
        var kind = store.State.Entries.First(entry => entry.Name == name).Kind;
        store.State.Entries = [.. store.State.Entries.Where(entry => entry.Name != name)];
        store.State.Version++;
        await store.WriteStateAsync();
        Audit("remove", name, kind);
    }

    public async Task<string?> Release(string name)
    {
        if (!CallerRules.IsKernel(callers.Current))
        {
            throw new UnauthorizedAccessException("Only trusted platform code can release a brain entry.");
        }

        if (store.State.Entries.FirstOrDefault(entry => entry.Name == name) is not { } entry) { return null; }
        Audit("release", name, entry.Kind);
        return entry.Kind == EntryKind.Variable ? entry.Value : await sealer.Open(this.GetPrimaryKeyString(), entry.Sealed!);
    }

    public Task<long> Version() => Task.FromResult(store.State.Version);

    private static string? Tail(string value)
    {
        var runes = value.EnumerateRunes().ToArray();
        return runes.Length < 8 ? null : string.Concat(runes[^4..].Select(rune => rune.ToString()));
    }

    private void Validate(string name, EntryKind kind, string value)
    {
        if (!BrainEntries.IsValidName(name)) { throw new ArgumentException("An entry name must match ^[A-Za-z_][A-Za-z0-9_.:-]{0,63}$.", nameof(name)); }
        if (!Enum.IsDefined(kind)) { throw new ArgumentException("Unknown entry kind.", nameof(kind)); }
        if (string.IsNullOrEmpty(value)) { throw new ArgumentException($"Entry '{name}' needs a value.", nameof(value)); }
        var limit = kind == EntryKind.Secret ? BrainEntries.MaxSecretBytes : BrainEntries.MaxVariableBytes;
        if (Encoding.UTF8.GetByteCount(value) > limit) { throw new ArgumentException($"Entry '{name}' exceeds {limit} bytes.", nameof(value)); }
        if (!name.StartsWith(BrainEntries.ProviderPrefix, StringComparison.Ordinal)) { return; }
        if (kind != EntryKind.Secret) { throw new ArgumentException($"'{BrainEntries.ProviderPrefix}' entries are API keys and must be secrets.", nameof(kind)); }
        var provider = name[BrainEntries.ProviderPrefix.Length..];
        if (!integrations.Any(integration => integration.Id == provider)) { throw new ArgumentException($"No composed provider is named '{provider}'.", nameof(name)); }
    }

    private void RefuseAppCalls()
    {
        if (Grants.CapabilityGrantPolicy.IsAppCaller(callers.Current))
        {
            throw new UnauthorizedAccessException("Installed apps cannot use brain entries.");
        }
    }

    private void Audit(string operation, string name, EntryKind kind)
    {
        var actor = callers.Current is { } current ? current.For?.Principal ?? current.Actor.GetType().Name : "none";
        logger.LogInformation("Brain entry {Operation} for {Entry} ({Kind}) in {Brain} by {Actor}.",
            operation, name, kind, this.GetPrimaryKeyString(), actor);
    }
}
