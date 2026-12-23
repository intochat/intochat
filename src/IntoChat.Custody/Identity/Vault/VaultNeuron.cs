using System.Text;
using IntoChat.Access;
using IntoChat.Capabilities.Secrets;
using IntoChat.Host.Custody;
using IntoChat.Neurons;

namespace IntoChat.Host.Vault;

[Neuron(IVault.Type, State = "mydata.state")]
public sealed class VaultNeuron(
    IMasterKeyCustody custody,
    SecretEnvelope? envelope = null,
    ISecretStoreBackend? backend = null,
    CachingSecretValueSource? redactionCache = null,
    TimeProvider? clock = null) : Neuron<VaultState>, IVault
{
    private const int SecretFieldKind = 1;
    private readonly SecretEnvelope _envelope = envelope ?? new SecretEnvelope(custody);
    private readonly ISecretStoreBackend? _backend = backend;
    private readonly CachingSecretValueSource? _redactionCache = redactionCache;
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    public async Task<SecretRef> Set(string name, string label, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        if (!VaultPolicy.CanStore(Context.Caller, Principal())) { throw new InvalidOperationException("Only the owner can store a secret."); }

        var resolvedLabel = label ?? "";
        var next = NextState();
        if (_backend is not null)
        {
            await _backend.SetAsync(Principal(), name, resolvedLabel, value).ConfigureAwait(true);
        }
        else
        {
            var sealedSecret = _envelope.SealContext(Principal(), FieldContext(name), Encoding.UTF8.GetBytes(value));
            next.Fields[name] = new SecretRecord
            {
                FieldPath = name,
                Kind = SecretFieldKind,
                IsSecret = true,
                Label = resolvedLabel,
                IsSet = true,
                SealedSecret = $"{sealedSecret.KeyId}|{sealedSecret.Cipher}",
                Tail = Tail(value),
                UpdatedAt = _clock.GetUtcNow(),
            };
        }

        await Save(next, new VaultChanged(name)).ConfigureAwait(true);
        _redactionCache?.Invalidate(Principal());
        return new SecretRef { Reference = $"secret://{Principal()}/{name}", Label = resolvedLabel, Status = SecretStatus.Set };
    }

    public async Task Remove(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (!VaultPolicy.CanRemove(Context.Caller, Principal())) { throw new InvalidOperationException("Only the owner or platform can remove a secret."); }

        if (_backend is not null)
        {
            if (!await _backend.RemoveAsync(Principal(), name).ConfigureAwait(true)) { return; }
            await Save(NextState(), new VaultChanged(name)).ConfigureAwait(true);
            _redactionCache?.Invalidate(Principal());
            return;
        }

        if (!State.Fields.ContainsKey(name)) { return; }
        var next = NextState();
        next.Fields.Remove(name);
        await Save(next, new VaultChanged(name)).ConfigureAwait(true);
        _redactionCache?.Invalidate(Principal());
    }

    public async Task<SecretMetadata[]> List()
    {
        if (!VaultPolicy.CanList(Context.Caller, Principal())) { throw new UnauthorizedAccessException("Only the owner can list vault secrets."); }
        if (_backend is not null)
        {
            var entries = await _backend.ListEntriesAsync(Principal()).ConfigureAwait(true);
            return [.. entries.OrderBy(e => e.Name, StringComparer.Ordinal).Select(e => new SecretMetadata(e.Name, e.Label, Tail(e.Value), default))];
        }
        return [.. State.Fields.Values
            .Where(f => f.IsSecret && f.IsSet)
            .OrderBy(f => f.FieldPath, StringComparer.Ordinal)
            .Select(f => new SecretMetadata(f.FieldPath, f.Label, f.Tail, f.UpdatedAt))];
    }

    public Task<long> Version() => Task.FromResult(State.Version);

    public async Task<string> Resolve(SecretRef secret)
    {
        if (!VaultPolicy.CanResolve(Context.Caller, Principal())) { throw new UnauthorizedAccessException("Only a trusted outbound call can resolve a secret."); }
        ArgumentNullException.ThrowIfNull(secret);
        var prefix = $"secret://{Principal()}/";
        if (secret.Reference is null || !secret.Reference.StartsWith(prefix, StringComparison.Ordinal)) { throw new InvalidOperationException("The secret belongs to another owner."); }
        var name = secret.Reference[prefix.Length..];
        if (string.IsNullOrEmpty(name)) { throw new InvalidOperationException("The secret is not present."); }

        if (_backend is not null)
        {
            var entry = await _backend.GetAsync(Principal(), name).ConfigureAwait(true) ?? throw new InvalidOperationException("The secret is not present.");
            return entry.Value;
        }
        if (!State.Fields.TryGetValue(name, out var record) || !record.IsSecret) { throw new InvalidOperationException("The secret is not present."); }
        return OpenRecord(name, record.SealedSecret);
    }

    public async Task<string[]> Values()
    {
        if (!VaultPolicy.CanReadValues(Context.Caller)) { throw new UnauthorizedAccessException("Only the platform's secret redactor lists a vault's values."); }
        if (_backend is not null) { return [.. await _backend.ListValuesAsync(Principal()).ConfigureAwait(true)]; }
        return [.. State.Fields
            .Where(f => f.Value.IsSecret && !string.IsNullOrEmpty(f.Value.SealedSecret))
            .Select(f => OpenRecord(f.Key, f.Value.SealedSecret))];
    }

    private string OpenRecord(string name, string packed)
    {
        var sep = packed.IndexOf('|', StringComparison.Ordinal);
        if (sep <= 0 || sep == packed.Length - 1) { throw new InvalidOperationException("Malformed sealed secret record."); }
        var secret = new SealedSecret { KeyId = packed[..sep], Cipher = packed[(sep + 1)..] };
        return Encoding.UTF8.GetString(_envelope.OpenContext(Principal(), FieldContext(name), secret));
    }

    private string Principal() => Context.Id.Key;
    private string FieldContext(string name) => $"vault/{name}";

    private VaultState NextState() => new()
    {
        Owner = Principal(),
        WrappedOwnerKey = State.WrappedOwnerKey,
        Fields = new Dictionary<string, SecretRecord>(State.Fields, StringComparer.Ordinal),
        Version = State.Version + 1,
    };

    private static string? Tail(string value)
    {
        var runes = value.EnumerateRunes().ToArray();
        return runes.Length < 8 ? null : string.Concat(runes[^4..].Select(rune => rune.ToString()));
    }
}
