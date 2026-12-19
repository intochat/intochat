using System.Buffers.Binary;
using System.Text.Json;
using DigitalBrain.Identity.Local.Custody;
using DigitalBrain.State;
using IntoChat.OS.Host.Strategies;

namespace IntoChat.OS.Host.Storage;

internal sealed partial class BrainSlabArena
{
    public async ValueTask AppendWalOrCompactAsync(
        SovereignHome home, IMasterKeyCustody? custody, IReadOnlyList<PersistedVectorWalDelta> deltas, CancellationToken ct)
    {
        if (home.IsInMemory || deltas.Count == 0) { return; }
        if (!File.Exists(home.BrainVectorSlabPath(brainId)) || (_walFramesSinceCompact + deltas.Count) >= WalCompactionThreshold)
        {
            await CompactAndPersistFullSlabAsync(home, custody, ct).ConfigureAwait(false);
            return;
        }
        var walPath = home.BrainVectorWalPath(brainId);
        if (Path.GetDirectoryName(walPath) is { Length: > 0 } dir) { _ = Directory.CreateDirectory(dir); }
        var bytes = SerializeWalFrames(custody, deltas);
        await using var fs = new FileStream(walPath, FileMode.Append, FileAccess.Write, FileShare.Read, 8192, useAsync: true);
        await fs.WriteAsync(bytes, ct).ConfigureAwait(false);
        await fs.FlushAsync(ct).ConfigureAwait(false);
    }

    public async ValueTask CompactAndPersistFullSlabAsync(SovereignHome home, IMasterKeyCustody? custody, CancellationToken ct)
    {
        if (home.IsInMemory) { return; }
        DefragmentSlab();
        var unsealed = SerializeBaseSlab();
        var onDisk = CustodySealedFileStore.WrapPayload(custody, SealAccount, SealContextPrefix + brainId, unsealed);
        await CustodySealedFileStore.WriteAtomicAsync(home.BrainVectorSlabPath(brainId), onDisk, ct).ConfigureAwait(false);
        var walPath = home.BrainVectorWalPath(brainId);
        if (File.Exists(walPath)) { File.Delete(walPath); }
        _walFramesSinceCompact = 0;
    }

    private byte[] SerializeWalFrames(IMasterKeyCustody? custody, IReadOnlyList<PersistedVectorWalDelta> deltas)
    {
        using var frameStream = new MemoryStream();
        Span<byte> lenPrefix = stackalloc byte[4];
        foreach (var delta in deltas)
        {
            var json = JsonSerializer.SerializeToUtf8Bytes(delta, SlabVectorJsonContext.Default.PersistedVectorWalDelta);
            var framed = CustodySealedFileStore.WrapPayload(custody, SealAccount, WalSealContextPrefix + brainId, json);
            BinaryPrimitives.WriteInt32LittleEndian(lenPrefix, framed.Length);
            frameStream.Write(lenPrefix);
            frameStream.Write(framed);
            _walFramesSinceCompact++;
        }
        return frameStream.ToArray();
    }

    private void DefragmentSlab()
    {
        var activeFloats = _entries.Sum(static e => e.VectorLength);
        var compactedSlab = new float[Math.Max(1024, activeFloats)];
        var cursor = 0;
        for (var i = 0; i < _entries.Count; i++)
        {
            var e = _entries[i];
            if (e.VectorLength > 0) { _slab.AsSpan(e.VectorOffset, e.VectorLength).CopyTo(compactedSlab.AsSpan(cursor, e.VectorLength)); }
            _entries[i] = e with { VectorOffset = cursor };
            cursor += e.VectorLength;
        }
        _slab = compactedSlab;
        _slabUsed = cursor;
    }

