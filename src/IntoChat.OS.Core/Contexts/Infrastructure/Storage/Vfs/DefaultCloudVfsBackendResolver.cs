using System.Security.Cryptography;
using DigitalBrain;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Runtime.Http.Mesh;
using IntoChat.Mesh;
using IntoChat.Mesh.Domain;

namespace IntoChat.OS.Modules.Infrastructure.Cloud.Vfs;

public sealed class DefaultCloudVfsBackendResolver(
    IEgress? egress = null,
    DynamicMeshTrustStore? trustStore = null,
    TimeProvider? clock = null) : ICloudVfsBackendResolver
{
    public const string CloudVfsEgressName = "intochat.cloud.vfs";

    public IReadOnlyList<ICloudVfsBackend> Resolve(
        BrainId brainId,
        IntoChatCloudMode mode,
        IReadOnlyList<CloudStorageBackendSpec> configuredSpecs,
        IReadOnlyList<MeshPeerTarget> meshPeers)
    {
        var backends = new List<ICloudVfsBackend>();
        var derivedKey = SHA256.HashData(System.Text.Encoding.UTF8.GetBytes($"intochat-cloud-vfs-key|{brainId.Value}"));

        if (mode is IntoChatCloudMode.PrivateMeshOnly or IntoChatCloudMode.HybridMeshAndCloud && meshPeers.Count > 0 && egress is not null)
        {
            backends.Add(new MeshPeerCasVfsBackend(
                brainId,
                () => meshPeers,
                () => egress.Client(MeshPeerClient.DefaultEgressName),
                derivedKey,
                () => trustStore?.ExportLocalSigningKeyCopy() ?? ECDsa.Create(ECCurve.NamedCurves.nistP256),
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
                    backends.Add(new CloudMeshShardVfsBackend(
                        spec.BackendId,
                        uri,
                        brainId,
                        () => egress.Client(CloudVfsEgressName),
                        derivedKey,
                        () => trustStore?.ExportLocalSigningKeyCopy() ?? ECDsa.Create(ECCurve.NamedCurves.nistP256),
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
            }
        }

        return backends;
    }
}
