using System.Security.Cryptography;
using IntoChat.Access;
using IntoChat.Brains;
using IntoChat.Capabilities.Secrets;
using IntoChat.Host.Custody;
using IntoChat.Neurons;

namespace IntoChat.Host.Vault;

[Neuron(IVault.Type, State = "mydata.state")]
public sealed class VaultNeuron(
    IMasterKeyCustody custody,
    MasterKeyWrapper? keyWrapper = null,
    ISecretStoreBackend? backend = null,
    IBrainCapabilityPolicy? capabilityPolicy = null,
    CachingSecretValueSource? redactionCache = null,
    TimeProvider? clock = null) : Neuron<VaultState>, IVault
{
    private const int SecretFieldKind = 1;
    private readonly MasterKeyWrapper _keys = keyWrapper ?? new MasterKeyWrapper(custody);
    private readonly ISecretStoreBackend? _backend = backend;
    private readonly IBrainCapabilityPolicy? _capabilityPolicy = capabilityPolicy;
    private readonly CachingSecretValueSource? _redactionCache = redactionCache;
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    public async Task<SecretRef> Set(string name, string label, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        if (!VaultPolicy.CanStore(Context.Caller, Principal())) { throw new InvalidOperationException("Only the owner can store a secret."); }
        await EnforceDurableSecretsPolicyAsync(Context.Caller, name).ConfigureAwait(true);

        var resolvedLabel = label ?? "";
        if (_backend is not null)
        {
            await _backend.SetAsync(Principal(), name, resolvedLabel, value).ConfigureAwait(true);
            var nextExternal = Copy(State);
            nextExternal.Owner = Principal();
            await Save(nextExternal, new VaultChanged(name)).ConfigureAwait(true);
        }
        else
        {
            await SaveSealedSecretAsync(name, resolvedLabel, value).ConfigureAwait(true);
        }

        _redactionCache?.NotifySet(Principal(), value);
        return new SecretRef { Reference = $"secret://{Principal()}/{name}", Label = resolvedLabel, Status = SecretStatus.Set };
    }

    public async Task Remove(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (!VaultPolicy.CanRemove(Context.Caller, Principal())) { throw new InvalidOperationException("Only the owner or platform can remove a secret."); }
        if (_backend is not null)
        {
            if (!await _backend.RemoveAsync(Principal(), name).ConfigureAwait(true)) { return; }
            var nextExternal = Copy(State);
            nextExternal.Owner = Principal();
            await Save(nextExternal, new VaultChanged(name)).ConfigureAwait(true);
            _redactionCache?.NotifyRemove(Principal());
            return;
        }
        if (!State.Fields.ContainsKey(name)) { return; }
        var next = Copy(State);
        next.Fields.Remove(name);
        await Save(next, new VaultChanged(name)).ConfigureAwait(true);
        _redactionCache?.NotifyRemove(Principal());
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
        var ownerKey = _keys.Unwrap(State.WrappedOwnerKey);
        return SecretCipher.Open(ownerKey, FieldContext(name), record.SealedSecret);
    }

    public async Task<string[]> Values()
    {
        if (!VaultPolicy.CanReadValues(Context.Caller)) { throw new UnauthorizedAccessException("Only the platform's secret redactor lists a vault's values."); }
        if (_backend is not null) { return [.. await _backend.ListValuesAsync(Principal()).ConfigureAwait(true)]; }
        if (string.IsNullOrEmpty(State.WrappedOwnerKey)) { return []; }
        var ownerKey = _keys.Unwrap(State.WrappedOwnerKey);
        return [.. State.Fields.Where(f => f.Value.IsSecret && !string.IsNullOrEmpty(f.Value.SealedSecret)).Select(f => SecretCipher.Open(ownerKey, FieldContext(f.Key), f.Value.SealedSecret))];
    }

    private async Task SaveSealedSecretAsync(string name, string resolvedLabel, string value)
    {
        var next = Copy(State);
        next.Owner = Principal();
        var ownerKey = OwnerKey(next);
        ResealLegacy(next, ownerKey);
        next.Fields[name] = new SecretRecord
        {
            FieldPath = name,
            Kind = SecretFieldKind,
            IsSecret = true,
            Label = resolvedLabel,
            IsSet = true,
            SealedSecret = SecretCipher.Seal(ownerKey, FieldContext(name), value),
            Tail = Tail(value),
            UpdatedAt = _clock.GetUtcNow(),
        };
        await Save(next, new VaultChanged(name)).ConfigureAwait(true);
    }

    private async Task EnforceDurableSecretsPolicyAsync(Caller? caller, string secretName)
    {
        if (_capabilityPolicy is null || caller is null) { return; }
        var brainId = caller.Brain.Value;
        if (string.IsNullOrWhiteSpace(brainId) || string.Equals(brainId, BrainId.Kernel.Value, StringComparison.Ordinal)) { return; }
        var decision = await _capabilityPolicy.EvaluateAsync(brainId, BrainCapability.DurableSecrets, secretName).ConfigureAwait(true);
        if (!decision.Allowed) { throw new ClaimRequiredException(decision); }
    }

    private byte[] OwnerKey(VaultState state)
    {
        if (!string.IsNullOrEmpty(state.WrappedOwnerKey)) { return _keys.Unwrap(state.WrappedOwnerKey); }
        var key = SecretCipher.NewKey();
        state.WrappedOwnerKey = _keys.Wrap(key);
        return key;
    }

    private string FieldContext(string name) => $"vault/{Principal()}/{name}";

    private void ResealLegacy(VaultState next, byte[] ownerKey)
    {
        foreach (var (name, record) in next.Fields.ToArray())
        {
            if (!record.IsSecret || string.IsNullOrEmpty(record.SealedSecret)) { continue; }
            string value;
            bool legacy;
            try { value = SecretCipher.Open(ownerKey, FieldContext(name), record.SealedSecret, out legacy); }
            catch (Exception unreadable) when (unreadable is CryptographicException or FormatException) { continue; }
            if (legacy) { next.Fields[name] = Copy(record, SecretCipher.Seal(ownerKey, FieldContext(name), value)); }
        }
    }

    private string Principal() => Context.Id.Key;

    private static string? Tail(string value)
    {
        var runes = value.EnumerateRunes().ToArray();
        return runes.Length < 8 ? null : string.Concat(runes[^4..].Select(rune => rune.ToString()));
    }

    private static SecretRecord Copy(SecretRecord record, string sealedSecret) => new()
    {
        FieldPath = record.FieldPath,
        Kind = record.Kind,
        IsSecret = record.IsSecret,
        Label = record.Label,
        IsSet = record.IsSet,
        SealedValue = record.SealedValue,
        SealedSecret = sealedSecret,
        Tail = record.Tail,
        UpdatedAt = record.UpdatedAt,
    };

    private static VaultState Copy(VaultState state) => new()
    {
        Owner = state.Owner,
        WrappedOwnerKey = state.WrappedOwnerKey,
        Fields = new Dictionary<string, SecretRecord>(state.Fields, StringComparer.Ordinal),
        Version = state.Version + 1,
    };
}
