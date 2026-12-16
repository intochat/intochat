using System.Security.Cryptography;
using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Connections.Sealing;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Identity.Local.Custody;
using DigitalBrain.Modules.Configuration;
using Microsoft.Extensions.Configuration;

namespace DigitalBrain.Identity.Local.Vault;

/// <summary>
/// Implements <see cref="ISecretVaultPort"/> over <see cref="VaultNeuron"/> and <see cref="IBrainSecretSealer"/>.
/// Enforces unified owner resolution (persons, agents, apps for outbound resolve, and modules),
/// <see cref="IBrainCapabilityPolicy"/> for ephemeral brains, and write-through redaction cache invalidation.
/// </summary>
public sealed class LocalVaultPort(
    Func<Type, string, object> neuronResolver,
    IMasterKeyCustody custody,
    IConfiguration? configuration = null,
    EdgeAuthority? edge = null,
    ICallerAmbient? callers = null,
    IBrainSecretSealer? brainSealer = null,
    IBrainCapabilityPolicy? capabilityPolicy = null,
    CachingSecretValueSource? redactionCache = null,
    IEnumerable<ExternalSecretResolver>? externalResolvers = null) : ISecretVaultPort
{
    private const string SecretScheme = "secret://";

    private readonly Func<Type, string, object> _neuronResolver = neuronResolver ?? throw new ArgumentNullException(nameof(neuronResolver));
    private readonly IBrainSecretSealer _sealer = brainSealer ?? new LocalSecretSealer(custody ?? throw new ArgumentNullException(nameof(custody)));
    private readonly IConfiguration? _configuration = configuration;
    private readonly IBrainCapabilityPolicy? _capabilityPolicy = capabilityPolicy;
    private readonly CachingSecretValueSource? _redactionCache = redactionCache;
    private readonly ExternalSecretResolver[] _externalResolvers = externalResolvers?.ToArray() ?? [];

    /// <inheritdoc />
    public async Task<SecretVaultResult> Set(
        string name,
        string label,
        string value,
        CancellationToken cancellationToken)
    {
        var caller = Stamped();
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(value);
        cancellationToken.ThrowIfCancellationRequested();

        var owner = VaultPolicy.VaultOwner(caller)
            ?? throw new UnauthorizedAccessException("secrets@1: caller does not own a vault.");

        if (!VaultPolicy.CanStore(caller, owner))
        {
            return SecretVaultResult.Denied;
        }

        if (!await IsDurableSecretsAllowedAsync(caller, name, cancellationToken).ConfigureAwait(false))
        {
            return SecretVaultResult.Denied;
        }

        try
        {
            var stored = await AsPlatform(() => Vault(owner).Set(name, label ?? "", value)).ConfigureAwait(false);
            _redactionCache?.NotifySet(owner, value);
            return SecretVaultResult.Stored(stored);
        }
        catch (InvalidOperationException)
        {
            return SecretVaultResult.Denied;
        }
    }

    /// <inheritdoc />
    public async Task<SecretVaultStatus> Remove(
        string name,
        CancellationToken cancellationToken)
    {
        var caller = Stamped();
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        cancellationToken.ThrowIfCancellationRequested();

        var owner = VaultPolicy.VaultOwner(caller)
            ?? throw new UnauthorizedAccessException("secrets@1: caller does not own a vault.");

        if (!VaultPolicy.CanRemove(caller, owner))
        {
            return SecretVaultStatus.Denied;
        }

        try
        {
            await AsPlatform(async () =>
            {
                await Vault(owner).Remove(name).ConfigureAwait(false);
                return true;
            }).ConfigureAwait(false);
            _redactionCache?.NotifyRemove(owner);
            return SecretVaultStatus.Ok;
        }
        catch (InvalidOperationException)
        {
            return SecretVaultStatus.Denied;
        }
    }

    /// <inheritdoc />
    public async Task<SecretVaultResult> Resolve(
        SecretRef secret,
        CancellationToken cancellationToken)
    {
        var caller = Stamped();
        ArgumentNullException.ThrowIfNull(secret);
        cancellationToken.ThrowIfCancellationRequested();
        if (VaultPolicy.IsAppCaller(caller))
        {
            return SecretVaultResult.Denied;
        }

        if (secret.IsNamed)
        {
            var deployed = DeploymentValue(caller, secret.Reference[SecretRef.NamedPrefix.Length..]);
            return !string.IsNullOrEmpty(deployed)
                ? SecretVaultResult.Resolved(deployed)
                : SecretVaultResult.NotFound;
        }

        var reference = secret.Reference ?? "";
        var schemeSeparator = reference.IndexOf("://", StringComparison.Ordinal);
        if (schemeSeparator > 0
            && !reference.StartsWith(SecretScheme, StringComparison.OrdinalIgnoreCase))
        {
            var extOwner = VaultPolicy.VaultOwner(caller);
            if (extOwner is null
                || !await IsDurableSecretsAllowedAsync(caller, reference, cancellationToken).ConfigureAwait(false))
            {
                return SecretVaultResult.Denied;
            }

            foreach (var resolver in _externalResolvers)
            {
                if (await resolver(reference, cancellationToken).ConfigureAwait(false) is { Length: > 0 } extVal)
                {
                    _redactionCache?.NotifySet(extOwner, extVal);
                    return SecretVaultResult.Resolved(extVal);
                }
            }

            return SecretVaultResult.NotFound;
        }

        if (!reference.StartsWith(SecretScheme, StringComparison.Ordinal))
        {
            return SecretVaultResult.NotFound;
        }

        var remainder = reference[SecretScheme.Length..];
        var slash = remainder.IndexOf('/', StringComparison.Ordinal);
        if (slash <= 0 || slash == remainder.Length - 1)
        {
            return SecretVaultResult.NotFound;
        }

        var owner = remainder[..slash];
        var secretName = remainder[(slash + 1)..];
        var callerOwner = VaultPolicy.VaultOwner(caller);
        if (!string.Equals(owner, callerOwner, StringComparison.Ordinal))
        {
            // When an ephemeral Day-0 try-* brain was promoted in-place via BrainClaimService, its pre-claim secrets
            // were copied into the claiming owner's durable vault (`Vault(callerOwner)`), while existing forms or
            // connections inside that promoted `try-*` brain may still hold the original `secret://try-<id>/<name>` ref.
            if (callerOwner is not null
                && owner.StartsWith("try-", StringComparison.Ordinal)
                && string.Equals(caller.Brain.Value, owner, StringComparison.Ordinal)
                && await IsDurableSecretsAllowedAsync(caller, reference, cancellationToken).ConfigureAwait(false))
            {
                var promotedSecret = secret with { Reference = $"{SecretScheme}{callerOwner}/{secretName}" };
                try
                {
                    var promoted = await AsPlatform(() => Vault(callerOwner).Resolve(promotedSecret)).ConfigureAwait(false);
                    return SecretVaultResult.Resolved(promoted);
                }
                catch (InvalidOperationException)
                {
                    return SecretVaultResult.NotFound;
                }
            }

            return SecretVaultResult.Denied;
        }

        try
        {
            var resolved = await AsPlatform(() => Vault(owner).Resolve(secret)).ConfigureAwait(false);
            return SecretVaultResult.Resolved(resolved);
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("another owner", StringComparison.OrdinalIgnoreCase))
        {
            return SecretVaultResult.Denied;
        }
        catch (InvalidOperationException)
        {
            return SecretVaultResult.NotFound;
        }
    }

    /// <inheritdoc />
    public async Task<SealedSecret?> Seal(
        string context,
        ReadOnlyMemory<byte> plaintext,
        CancellationToken cancellationToken)
    {
        var caller = Stamped();
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(context) || string.IsNullOrWhiteSpace(caller.Brain.Value))
        {
            return null;
        }

        if (!await IsDurableSecretsAllowedAsync(caller, context, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        var payload = context + "\n" + Convert.ToBase64String(plaintext.Span);
        return await _sealer.Seal(caller.Brain.Value, context, payload).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<byte[]?> Open(
        string context,
        SealedSecret sealedSecret,
        CancellationToken cancellationToken)
    {
        var caller = Stamped();
        ArgumentNullException.ThrowIfNull(sealedSecret);
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(context) || string.IsNullOrWhiteSpace(caller.Brain.Value))
        {
            return null;
        }

        string bound;
        try
        {
            bound = await _sealer.Open(caller.Brain.Value, sealedSecret).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or ArgumentException)
        {
            return null;
        }

        var prefix = context + "\n";
        if (!bound.StartsWith(prefix, StringComparison.Ordinal))
        {
            return null;
        }

        try
        {
            return Convert.FromBase64String(bound[prefix.Length..]);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <inheritdoc />
    public Task<SecretVaultResult> Named(
        string name,
        CancellationToken cancellationToken)
    {
        var caller = Stamped();
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        cancellationToken.ThrowIfCancellationRequested();
        var reference = SecretRef.NamedPrefix + name;
        return Task.FromResult(SecretVaultResult.Stored(
            string.IsNullOrEmpty(DeploymentValue(caller, name))
                ? SecretRef.Unset(reference, name)
                : new SecretRef { Reference = reference, Label = name, Status = SecretStatus.Set }));
    }

    /// <summary>
    /// Lists raw secret values for <paramref name="owner"/> in kernel scope. Used exclusively by
    /// <see cref="CachingSecretValueSource"/> for secret redaction.
    /// </summary>
    internal async ValueTask<IReadOnlyList<string>> LoadValuesForRedactionAsync(string owner, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (edge is null || string.IsNullOrWhiteSpace(owner))
        {
            return [];
        }

        return await AsPlatform(() => Vault(owner).Values()).ConfigureAwait(false);
    }

    private async Task<bool> IsDurableSecretsAllowedAsync(Caller caller, string resource, CancellationToken cancellationToken)
    {
        if (_capabilityPolicy is null)
        {
            return true;
        }

        var brainId = caller.Brain.Value;
        if (string.IsNullOrWhiteSpace(brainId) || string.Equals(brainId, BrainId.Kernel.Value, StringComparison.Ordinal))
        {
            return true;
        }

        var decision = await _capabilityPolicy.EvaluateAsync(brainId, BrainCapability.DurableSecrets, resource, cancellationToken).ConfigureAwait(false);
        return decision.Allowed;
    }

    private Caller Stamped()
        => callers?.Current ?? edge?.Current ?? throw new UnauthorizedAccessException("secrets@1: the call carries no caller.");

    private IVault Vault(string owner)
        => (IVault)_neuronResolver(typeof(IVault), IVault.Key(owner));

    // The port made its own owner check; it reaches the vault as platform code in the kernel scope, which the vault reads from the
    // stamped caller. Without an EdgeAuthority there is no kernel scope, and the vault refuses.
    private async Task<T> AsPlatform<T>(Func<Task<T>> call)
    {
        using (edge?.EnterKernel(BrainId.Kernel))
        {
            return await call().ConfigureAwait(false);
        }
    }

    private string? DeploymentValue(Caller caller, string name)
    {
        var module = caller.Actor is Actor.Module m ? m.Id : null;
        if (_configuration is null || string.IsNullOrWhiteSpace(module) || string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        var prefix = ModuleConfiguration.ModuleSection(module) + ":Secrets:";
        var exact = _configuration[prefix + name];
        if (!string.IsNullOrEmpty(exact))
        {
            return exact;
        }

        var colon = name.IndexOf(':', StringComparison.Ordinal);
        return colon > 0 ? _configuration[prefix + name[..colon]] : null;
    }
}
