using System.Collections.Concurrent;
using IntoChat.Access;
using IntoChat.Sdk.Secrets;

namespace IntoChat.Software.Settings.Specs;

internal sealed class FakeVaultPort : ISecretVaultPort
{
    private readonly ConcurrentDictionary<string, string> _values = new(StringComparer.OrdinalIgnoreCase);

    public bool Contains(string name) => _values.ContainsKey(name);

    public Task<SecretVaultResult> Set(string name, string label, string value, CancellationToken cancellationToken)
    {
        _values[name] = value;
        return Task.FromResult(SecretVaultResult.Stored(new SecretRef
        {
            Reference = $"secret://owner/{name}",
            Label = label,
            Status = SecretStatus.Set,
        }));
    }

    public Task<SecretVaultStatus> Remove(string name, CancellationToken cancellationToken)
    {
        _values.TryRemove(name, out _);
        return Task.FromResult(SecretVaultStatus.Ok);
    }

    public Task<SecretVaultResult> Resolve(SecretRef secret, CancellationToken cancellationToken)
        => Task.FromResult(SecretVaultResult.Denied);

    public Task<SecretMetadata[]> List(CancellationToken cancellationToken)
        => Task.FromResult(_values
            .Select(kv => new SecretMetadata(
                kv.Key,
                kv.Key,
                kv.Value.Length >= 8 ? kv.Value[^4..] : null,
                DateTimeOffset.UnixEpoch))
            .ToArray());
}
