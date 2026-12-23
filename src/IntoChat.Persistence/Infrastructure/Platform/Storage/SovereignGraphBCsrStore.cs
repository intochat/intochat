using System.Collections.Concurrent;
using IntoChat.Host.Custody;
using IntoChat.Host.Strategies;
using IntoChat.Modules.AI.Resonance;

namespace IntoChat.Host.Storage;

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

    public async ValueTask SaveSnapshotAsync(BrainId brain, ReadOnlyMemory<byte> payload, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var brainId = NormalizeBrainId(brain);
        var unsealed = payload.ToArray();

        if (_home.IsInMemory)
        {
            _amnesicSnapshots[brainId] = unsealed;
            return;
        }

        var onDisk = CustodySealedFileStore.WrapPayload(_custody, SealAccount, SealContextPrefix + brainId, unsealed);
        await CustodySealedFileStore.WriteAtomicAsync(_home.BrainGraphBCsrPath(brainId), onDisk, ct).ConfigureAwait(false);
    }

    public async ValueTask<byte[]?> TryLoadSnapshotAsync(BrainId brain, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var unsealed = await ReadHydrationPayloadAsync(NormalizeBrainId(brain), ct).ConfigureAwait(false);
        return unsealed is { Length: >= 32 } ? unsealed : null;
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