    private byte[] SerializeBaseSlab()
    {
        var metaBytes = JsonSerializer.SerializeToUtf8Bytes(_entries, SlabVectorJsonContext.Default.ListPersistedSlabMetadataEntry);
        var floatBytesLen = _slabUsed * sizeof(float);
        var unsealed = new byte[12 + floatBytesLen + metaBytes.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(unsealed.AsSpan(0, 4), SlabMagic);
        BinaryPrimitives.WriteInt32LittleEndian(unsealed.AsSpan(4, 4), _slabUsed);
        BinaryPrimitives.WriteInt32LittleEndian(unsealed.AsSpan(8, 4), metaBytes.Length);
        if (floatBytesLen > 0) { Buffer.BlockCopy(_slab, 0, unsealed, 12, floatBytesLen); }
        Buffer.BlockCopy(metaBytes, 0, unsealed, 12 + floatBytesLen, metaBytes.Length);
        return unsealed;
    }

    private void LoadBaseSlabFile(string path, IMasterKeyCustody? custody)
    {
        var raw = CustodySealedFileStore.UnwrapPayload(custody, SealAccount, SealContextPrefix + brainId, File.ReadAllBytes(path), "Master key custody is required to unseal vector slab.");
        if (raw.Length < 12 || BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(0, 4)) != SlabMagic) { return; }
        var floatCount = BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(4, 4));
        var jsonByteLen = BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(8, 4));
        var floatByteLen = floatCount * sizeof(float);
        if (floatCount < 0 || jsonByteLen < 0 || 12 + floatByteLen + jsonByteLen > raw.Length) { return; }
        _slab = new float[Math.Max(1024, floatCount)];
        if (floatByteLen > 0) { Buffer.BlockCopy(raw, 12, _slab, 0, floatByteLen); }
        _slabUsed = floatCount;
        HydrateLoadedMetadata(raw.AsSpan(12 + floatByteLen, jsonByteLen));
    }

    private void HydrateLoadedMetadata(ReadOnlySpan<byte> metaJson)
    {
        var meta = JsonSerializer.Deserialize(metaJson, SlabVectorJsonContext.Default.ListPersistedSlabMetadataEntry);
        if (meta is null) { return; }
        _entries.Clear();
        _indexByKey.Clear();
        for (var i = 0; i < meta.Count; i++)
        {
            var e = meta[i];
            _entries.Add(e);
            _indexByKey[ComposeKey(e.Collection, e.EntryId)] = i;
        }
    }

    private void ReplayWalFile(string walPath, IMasterKeyCustody? custody)
    {
        var bytes = File.ReadAllBytes(walPath);
        var pos = 0;
        while (pos + 4 <= bytes.Length)
        {
            var frameLen = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(pos, 4));
            pos += 4;
            if (frameLen <= 1 || pos + frameLen > bytes.Length) { break; }
            ApplyWalFrame(bytes.AsSpan(pos, frameLen).ToArray(), custody);
            pos += frameLen;
        }
    }

    private void ApplyWalFrame(byte[] frame, IMasterKeyCustody? custody)
    {
        var jsonBytes = UnwrapWalFrame(frame, custody);
        if (jsonBytes is null) { return; }
        var delta = JsonSerializer.Deserialize(jsonBytes, SlabVectorJsonContext.Default.PersistedVectorWalDelta);
        if (delta is null) { return; }
        if (delta.IsInhibition) { _ = Inhibit(delta.EntryId, delta.InhibitedAtUnixMs ?? 1L, string.IsNullOrWhiteSpace(delta.Collection) ? null : delta.Collection); }
        else { UpsertBatch(delta.Collection, [new VectorCompassEntry(delta.EntryId, delta.Kind, delta.Title, delta.Text, delta.Vector ?? [], delta.OccurredAtUnixMs, delta.Metadata)]); }
        _walFramesSinceCompact++;
    }

    private byte[]? UnwrapWalFrame(byte[] frame, IMasterKeyCustody? custody) => frame[0] switch
    {
        CustodySealedFileStore.SealedMarker => custody?.Unwrap(SealAccount, WalSealContextPrefix + brainId, frame[1..]),
        CustodySealedFileStore.PlainMarker => frame[1..],
        _ => null,
    };
}
