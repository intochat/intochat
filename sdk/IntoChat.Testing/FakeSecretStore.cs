using System.Collections.Concurrent;

namespace IntoChat.Testing;

public sealed class FakeSecretStore
{
    private readonly ConcurrentDictionary<string, (string Label, string Value)> _secrets = new(StringComparer.Ordinal);

    public Task<string> SetAsync(string name, string label, string plaintextValue, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        _secrets[name] = (label, plaintextValue);
        return Task.FromResult($"secret://{name}");
    }

    public Task<string?> FindAsync(string name, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(_secrets.ContainsKey(name) ? $"secret://{name}" : null);
    }

    public Task RemoveAsync(string name, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        _ = _secrets.TryRemove(name, out _);
        return Task.CompletedTask;
    }

    public bool TryGetPlaintext(string name, out string value)
    {
        if (_secrets.TryGetValue(name, out var entry))
        {
            value = entry.Value;
            return true;
        }

        value = string.Empty;
        return false;
    }
}
