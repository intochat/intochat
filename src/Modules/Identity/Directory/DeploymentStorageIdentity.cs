using System.Security.Cryptography;
using System.Text.Json;
using DigitalBrain.Identity.Local.Vault;
using IntoChat.OS.Modules.Identity.Secrets;
using Microsoft.Extensions.Options;
using Orleans.Configuration;

namespace IntoChat.OS.Modules.Identity.Directory;

public interface IDeploymentMarkerStore
{
    Task<bool> ContainerExistsAsync(CancellationToken ct);

    Task EnsureContainerAsync(CancellationToken ct);

    Task<byte[]?> TryReadAsync(string markerName, CancellationToken ct);

    Task<(bool Created, byte[]? ConflictWinner)> TryCreateAsync(string markerName, byte[] payload, CancellationToken ct);
}

internal sealed class DeploymentStorageIdentity(
    IOptions<ClusterOptions> cluster,
    MasterKeyWrapper keys,
    IDeploymentMarkerStore? storage = null)
{
    private const string MarkerName = ".intochat-os-deployment.json";
    internal static ReadOnlySpan<byte> KeyBindingContext => "DigitalBrain deployment key binding v1"u8;
    private static readonly byte[] Proof = KeyBindingContext.ToArray();

    public async Task ValidateAsync(CancellationToken ct)
    {
        if (storage is null || !await storage.ContainerExistsAsync(ct).ConfigureAwait(false)) { return; }
        var marker = await ReadAsync(storage, ct).ConfigureAwait(false);
        if (marker is not null) { Validate(marker, cluster.Value.ServiceId, keys); }
    }

    public async Task BindAsync(CancellationToken ct)
    {
        if (storage is null) { return; }
        await ValidateAsync(ct).ConfigureAwait(false);
        await storage.EnsureContainerAsync(ct).ConfigureAwait(false);
        var current = await ReadAsync(storage, ct).ConfigureAwait(false);
        if (current is not null) { Validate(current, cluster.Value.ServiceId, keys); return; }

        var binding = new StorageBinding(1, cluster.Value.ServiceId, keys.Wrap(Proof));
        var bytes = JsonSerializer.SerializeToUtf8Bytes(binding, IdentityJsonContext.Default.StorageBinding);
        var (created, conflictWinner) = await storage.TryCreateAsync(MarkerName, bytes, ct).ConfigureAwait(false);
        if (created) { return; }

        var winnerBytes = conflictWinner ?? await storage.TryReadAsync(MarkerName, ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException("Deployment binding disappeared during initialization.");
        var winner = JsonSerializer.Deserialize(winnerBytes, IdentityJsonContext.Default.StorageBinding)
            ?? throw new InvalidOperationException("Invalid deployment binding.");
        Validate(winner, cluster.Value.ServiceId, keys);
    }

    private static async Task<StorageBinding?> ReadAsync(IDeploymentMarkerStore store, CancellationToken ct)
    {
        var bytes = await store.TryReadAsync(MarkerName, ct).ConfigureAwait(false);
        if (bytes is null) { return null; }
        return JsonSerializer.Deserialize(bytes, IdentityJsonContext.Default.StorageBinding)
            ?? throw new InvalidOperationException("Invalid deployment binding.");
    }

    internal static void Validate(StorageBinding binding, string serviceId, MasterKeyWrapper keys)
    {
        if (binding.Version != 1) { throw new InvalidOperationException("Unsupported deployment binding version."); }
        if (binding.ServiceId != serviceId)
        {
            throw new OptionsValidationException(nameof(ClusterOptions.ServiceId), typeof(ClusterOptions), ["The configured service ID does not match this persistent deployment."]);
        }

        try
        {
            if (!keys.Unwrap(binding.KeyProof).SequenceEqual(Proof)) { throw new CryptographicException("Invalid deployment key proof."); }
        }
        catch (CryptographicException)
        {
            throw new OptionsValidationException(nameof(MasterKeyOptions.MasterKey), typeof(MasterKeyOptions), ["The configured master key does not match this persistent deployment."]);
        }
    }

    internal sealed record StorageBinding(int Version, string ServiceId, string KeyProof);
}

internal sealed class IdentityStartup(DeploymentStorageIdentity storageIdentity) : IStartupTask
{
    public Task Execute(CancellationToken cancellationToken)
        => storageIdentity.BindAsync(cancellationToken);
}
