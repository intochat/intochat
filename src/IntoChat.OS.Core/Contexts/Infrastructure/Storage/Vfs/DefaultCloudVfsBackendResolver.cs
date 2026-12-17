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
    TimeProvider? clock = null) : ICloudVfsBackendResolver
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
            var derivedKey = DeriveVfsKey(brainId);
            var signingFactory = RequireSigningKeyFactory();
            backends.Add(new MeshPeerCasVfsBackend(
                brainId,
                () => meshPeers,
                () => egress.Client(MeshPeerClient.DefaultEgressName),
                derivedKey,
                signingFactory,
                clock));
        }

        if (mode is IntoChatCloudMode.ProvisionedCloud or IntoChatCloudMode.HybridMeshAndCloud && egress is not null)
        {
            foreach (var spec in configuredSpecs)
            {
                if (!spec.Connected || string.IsNullOrWhiteSpace(spec.EndpointOrShare) || !Uri.TryCreate(spec.EndpointOrShare, UriKind.Absolute, out var uri))
                {
                    continue;
                }

                if (string.Equals(spec.Kind, CloudMeshShardVfsBackend.BackendKind, StringComparison.OrdinalIgnoreCase))
                {
                    var derivedKey = DeriveVfsKey(brainId);
                    var signingFactory = RequireSigningKeyFactory();
                    backends.Add(new CloudMeshShardVfsBackend(
                        spec.BackendId,
                        uri,
                        brainId,
                        () => egress.Client(CloudVfsEgressName),
                        derivedKey,
                        signingFactory,
                        clock: clock));
                }
                else if (string.Equals(spec.Kind, AzureFileShareVfsBackend.BackendKind, StringComparison.OrdinalIgnoreCase))
                {
                    backends.Add(new AzureFileShareVfsBackend(
                        spec.BackendId,
                        uri,
                        () => egress.Client(CloudVfsEgressName),
                        sasQueryToken: uri.Query.TrimStart('?'),
                        clock: clock));
                }
                else if (string.Equals(spec.Kind, S3CompatibleVfsBackend.BackendKind, StringComparison.OrdinalIgnoreCase))
                {
                    var creds = ResolveS3Credentials(brainId, spec.BackendId);
                    if (creds is null)
                    {
                        continue;
                    }

                    backends.Add(new S3CompatibleVfsBackend(
                        spec.BackendId,
                        uri,
                        creds.Value.AccessKeyId,
                        creds.Value.SecretAccessKey,
                        () => egress.Client(CloudVfsEgressName),
                        region: creds.Value.Region ?? "auto",
                        clock: clock));
                }
            }
        }

        return backends;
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
            return HKDF.DeriveKey(
                HashAlgorithmName.SHA256,
                rootKey,
                32,
                info: Encoding.UTF8.GetBytes($"vfs-v1|{brainId.Value}"));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(rootKey);
        }
    }

    private byte[] GetOrCreateWrappedRootKey(BrainId brainId, IMasterKeyCustody keyCustody)
    {
        return _wrappedVfsKeys.GetOrAdd(brainId.Value, _ =>
        {
            var raw = RandomNumberGenerator.GetBytes(32);
            try
            {
                return keyCustody.Wrap(brainId.Value, "vfs-v1-root", raw);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(raw);
            }
        });
    }

    private Func<ECDsa> RequireSigningKeyFactory()
    {
        if (trustStore is null)
        {
            throw new InvalidOperationException("DynamicMeshTrustStore is required to sign Cloud/Mesh VFS requests.");
        }

        return trustStore.ExportLocalSigningKeyCopy;
    }

    private (string AccessKeyId, string SecretAccessKey, string? Region)? ResolveS3Credentials(BrainId brainId, string backendId)
    {
        if (s3CredentialResolver?.Invoke(brainId, backendId) is { } resolved
            && !string.IsNullOrWhiteSpace(resolved.AccessKeyId)
            && !string.IsNullOrWhiteSpace(resolved.SecretAccessKey))
        {
            return resolved;
        }

        var normalizedId = new string(backendId.ToUpperInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray());
        var accessKey = Environment.GetEnvironmentVariable($"INTOCHAT_S3_{normalizedId}_ACCESS_KEY_ID")
            ?? Environment.GetEnvironmentVariable("INTOCHAT_S3_ACCESS_KEY_ID");
        var secretKey = Environment.GetEnvironmentVariable($"INTOCHAT_S3_{normalizedId}_SECRET_ACCESS_KEY")
            ?? Environment.GetEnvironmentVariable("INTOCHAT_S3_SECRET_ACCESS_KEY");
        var region = Environment.GetEnvironmentVariable($"INTOCHAT_S3_{normalizedId}_REGION")
            ?? Environment.GetEnvironmentVariable("INTOCHAT_S3_REGION");
        if (string.IsNullOrWhiteSpace(accessKey) || string.IsNullOrWhiteSpace(secretKey))
        {
            return null;
        }

        return (accessKey.Trim(), secretKey.Trim(), string.IsNullOrWhiteSpace(region) ? null : region.Trim());
    }
}
