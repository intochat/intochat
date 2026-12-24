namespace IntoChat.Sdk.Secrets;

public readonly record struct ScopedSecretRef(string Key)
{
    public override string ToString() => Key;
}

public interface ISecretVault
{
    ValueTask<ScopedSecretRef> SetAsync(string key, string value, CancellationToken ct = default);

    ValueTask<string?> GetAsync(ScopedSecretRef reference, CancellationToken ct = default);

    ValueTask DeleteAsync(ScopedSecretRef reference, CancellationToken ct = default);
}

public interface ISecretBackend
{
    string BackendId { get; }

    ValueTask<bool> IsReadyAsync(CancellationToken ct = default);

    ValueTask WriteAsync(string scopedKey, ReadOnlyMemory<byte> value, CancellationToken ct = default);

    ValueTask<ReadOnlyMemory<byte>?> ReadAsync(string scopedKey, CancellationToken ct = default);

    ValueTask DeleteAsync(string scopedKey, CancellationToken ct = default);
}
