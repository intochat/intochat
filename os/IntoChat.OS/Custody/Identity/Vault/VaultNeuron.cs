using System.Runtime.CompilerServices;
using System.Text;
using IntoChat.Capabilities.Secrets;
using IntoChat.Host;
using IntoChat.Host.Custody;
using IntoChat.Invocation;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Host.Vault;

internal static class VaultBridgeRegistration
{
#pragma warning disable CA2255
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Register()
    {
        ContractGrainBridge.Register<IVault>(
            IVault.Type,
            siloResolver: null,
            inMemoryFactory: static (sp, id) => new VaultNeuron(
                id,
                sp,
                sp.GetRequiredService<IMasterKeyCustody>(),
                sp.GetService<SecretEnvelope>(),
                sp.GetService<CachingSecretValueSource>(),
                sp.GetService<TimeProvider>()));
    }
}

public sealed class VaultNeuron(
    NeuronId id,
    IServiceProvider services,
    IMasterKeyCustody custody,
    SecretEnvelope? envelope = null,
    CachingSecretValueSource? redactionCache = null,
    TimeProvider? clock = null) : OsStateServiceBase<VaultState>(id, services, "mydata.state"), IVault
{
    private const int SecretFieldKind = 1;
    private readonly SecretEnvelope _envelope = envelope ?? new SecretEnvelope(custody);
    private readonly CachingSecretValueSource? _redactionCache = redactionCache;
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    public async Task<SecretRef> Set(string name, string label, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        if (!VaultPolicy.CanStore(Caller, Principal())) { throw new InvalidOperationException("Only the owner can store a secret."); }

        var resolvedLabel = label ?? "";
        var next = NextState();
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

        await Save(next, new VaultChanged(name)).ConfigureAwait(true);
        _redactionCache?.Invalidate(Principal());
        return new SecretRef { Reference = $"secret://{Principal()}/{name}", Label = resolvedLabel, Status = SecretStatus.Set };
    }

    public async Task Remove(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (!VaultPolicy.CanRemove(Caller, Principal())) { throw new InvalidOperationException("Only the owner or platform can remove a secret."); }

        if (!State.Fields.ContainsKey(name)) { return; }
        var next = NextState();
        next.Fields.Remove(name);
        await Save(next, new VaultChanged(name)).ConfigureAwait(true);
        _redactionCache?.Invalidate(Principal());
    }

    public Task<SecretMetadata[]> List()
    {
        if (!VaultPolicy.CanList(Caller, Principal())) { throw new UnauthorizedAccessException("Only the owner can list vault secrets."); }
        return Task.FromResult<SecretMetadata[]>([.. State.Fields.Values
            .Where(f => f.IsSecret && f.IsSet)
            .OrderBy(f => f.FieldPath, StringComparer.Ordinal)
            .Select(f => new SecretMetadata(f.FieldPath, f.Label, f.Tail, f.UpdatedAt))]);
    }

    public Task<long> Version() => Task.FromResult(State.Version);

    public Task<string> Resolve(SecretRef secret)
    {
        if (!VaultPolicy.CanResolve(Caller, Principal())) { throw new UnauthorizedAccessException("Only a trusted outbound call can resolve a secret."); }
        ArgumentNullException.ThrowIfNull(secret);
        var prefix = $"secret://{Principal()}/";
        if (secret.Reference is null || !secret.Reference.StartsWith(prefix, StringComparison.Ordinal)) { throw new InvalidOperationException("The secret belongs to another owner."); }
        var name = secret.Reference[prefix.Length..];
        if (string.IsNullOrEmpty(name)) { throw new InvalidOperationException("The secret is not present."); }

        if (!State.Fields.TryGetValue(name, out var record) || !record.IsSecret) { throw new InvalidOperationException("The secret is not present."); }
        return Task.FromResult(OpenRecord(name, record.SealedSecret));
    }

    public Task<string[]> Values()
    {
        if (!VaultPolicy.CanReadValues(Caller)) { throw new UnauthorizedAccessException("Only the platform's secret redactor lists a vault's values."); }
        return Task.FromResult<string[]>([.. State.Fields
            .Where(f => f.Value.IsSecret && !string.IsNullOrEmpty(f.Value.SealedSecret))
            .Select(f => OpenRecord(f.Key, f.Value.SealedSecret))]);
    }

    private string OpenRecord(string name, string packed)
    {
        var sep = packed.IndexOf('|', StringComparison.Ordinal);
        if (sep <= 0 || sep == packed.Length - 1) { throw new InvalidOperationException("Malformed sealed secret record."); }
        var secret = new SealedSecret { KeyId = packed[..sep], Cipher = packed[(sep + 1)..] };
        return Encoding.UTF8.GetString(_envelope.OpenContext(Principal(), FieldContext(name), secret));
    }

    private string Principal() => Id.Key;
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
