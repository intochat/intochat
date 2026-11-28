using DigitalBrain.Brains;
using DigitalBrain.Capabilities.Secrets;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;

namespace IntoChat.OS.Modules.Identity.Secrets;

// The vault of an unclaimed try-* guest: process RAM only, never written to disk, a neuron or Postgres. A guest's principal is its
// brain id, so entries are keyed by that owner and live exactly as long as the registry keeps the brain: every write and every
// count first drops owners whose ephemeral brain has expired or been evicted, and a read of an expired owner forgets it. Claiming
// the brain hands the entries to the durable vault (PromoteAsync) and then forgets them.
internal sealed class EphemeralSecretStore(Func<IBrainResidencyRegistry?> registry)
{
    internal const int MaxSecretsPerBrain = 32;
    internal const int MaxValueLength = 16 * 1024;

    private readonly Lock gate = new();
    private readonly Dictionary<string, Dictionary<string, GuestSecret>> owners = new(StringComparer.Ordinal);

    internal sealed record GuestSecret(string Name, string Label, string Value);

    // Whether owner is a live guest brain this store may hold secrets for.
    public bool Holds(string? owner)
        => GuestSurface.IsGuestPrincipal(owner) && registry() is { } live && live.TryGetEphemeral(owner!, out _);

    public SecretRef Set(string owner, string name, string label, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        if (value.Length > MaxValueLength) { throw new ArgumentException("A guest secret is at most 16 KiB.", nameof(value)); }
        if (!Holds(owner)) { throw new InvalidOperationException("Only a live guest brain keeps secrets in RAM."); }
        var resolvedLabel = string.IsNullOrEmpty(label) ? name : label;
        lock (gate)
        {
            Sweep();
            if (!owners.TryGetValue(owner, out var secrets)) { owners[owner] = secrets = new(StringComparer.Ordinal); }
            if (!secrets.ContainsKey(name) && secrets.Count >= MaxSecretsPerBrain)
            { throw new InvalidOperationException($"A guest brain keeps at most {MaxSecretsPerBrain} secrets; save your brain to store more."); }
            secrets[name] = new(name, resolvedLabel, value);
        }
        return Reference(owner, name, resolvedLabel);
    }

    public bool Remove(string owner, string name)
    {
        lock (gate)
        {
            Sweep();
            return owners.TryGetValue(owner, out var secrets) && secrets.Remove(name);
        }
    }

    public string? Resolve(string owner, string name)
    {
        if (!Holds(owner)) { Forget(owner); return null; }
        lock (gate)
        {
            return owners.TryGetValue(owner, out var secrets) && secrets.TryGetValue(name, out var entry) ? entry.Value : null;
        }
    }

    public IReadOnlyList<string> Values(string owner)
    {
        lock (gate)
        {
            return owners.TryGetValue(owner, out var secrets) ? [.. secrets.Values.Select(e => e.Value)] : [];
        }
    }

    // Moves owner's RAM secrets into the durable vault on claim: a name the vault already holds keeps the vault's value (the
    // claiming person's own secret is never overwritten), every other name is stored, and RAM forgets the guest only once every
    // write succeeded. A failed write leaves RAM as it was, so the claim can fail and be retried without losing anything.
    public async Task<int> PromoteAsync(string owner, Func<string, Task<bool>> durableHolds, Func<GuestSecret, Task> storeDurably)
    {
        ArgumentNullException.ThrowIfNull(durableHolds);
        ArgumentNullException.ThrowIfNull(storeDurably);
        GuestSecret[] snapshot;
        lock (gate)
        {
            snapshot = owners.TryGetValue(owner, out var secrets) ? [.. secrets.Values] : [];
        }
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
        lock (gate) { owners.Remove(owner); }
    }

    internal int Count
    {
        get { lock (gate) { Sweep(); return owners.Values.Sum(s => s.Count); } }
    }

    public static SecretRef Reference(string owner, string name, string label)
        => new() { Reference = $"secret://{owner}/{name}", Label = label, Status = SecretStatus.Set };

    // Caller holds the gate.
    private void Sweep()
    {
        var live = registry();
        foreach (var owner in owners.Keys.ToArray())
        {
            if (live is null || !live.TryGetEphemeral(owner, out _)) { owners.Remove(owner); }
        }
    }
}
