using DigitalBrain.Modules;
using DigitalBrain.Capabilities;
using DigitalBrain.Access;

namespace DigitalBrain.Capabilities.Secrets;

public enum SecretVaultStatus
{
    Ok = 0,

    NotFound = 1,

    Denied = 2,
}

public sealed record SecretVaultResult
{
    public SecretVaultStatus Status { get; init; }

    public SecretRef? Secret { get; init; }

    public string? Value { get; init; }

    public static SecretVaultResult NotFound { get; } = new() { Status = SecretVaultStatus.NotFound };

    public static SecretVaultResult Denied { get; } = new() { Status = SecretVaultStatus.Denied };

    public static SecretVaultResult Stored(SecretRef secret) => new() { Status = SecretVaultStatus.Ok, Secret = secret };

    public static SecretVaultResult Resolved(string value) => new() { Status = SecretVaultStatus.Ok, Value = value };

    public override string ToString() => Secret is null ? $"vault {Status}" : $"vault {Status} {Secret}";
}

[Internal]
public interface ISecretVaultPort
{
    Task<SecretVaultResult> Set(string name, string label, string value, CancellationToken cancellationToken);

    Task<SecretVaultStatus> Remove(string name, CancellationToken cancellationToken);

    Task<SecretVaultResult> Resolve(SecretRef secret, CancellationToken cancellationToken);

    Task<SealedSecret?> Seal(string context, ReadOnlyMemory<byte> plaintext, CancellationToken cancellationToken)
        => Task.FromResult<SealedSecret?>(null);

    Task<byte[]?> Open(string context, SealedSecret sealedSecret, CancellationToken cancellationToken)
        => Task.FromResult<byte[]?>(null);

    Task<SecretVaultResult> Named(string name, CancellationToken cancellationToken)
        => Task.FromResult(SecretVaultResult.Denied);
}

public delegate ValueTask<string?> ExternalSecretResolver(string referenceUri, CancellationToken cancellationToken = default);
