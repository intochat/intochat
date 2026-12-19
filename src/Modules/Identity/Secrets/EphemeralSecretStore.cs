using DigitalBrain.Brains;
using DigitalBrain.Capabilities.Secrets;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;

namespace IntoChat.OS.Modules.Identity.Secrets;

internal sealed class EphemeralSecretStore(Func<IBrainResidencyRegistry?> registry)
{
    internal const int MaxSecretsPerBrain = 32;
    internal const int MaxValueLength = 16 * 1024;

    private readonly Lock _gate = new();
    private readonly Dictionary<string, Dictionary<string, GuestSecret>> _owners = new(StringComparer.Ordinal);

    internal sealed record GuestSecret(string Name, string Label, string Value);

    public bool Holds(string? owner)
        => GuestSurface.IsGuestPrincipal(owner) && registry() is { } live && live.TryGetEphemeral(owner!, out _);

    public SecretRef Set(string owner, string name, string label, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        if (value.Length > MaxValueLength) { throw new ArgumentException("A guest secret is at most 16 KiB.", nameof(value)); }
        if (!Holds(owner)) { throw new InvalidOperationException("Only a live guest brain keeps secrets in RAM."); }
        var resolvedLabel = string.IsNullOrEmpty(label) ? name : label;
        lock (_gate)
        {
            Sweep();
            if (!_owners.TryGetValue(owner, out var secrets)) { _owners[owner] = secrets = new(StringComparer.Ordinal); }
            if (!secrets.ContainsKey(name) && secrets.Count >= MaxSecretsPerBrain)
            {
                throw new InvalidOperationException($"A guest brain keeps at most {MaxSecretsPerBrain} secrets; save your brain to store more.");
            }

            secrets[name] = new(name, resolvedLabel, value);
        }

        return Reference(owner, name, resolvedLabel);
    }

    public bool Remove(string owner, string name)
    {
        lock (_gate)
        {
            Sweep();
            return _owners.TryGetValue(owner, out var secrets) && secrets.Remove(name);
        }
    }

    public string? Resolve(string owner, string name)
    {
        if (!Holds(owner)) { Forget(owner); return null; }
        lock (_gate)
        {
            return _owners.TryGetValue(owner, out var secrets) && secrets.TryGetValue(name, out var entry) ? entry.Value : null;
        }
    }

    public IReadOnlyList<string> Values(string owner)
    {
        lock (_gate)
        {
            return _owners.TryGetValue(owner, out var secrets) ? [.. secrets.Values.Select(e => e.Value)] : [];
        }
    }

    public async Task<int> PromoteAsync(string owner, Func<string, Task<bool>> durableHolds, Func<GuestSecret, Task> storeDurably)
    {
        ArgumentNullException.ThrowIfNull(durableHolds);
        ArgumentNullException.ThrowIfNull(storeDurably);
        GuestSecret[] snapshot;
        lock (_gate) { snapshot = _owners.TryGetValue(owner, out var secrets) ? [.. secrets.Values] : []; }

        var stored = 0;
        foreach (var secret in snapshot)
        {
            if (await durableHolds(secret.Name).ConfigureAwait(false)) { continue; }
            await storeDurably(secret).ConfigureAwait(false);
            stored++;
        }

        Forget(owner);
        return stored;
    }

    public void Forget(string owner)
    {
        lock (_gate) { _owners.Remove(owner); }
    }

    internal int Count
    {
        get { lock (_gate) { Sweep(); return _owners.Values.Sum(s => s.Count); } }
    }

    public static SecretRef Reference(string owner, string name, string label)
        => new() { Reference = $"secret://{owner}/{name}", Label = label, Status = SecretStatus.Set };

    private void Sweep()
    {
        var live = registry();
        foreach (var owner in _owners.Keys.ToArray())
        {
            if (live is null || !live.TryGetEphemeral(owner, out _)) { _owners.Remove(owner); }
        }
    }
}
