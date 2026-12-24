using System.Security.Cryptography;
using IntoChat.Access;
using IntoChat.Capabilities.Connections.Sealing;
using IntoChat.Capabilities.Secrets;
using IntoChat.Host.Custody;
using IntoChat.Modules.Configuration;
using IntoChat.Modules.Infrastructure.Secrets.Contracts;
using Microsoft.Extensions.Configuration;

namespace IntoChat.Host.Vault;

public sealed class LocalVaultPort(
    Func<Type, string, object> neuronResolver,
    IMasterKeyCustody custody,
    IConfiguration? configuration = null,
    CallerAuthority? edge = null,
    ICallerAmbient? callers = null,
    ISecretSealer? sealer = null,
    CachingSecretValueSource? redactionCache = null,
    IEnumerable<ICredentialVault>? credentialVaults = null) : ISecretVaultPort
{
    private const string SecretScheme = "secret://";
    private readonly Func<Type, string, object> _neuronResolver = neuronResolver ?? throw new ArgumentNullException(nameof(neuronResolver));
    private readonly ISecretSealer _sealer = sealer ?? new SecretEnvelope(custody ?? throw new ArgumentNullException(nameof(custody)));
    private readonly IConfiguration? _configuration = configuration;
    private readonly CachingSecretValueSource? _redactionCache = redactionCache;
    private readonly ICredentialVault[] _credentialVaults = credentialVaults?.ToArray() ?? [];

    public async Task<SecretVaultResult> Set(string name, string label, string value, CancellationToken cancellationToken)
    {
        var caller = Stamped();
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(value);
        cancellationToken.ThrowIfCancellationRequested();
        var owner = VaultPolicy.VaultOwner(caller) ?? throw new UnauthorizedAccessException("secrets@1: caller does not own a vault.");
        if (!VaultPolicy.CanStore(caller, owner)) { return SecretVaultResult.Denied; }
        try
        {
            var stored = await AsPlatform(() => Vault(owner).Set(name, label ?? "", value)).ConfigureAwait(false);
            _redactionCache?.Invalidate(owner);
            return SecretVaultResult.Stored(stored);
        }
        catch (InvalidOperationException) { return SecretVaultResult.Denied; }
    }

    public async Task<SecretVaultStatus> Remove(string name, CancellationToken cancellationToken)
    {
        var caller = Stamped();
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        cancellationToken.ThrowIfCancellationRequested();
        var owner = VaultPolicy.VaultOwner(caller) ?? throw new UnauthorizedAccessException("secrets@1: caller does not own a vault.");
        if (!VaultPolicy.CanRemove(caller, owner)) { return SecretVaultStatus.Denied; }
        try
        {
            await AsPlatform(async () => { await Vault(owner).Remove(name).ConfigureAwait(false); return true; }).ConfigureAwait(false);
            _redactionCache?.Invalidate(owner);
            return SecretVaultStatus.Ok;
        }
        catch (InvalidOperationException) { return SecretVaultStatus.Denied; }
    }

    public async Task<SecretVaultResult> Resolve(SecretRef secret, CancellationToken cancellationToken)
    {
        var caller = Stamped();
        ArgumentNullException.ThrowIfNull(secret);
        cancellationToken.ThrowIfCancellationRequested();
        if (VaultPolicy.IsAppCaller(caller)) { return SecretVaultResult.Denied; }
        if (secret.IsNamed)
        {
            var deployed = DeploymentValue(caller, secret.Reference[SecretRef.NamedPrefix.Length..]);
            return !string.IsNullOrEmpty(deployed) ? SecretVaultResult.Resolved(deployed) : SecretVaultResult.NotFound;
        }
        var reference = secret.Reference ?? "";
        var schemeSeparator = reference.IndexOf("://", StringComparison.Ordinal);
        if (schemeSeparator > 0 && !reference.StartsWith(SecretScheme, StringComparison.OrdinalIgnoreCase))
        {
            return await ResolveExternalAsync(caller, reference, cancellationToken).ConfigureAwait(false);
        }
        return await ResolveOwnedSecretAsync(caller, secret, reference).ConfigureAwait(false);
    }

    public Task<SealedSecret?> Seal(string context, ReadOnlyMemory<byte> plaintext, CancellationToken cancellationToken)
    {
        var caller = Stamped();
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(context) || string.IsNullOrWhiteSpace(caller.Brain.Value)) { return Task.FromResult<SealedSecret?>(null); }
        return Task.FromResult<SealedSecret?>(_sealer.SealContext(caller.Brain.Value, context, plaintext.Span));
    }

    public Task<byte[]?> Open(string context, SealedSecret sealedSecret, CancellationToken cancellationToken)
    {
        var caller = Stamped();
        ArgumentNullException.ThrowIfNull(sealedSecret);
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(context) || string.IsNullOrWhiteSpace(caller.Brain.Value)) { return Task.FromResult<byte[]?>(null); }
        try
        {
            return Task.FromResult<byte[]?>(_sealer.OpenContext(caller.Brain.Value, context, sealedSecret));
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or ArgumentException) { return Task.FromResult<byte[]?>(null); }
    }

    public Task<SecretVaultResult> Named(string name, CancellationToken cancellationToken)
    {
        var caller = Stamped();
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        cancellationToken.ThrowIfCancellationRequested();
        var reference = SecretRef.NamedPrefix + name;
        return Task.FromResult(SecretVaultResult.Stored(string.IsNullOrEmpty(DeploymentValue(caller, name))
            ? SecretRef.Unset(reference, name)
            : new SecretRef { Reference = reference, Label = name, Status = SecretStatus.Set }));
    }

    internal async ValueTask<IReadOnlyList<string>> LoadValuesForRedactionAsync(string owner, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (edge is null || string.IsNullOrWhiteSpace(owner)) { return []; }
        return await AsPlatform(() => Vault(owner).Values()).ConfigureAwait(false);
    }

    private async Task<SecretVaultResult> ResolveExternalAsync(Caller caller, string reference, CancellationToken cancellationToken)
    {
        var extOwner = VaultPolicy.VaultOwner(caller);
        if (extOwner is null) { return SecretVaultResult.Denied; }
        var vaultRef = new VaultSecretRef(reference);
        foreach (var vault in _credentialVaults)
        {
            if (!string.Equals(vault.Scheme, vaultRef.Scheme, StringComparison.OrdinalIgnoreCase)) { continue; }
            if (await vault.ResolveAsync(vaultRef, cancellationToken).ConfigureAwait(false) is { Length: > 0 } extVal)
            {
                _redactionCache?.Invalidate(extOwner);
                return SecretVaultResult.Resolved(extVal);
            }
        }
        return SecretVaultResult.NotFound;
    }

    private async Task<SecretVaultResult> ResolveOwnedSecretAsync(Caller caller, SecretRef secret, string reference)
    {
        if (!reference.StartsWith(SecretScheme, StringComparison.Ordinal)) { return SecretVaultResult.NotFound; }
        var remainder = reference[SecretScheme.Length..];
        var slash = remainder.IndexOf('/', StringComparison.Ordinal);
        if (slash <= 0 || slash == remainder.Length - 1) { return SecretVaultResult.NotFound; }
        var owner = remainder[..slash];
        if (!string.Equals(owner, VaultPolicy.VaultOwner(caller), StringComparison.Ordinal)) { return SecretVaultResult.Denied; }
        try { return SecretVaultResult.Resolved(await AsPlatform(() => Vault(owner).Resolve(secret)).ConfigureAwait(false)); }
        catch (InvalidOperationException ex) when (ex.Message.Contains("another owner", StringComparison.OrdinalIgnoreCase)) { return SecretVaultResult.Denied; }
        catch (InvalidOperationException) { return SecretVaultResult.NotFound; }
    }

    private Caller Stamped() => callers?.Current ?? edge?.Current ?? throw new UnauthorizedAccessException("secrets@1: the call carries no caller.");
    private IVault Vault(string owner) => (IVault)_neuronResolver(typeof(IVault), IVault.Key(owner));

    private async Task<T> AsPlatform<T>(Func<Task<T>> call)
    {
        using (edge?.EnterKernel(BrainId.Kernel)) { return await call().ConfigureAwait(false); }
    }

    private string? DeploymentValue(Caller caller, string name)
    {
        var module = caller.Actor is Actor.Module m ? m.Id : null;
        if (_configuration is null || string.IsNullOrWhiteSpace(module) || string.IsNullOrWhiteSpace(name)) { return null; }
        var slash = module.IndexOf('/', StringComparison.Ordinal);
        var section = slash > 0
            ? SoftwareConfiguration.Section(module[..slash], module[(slash + 1)..])
            : SoftwareConfiguration.Section("intochat", module);
        var prefix = section + ":Secrets:";
        var exact = _configuration[prefix + name];
        if (!string.IsNullOrEmpty(exact)) { return exact; }
        var colon = name.IndexOf(':', StringComparison.Ordinal);
        return colon > 0 ? _configuration[prefix + name[..colon]] : null;
    }
}
