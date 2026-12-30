using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.Capabilities.Secrets;
using IntoChat.Sdk.Secrets;
using IntoChat.Host;
using IntoChat.Host.Configuration;
using IntoChat.Host.Custody;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Neurons;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Host.Vault;

[JsonSerializable(typeof(VaultState))]
internal sealed partial class VaultStateJsonContext : JsonSerializerContext;

[Neuron(IVault.Type)]
public sealed class VaultNeuron : OsStateServiceBase<VaultState>, IVault
{
    private const int SecretFieldKind = 1;
    private readonly SecretEnvelope _envelope;
    private readonly CachingSecretValueSource? _redactionCache;
    private readonly TimeProvider _clock;
    private readonly string? _storePath;

    public VaultNeuron(
        NeuronId id,
        IServiceProvider services,
        IMasterKeyCustody custody,
        SecretEnvelope? envelope = null,
        CachingSecretValueSource? redactionCache = null,
        TimeProvider? clock = null) : base(id, services, "mydata.state")
    {
        _envelope = envelope ?? new SecretEnvelope(custody);
        _redactionCache = redactionCache;
        _clock = clock ?? TimeProvider.System;
        _storePath = ResolveStorePath(services, Principal());
        TryLoadFromDisk();
    }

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

    protected override async Task Save(VaultState next, IReadOnlyList<Signal> signals)
    {
        PersistToDisk(next);
        await base.Save(next, signals).ConfigureAwait(true);
    }

    private void TryLoadFromDisk()
    {
        if (string.IsNullOrEmpty(_storePath) || !File.Exists(_storePath)) { return; }
        try
        {
            var json = File.ReadAllText(_storePath, Encoding.UTF8);
            if (JsonSerializer.Deserialize(json, VaultStateJsonContext.Default.VaultState) is { } loaded)
            {
                _ = Store(loaded);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // Corrupted or unreadable vault file: fall back to empty state rather than crashing activation.
        }
    }

    private void PersistToDisk(VaultState next)
    {
        if (string.IsNullOrEmpty(_storePath)) { return; }
        var dir = Path.GetDirectoryName(_storePath);
        if (!string.IsNullOrEmpty(dir)) { System.IO.Directory.CreateDirectory(dir); }
        var tmp = _storePath + ".tmp";
        var json = JsonSerializer.Serialize(next, VaultStateJsonContext.Default.VaultState);
        File.WriteAllText(tmp, json, Encoding.UTF8);
        File.Move(tmp, _storePath, overwrite: true);
    }

    private static string? ResolveStorePath(IServiceProvider services, string principal)
    {
        var home = services.GetService<SovereignHome>();
        if (home is null && services.GetService<IConfiguration>() is { } config)
        {
            var rawHome = config[IntoChatOSNames.HomeKey]?.Trim();
            if (!string.IsNullOrWhiteSpace(rawHome) && !SovereignHome.IsAmnesicToken(rawHome))
            {
                home = SovereignHome.Resolve(config);
            }
        }

        if (home is null || home.IsInMemory || string.IsNullOrWhiteSpace(home.RootPath))
        {
            return null;
        }

        var safe = SanitizeFileName(principal);
        return Path.Combine(home.RootPath, "state", $"vault-{safe}.json");
    }

    private static string SanitizeFileName(string value)
    {
        var sb = new StringBuilder(value.Length);
        foreach (var ch in value)
        {
            sb.Append(char.IsLetterOrDigit(ch) || ch is '-' or '_' ? ch : '_');
        }

        return sb.Length == 0 ? "default" : sb.ToString();
    }

    private static string? Tail(string value)
    {
        var runes = value.EnumerateRunes().ToArray();
        return runes.Length < 8 ? null : string.Concat(runes[^4..].Select(rune => rune.ToString()));
    }
}
