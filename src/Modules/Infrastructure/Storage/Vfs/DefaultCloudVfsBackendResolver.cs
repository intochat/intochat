using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using DigitalBrain;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Identity.Local.Custody;
using DigitalBrain.Runtime.Http.Mesh;
using IntoChat.Mesh;
using IntoChat.Mesh.Domain;

namespace IntoChat.OS.Modules.Infrastructure.Cloud.Vfs;

public sealed class DefaultCloudVfsBackendResolver(
    IEgress? egress = null,
    DynamicMeshTrustStore? trustStore = null,
    IMasterKeyCustody? custody = null,
    Func<BrainId, string, (string AccessKeyId, string SecretAccessKey, string? Region)?>? s3CredentialResolver = null,
    TimeProvider? clock = null,
    string? keyStoreDirectory = null) : ICloudVfsBackendResolver
{
    public const string CloudVfsEgressName = "intochat.cloud.vfs";

    private readonly ConcurrentDictionary<string, byte[]> _wrappedVfsKeys = new(StringComparer.Ordinal);

    public IReadOnlyList<ICloudVfsBackend> Resolve(
        BrainId brainId,
        IntoChatCloudMode mode,
        IReadOnlyList<CloudStorageBackendSpec> configuredSpecs,
        IReadOnlyList<MeshPeerTarget> meshPeers)
    {
        var backends = new List<ICloudVfsBackend>();
        if (mode is IntoChatCloudMode.PrivateMeshOnly or IntoChatCloudMode.HybridMeshAndCloud && meshPeers.Count > 0 && egress is not null)
        {
            backends.Add(new MeshPeerCasVfsBackend(
                brainId,
                () => meshPeers,
                () => egress.Client(MeshPeerClient.DefaultEgressName),
                DeriveVfsKey(brainId),
                RequireSigningKeyFactory(),
                clock));
        }

        if (mode is IntoChatCloudMode.ProvisionedCloud or IntoChatCloudMode.HybridMeshAndCloud && egress is not null)
        {
            AddConfiguredCloudBackends(backends, brainId, configuredSpecs, egress);
        }

        return backends;
    }

    private void AddConfiguredCloudBackends(
        List<ICloudVfsBackend> backends,
        BrainId brainId,
        IReadOnlyList<CloudStorageBackendSpec> configuredSpecs,
        IEgress activeEgress)
    {
        foreach (var spec in configuredSpecs)
        {
            if (!spec.Connected || string.IsNullOrWhiteSpace(spec.EndpointOrShare) || !Uri.TryCreate(spec.EndpointOrShare, UriKind.Absolute, out var uri))
            {
                continue;
            }

            if (CreateConfiguredBackend(brainId, spec, uri, activeEgress) is { } backend)
            {
                backends.Add(backend);
            }
        }
    }

    private ICloudVfsBackend? CreateConfiguredBackend(
        BrainId brainId,
        CloudStorageBackendSpec spec,
        Uri uri,
        IEgress activeEgress)
    {
        if (string.Equals(spec.Kind, CloudMeshShardVfsBackend.BackendKind, StringComparison.OrdinalIgnoreCase))
        {
            return new CloudMeshShardVfsBackend(spec.BackendId, uri, brainId, () => activeEgress.Client(CloudVfsEgressName), DeriveVfsKey(brainId), RequireSigningKeyFactory(), clock: clock);
        }

        if (string.Equals(spec.Kind, AzureFileShareVfsBackend.BackendKind, StringComparison.OrdinalIgnoreCase))
        {
            return new AzureFileShareVfsBackend(spec.BackendId, uri, () => activeEgress.Client(CloudVfsEgressName), sasQueryToken: uri.Query.TrimStart('?'), clock: clock);
        }

        if (string.Equals(spec.Kind, S3CompatibleVfsBackend.BackendKind, StringComparison.OrdinalIgnoreCase) && ResolveS3Credentials(brainId, spec.BackendId) is { } creds)
        {
            return new S3CompatibleVfsBackend(spec.BackendId, uri, creds.AccessKeyId, creds.SecretAccessKey, () => activeEgress.Client(CloudVfsEgressName), region: creds.Region ?? "auto", clock: clock);
        }

        return null;
    }

    private byte[] DeriveVfsKey(BrainId brainId)
    {
        if (custody is null)
        {
            throw new InvalidOperationException("IMasterKeyCustody is required to derive Cloud/Mesh VFS encryption keys.");
        }

        var wrapped = GetOrCreateWrappedRootKey(brainId, custody);
        var rootKey = custody.Unwrap(brainId.Value, "vfs-v1-root", wrapped);
        try
        {
            return HKDF.DeriveKey(HashAlgorithmName.SHA256, rootKey, 32, info: Encoding.UTF8.GetBytes($"vfs-v1|{brainId.Value}"));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(rootKey);
        }
    }

    private byte[] GetOrCreateWrappedRootKey(BrainId brainId, IMasterKeyCustody keyCustody)
        => _wrappedVfsKeys.GetOrAdd(brainId.Value, _ => LoadOrCreateWrappedRootKey(brainId, keyCustody));

    private byte[] LoadOrCreateWrappedRootKey(BrainId brainId, IMasterKeyCustody keyCustody)
    {
        var keyFilePath = ResolveKeyFilePath(brainId);
        if (keyFilePath is not null && File.Exists(keyFilePath))
        {
            var persisted = File.ReadAllBytes(keyFilePath);
            if (persisted.Length > 0)
            {
                return persisted;
            }
        }

        var raw = RandomNumberGenerator.GetBytes(32);
        byte[] wrapped;
        try
        {
            wrapped = keyCustody.Wrap(brainId.Value, "vfs-v1-root", raw);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(raw);
        }

        PersistWrappedRootKey(keyFilePath, wrapped);
        return wrapped;
    }

    private string? ResolveKeyFilePath(BrainId brainId)
    {
        if (string.IsNullOrWhiteSpace(keyStoreDirectory))
        {
            return null;
        }

        var fileName = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(brainId.Value))) + ".vfskey";
        return Path.Combine(keyStoreDirectory, fileName);
    }

    private static void PersistWrappedRootKey(string? keyFilePath, byte[] wrapped)
    {
        if (keyFilePath is null)
        {
            return;
        }

        var dir = Path.GetDirectoryName(keyFilePath);
        if (!string.IsNullOrEmpty(dir))
        {
            _ = Directory.CreateDirectory(dir);
        }

        var tempPath = keyFilePath + ".tmp";
        File.WriteAllBytes(tempPath, wrapped);
        File.Move(tempPath, keyFilePath, overwrite: true);
    }

    private Func<ECDsa> RequireSigningKeyFactory()
        => trustStore is null
            ? throw new InvalidOperationException("DynamicMeshTrustStore is required to sign Cloud/Mesh VFS requests.")
            : trustStore.ExportLocalSigningKeyCopy;

    private (string AccessKeyId, string SecretAccessKey, string? Region)? ResolveS3Credentials(BrainId brainId, string backendId)
    {
        if (s3CredentialResolver?.Invoke(brainId, backendId) is { } resolved
            && !string.IsNullOrWhiteSpace(resolved.AccessKeyId)
            && !string.IsNullOrWhiteSpace(resolved.SecretAccessKey))
        {
            return resolved;
        }

        var normalizedId = new string(backendId.ToUpperInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray());
        var accessKey = Environment.GetEnvironmentVariable($"INTOCHAT_S3_{normalizedId}_ACCESS_KEY_ID") ?? Environment.GetEnvironmentVariable("INTOCHAT_S3_ACCESS_KEY_ID");
        var secretKey = Environment.GetEnvironmentVariable($"INTOCHAT_S3_{normalizedId}_SECRET_ACCESS_KEY") ?? Environment.GetEnvironmentVariable("INTOCHAT_S3_SECRET_ACCESS_KEY");
        var region = Environment.GetEnvironmentVariable($"INTOCHAT_S3_{normalizedId}_REGION") ?? Environment.GetEnvironmentVariable("INTOCHAT_S3_REGION");
        return string.IsNullOrWhiteSpace(accessKey) || string.IsNullOrWhiteSpace(secretKey)
            ? null
            : (accessKey.Trim(), secretKey.Trim(), string.IsNullOrWhiteSpace(region) ? null : region.Trim());
    }
}
