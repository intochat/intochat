using System.Collections.Concurrent;
using DigitalBrain.Brains;
using DigitalBrain.Runtime.Orleans.Synapses;
using Microsoft.Extensions.DependencyInjection;
using Orleans.Storage;

namespace DigitalBrain.Runtime.Orleans.Storage;

internal sealed class OrleansBrainCoordinator(
    IServiceProvider services,
    RuntimeOptions runtime,
    JournalPayloads payloads,
    TimeProvider time,
    IRetentionPolicy retention,
    IBrainResidencyRegistry? residency = null,
    BrainStorageKeys? keys = null) : IBrainResidencyStorage, IDisposable
{
    internal const string BroadcastProviderName = "BrainUi";

    private readonly ConcurrentDictionary<string, OrleansBrainJournal> _journals = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, EphemeralGrainStorage> _ephemeralStores = new(StringComparer.Ordinal);

    internal Action<OrleansBrainJournal>? OnJournalCreated { get; set; }

    public JournalPayloads Payloads => payloads;

    public IReadOnlyCollection<OrleansBrainJournal> Opened => [.. _journals.Values];

    public OrleansBrainJournal For(string brainId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        return _journals.GetOrAdd(brainId, CreateJournal);
    }

    public OrleansBrainJournal? TryOpen(string brainId)
        => !string.IsNullOrWhiteSpace(brainId) && _journals.TryGetValue(brainId, out var journal) ? journal : null;

    internal IGrainStorage ResolveBackingStore(string brainId)
        => residency is not null && residency.TryGetEphemeral(brainId, out _)
            ? _ephemeralStores.GetOrAdd(brainId, static _ => new EphemeralGrainStorage())
            : ResolveDurableStore();

    internal IGrainStorage ResolveDurableStore()
        => services.GetKeyedService<IGrainStorage>(runtime.PlatformGrainStorage)
            ?? throw new InvalidOperationException($"Grain store '{runtime.PlatformGrainStorage}' is not registered.");

    internal async Task<byte[]?> TryGetEncryptionKeyAsync(string brainId, IGrainStorage store, CancellationToken ct)
    {
        if (store is EphemeralGrainStorage || keys is null || string.IsNullOrEmpty(brainId) || brainId.Contains('/', StringComparison.Ordinal))
        {
            return null;
        }

        try
        {
            return await keys.GetOrCreate(brainId, ct).ConfigureAwait(false);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    public async Task PromoteAsync(string brainId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        if (!_ephemeralStores.TryRemove(brainId, out var ephemeral))
        {
            return;
        }

        var durable = ResolveDurableStore();
        var key = await TryGetEncryptionKeyAsync(brainId, durable, ct).ConfigureAwait(false);

        if (_journals.TryGetValue(brainId, out var journal))
        {
            await journal.PromoteToDurableAsync(ephemeral, durable, key, ct).ConfigureAwait(false);
            return;
        }

        await ephemeral.CopyAllToAsync(
            durable,
            (rawGrain, stateName, stored) => OrleansBrainJournal.SealPromotedRecord(brainId, rawGrain, stateName, stored, key),
            ct).ConfigureAwait(false);
    }

    public Task EvictAsync(string brainId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        if (residency is not null && !residency.TryGetEphemeral(brainId, out _))
        {
            return Task.CompletedTask;
        }

        _ = _ephemeralStores.TryRemove(brainId, out _);
        if (_journals.TryRemove(brainId, out var removed))
        {
            removed.Dispose();
        }

        return Task.CompletedTask;
    }

    public void Dispose()
    {
        foreach (var (_, journal) in _journals)
        {
            journal.Dispose();
        }

        _journals.Clear();
    }

    public long GetMemoryUsedBytes(string brainId)
        => TryOpen(brainId)?.EstimatedSignalBytes ?? 0;

    private OrleansBrainJournal CreateJournal(string brainId)
    {
        var journal = new OrleansBrainJournal(this, new BrainId(brainId), payloads, time, retention);
        OnJournalCreated?.Invoke(journal);
        return journal;
    }
}
