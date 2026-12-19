using System.Collections.Concurrent;
using DigitalBrain;
using DigitalBrain.Graph;
using DigitalBrain.Identity.Local.Custody;
using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Modules.AI.Resonance;

namespace IntoChat.OS.Host.Storage;

public sealed class SovereignGraphBCsrStore : IGraphBCsrStore
{
    private const string SealAccount = "sovereign-graphb";
    private const string SealContextPrefix = "IntoChatOS.GraphBCsr.v1:";

    private readonly SovereignHome _home;
    private readonly IMasterKeyCustody? _custody;
    private readonly ConcurrentDictionary<string, byte[]> _amnesicSnapshots = new(StringComparer.Ordinal);

    public SovereignGraphBCsrStore(SovereignHome home, IMasterKeyCustody? custody = null)
    {
        _home = home ?? throw new ArgumentNullException(nameof(home));
        _custody = custody;
    }

    public SovereignHome Home => _home;

    public async ValueTask SaveArenaSnapshotAsync(BrainId brain, ResonanceArena arena, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ct.ThrowIfCancellationRequested();
        var brainId = NormalizeBrainId(brain);

        byte[] unsealed;
        lock (arena)
        {
            unsealed = arena.ExportCsrBinary();
        }

        if (_home.IsInMemory)
        {
            _amnesicSnapshots[brainId] = unsealed;
            return;
        }

        var onDisk = CustodySealedFileStore.WrapPayload(_custody, SealAccount, SealContextPrefix + brainId, unsealed);
        await CustodySealedFileStore.WriteAtomicAsync(_home.BrainGraphBCsrPath(brainId), onDisk, ct).ConfigureAwait(false);
    }

    public async ValueTask<bool> TryHydrateArenaAsync(BrainId brain, ResonanceArena arena, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ct.ThrowIfCancellationRequested();
        var unsealed = await ReadHydrationPayloadAsync(NormalizeBrainId(brain), ct).ConfigureAwait(false);
        if (unsealed is null || unsealed.Length < 32) { return false; }
        lock (arena) { arena.HydrateFromCsrBinary(unsealed); }
        return true;
    }

    private async ValueTask<byte[]?> ReadHydrationPayloadAsync(string brainId, CancellationToken ct)
    {
        if (_home.IsInMemory) { return _amnesicSnapshots.TryGetValue(brainId, out var mem) ? mem : null; }
        var path = _home.BrainGraphBCsrPath(brainId);
        if (!File.Exists(path)) { return null; }
        var raw = await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false);
        return CustodySealedFileStore.TryUnwrapOrNull(_custody, SealAccount, SealContextPrefix + brainId, raw);
    }

    private static string NormalizeBrainId(BrainId brain)
        => string.IsNullOrWhiteSpace(brain.Value) ? "owner" : brain.Value;
}
