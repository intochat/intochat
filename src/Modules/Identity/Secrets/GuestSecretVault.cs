using DigitalBrain.Access;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Identity.Local.Vault;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;

namespace IntoChat.OS.Modules.Identity.Secrets;

internal sealed class GuestSecretVault(ISecretVaultPort durable, EphemeralSecretStore guests, ICallerAmbient callers, CachingSecretValueSource? redaction = null)
    : ISecretVaultPort
{
    private const string SecretScheme = "secret://";

    public Task<SecretVaultResult> Set(string name, string label, string value, CancellationToken cancellationToken)
    {
        var caller = callers.Current;
        if (GuestOwner(caller) is not { } owner || !CanStore(caller!))
        {
            return durable.Set(name, label, value, cancellationToken);
        }

        try
        {
            var stored = guests.Set(owner, name, label, value);
            redaction?.NotifySet(owner, value);
            return Task.FromResult(SecretVaultResult.Stored(stored));
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException)
        {
            return Task.FromResult(SecretVaultResult.Denied);
        }
    }

    public Task<SecretVaultStatus> Remove(string name, CancellationToken cancellationToken)
    {
        var caller = callers.Current;
        if (GuestOwner(caller) is not { } owner || !CanStore(caller!))
        {
            return durable.Remove(name, cancellationToken);
        }

        guests.Remove(owner, name);
        redaction?.NotifyRemove(owner);
        return Task.FromResult(SecretVaultStatus.Ok);
    }

    public Task<SecretVaultResult> Resolve(SecretRef secret, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(secret);
        if (GuestOwner(callers.Current) is { } owner && Parse(secret.Reference) is ({ } referenced, { } name)
            && string.Equals(referenced, owner, StringComparison.Ordinal) && guests.Resolve(owner, name) is { } value)
        {
            return Task.FromResult(SecretVaultResult.Resolved(value));
        }

        return durable.Resolve(secret, cancellationToken);
    }

    public Task<SealedSecret?> Seal(string context, ReadOnlyMemory<byte> plaintext, CancellationToken cancellationToken)
        => durable.Seal(context, plaintext, cancellationToken);

    public Task<byte[]?> Open(string context, SealedSecret sealedSecret, CancellationToken cancellationToken)
        => durable.Open(context, sealedSecret, cancellationToken);

    public Task<SecretVaultResult> Named(string name, CancellationToken cancellationToken)
        => durable.Named(name, cancellationToken);

    private string? GuestOwner(Caller? caller)
    {
        if (caller is null) { return null; }
        var owner = VaultPolicy.VaultOwner(caller);
        return owner is not null && string.Equals(caller.Brain.Value, owner, StringComparison.Ordinal) && guests.Holds(owner) ? owner : null;
    }

    internal static bool CanStore(Caller caller)
        => caller.Actor is Actor.App { Key: GuestSurface.AppId } or Actor.Agent or Actor.Person;

    private static (string? Owner, string? Name) Parse(string? reference)
    {
        if (reference is null || !reference.StartsWith(SecretScheme, StringComparison.Ordinal)) { return (null, null); }
        var remainder = reference[SecretScheme.Length..];
        var slash = remainder.IndexOf('/', StringComparison.Ordinal);
        return slash <= 0 || slash == remainder.Length - 1 ? (null, null) : (remainder[..slash], remainder[(slash + 1)..]);
    }
}
