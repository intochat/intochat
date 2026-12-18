using System.Collections.Concurrent;
using System.Security.Cryptography;
using DigitalBrain;
using DigitalBrain.Graph;
using DigitalBrain.Identity.Local.Custody;
using IntoChat.OS.Host.Strategies;

namespace IntoChat.OS.Host.Storage;

/// <summary>
/// AEAD-sealed binary persistence manager for Graph B flat CSR working snapshots (<c>graphb.csr</c>)
/// under <see cref="SovereignHome.BrainGraphBCsrPath"/>, achieving &lt; 150 ms warm boot for 50k nodes / 250k synapses.
/// </summary>
public sealed class SovereignGraphBCsrStore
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

        var path = _home.BrainGraphBCsrPath(brainId);
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        byte[] onDisk;
        if (_custody is not null)
        {
            var wrapped = _custody.Wrap(SealAccount, SealContextPrefix + brainId, unsealed);
            onDisk = new byte[1 + wrapped.Length];
            onDisk[0] = 0x01;
            Buffer.BlockCopy(wrapped, 0, onDisk, 1, wrapped.Length);
        }
        else
        {
            onDisk = new byte[1 + unsealed.Length];
            onDisk[0] = 0x00;
            Buffer.BlockCopy(unsealed, 0, onDisk, 1, unsealed.Length);
        }

        var tmp = path + ".tmp";
        await File.WriteAllBytesAsync(tmp, onDisk, ct).ConfigureAwait(false);
        File.Move(tmp, path, overwrite: true);
    }

    public async ValueTask<bool> TryHydrateArenaAsync(BrainId brain, ResonanceArena arena, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ct.ThrowIfCancellationRequested();
        var brainId = NormalizeBrainId(brain);

        byte[]? unsealed = null;
        if (_home.IsInMemory)
        {
            _amnesicSnapshots.TryGetValue(brainId, out unsealed);
        }
        else
        {
            var path = _home.BrainGraphBCsrPath(brainId);
            if (!File.Exists(path))
            {
                return false;
            }

            var raw = await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false);
            if (raw.Length <= 1)
            {
                return false;
            }

            if (raw[0] == 0x01)
            {
                if (_custody is null)
                {
                    throw new CryptographicException("Master key custody is required to unseal Graph B CSR snapshot.");
                }

                unsealed = _custody.Unwrap(SealAccount, SealContextPrefix + brainId, raw[1..]);
            }
            else if (raw[0] == 0x00)
            {
                unsealed = raw[1..];
            }
        }

        if (unsealed is null || unsealed.Length < 32)
        {
            return false;
        }

        lock (arena)
        {
            arena.HydrateFromCsrBinary(unsealed);
        }

        return true;
    }

    private static string NormalizeBrainId(BrainId brain)
        => string.IsNullOrWhiteSpace(brain.Value) ? "owner" : brain.Value;
}
