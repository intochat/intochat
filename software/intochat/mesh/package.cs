using System.Runtime.CompilerServices;
using System.Text;
using DigitalBrain.Engine;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Software.IntoChat.Mesh;

[Signal("mesh.peer.pair")]
public sealed record MeshPeerPairRequested(string PeerId, string Endpoint) : Signal;

[Signal("mesh.peer.paired")]
public sealed record MeshPeerPaired(string PeerId, string Endpoint, int TrustedPeerCount) : Signal;

[SoftwarePackage("intochat", "mesh", "1.0.0")]
public sealed class MeshPackage : ISoftware
{
    public static readonly SoftwareId PackageId = new("intochat", "mesh");

    public static SoftwareDescriptor Descriptor => new(PackageId, "1.0.0")
    {
        Title = "Sovereign Mesh Transport",
        Description = "Peer-to-peer mTLS (:7443), WireGuard tunnel, LAN beacon, and BlindMeshRelay sync transport.",
        Isolation = SoftwareIsolation.HostTrusted,
        AllowOsNativeFallback = true,
        Hosting = new SoftwareHosting(
            ResourceName: "mesh",
            Endpoints: [new("mesh", TargetPort: 7443, HostPort: 7443)],
            Environment: new Dictionary<string, string>
            {
                ["IntoChatOS__Modules__mesh__Options__Enabled"] = "true",
                ["IntoChatOS__Modules__mesh__Options__MeshPort"] = "7443",
                ["IntoChatOS__Modules__mesh__Options__Tls13Only"] = "true",
            },
            ExplicitStart: true,
            OptionsSection: "IntoChatOS:Modules:mesh:Options"),
    };

    public static void Mount(ISoftwareContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var target = new NeuronId(context.BrainId, "mesh.trust", "main");
        _ = context
            .Neuron((brainId, sp) => new MeshTrustNeuron(new NeuronId(brainId, "mesh.trust", "main"), sp.GetService<ISoftwareStateProvider>()))
            .Synapse(WeightedSynapse.Pin<MeshPeerPairRequested>(new SynapseId("mesh.peer.pair"), NeuronTarget.All, target));
    }

    private sealed class MeshTrustNeuron(NeuronId id, ISoftwareStateProvider? store) : INeuron
    {
        private readonly Dictionary<string, string> _peers = new(StringComparer.OrdinalIgnoreCase);

        public NeuronId Id { get; } = id;

        public async IAsyncEnumerable<Signal> ProcessAsync(
            ReadOnlyMemory<Signal> signals,
            [EnumeratorCancellation] CancellationToken ct = default)
        {
            for (var i = 0; i < signals.Length; i++)
            {
                ct.ThrowIfCancellationRequested();
                if (signals.Span[i] is not MeshPeerPairRequested req) { continue; }
                _peers[req.PeerId] = req.Endpoint;
                if (store is not null)
                {
                    await store.WriteAsync(PackageId, $"peers/{req.PeerId}", Encoding.UTF8.GetBytes(req.Endpoint), ct);
                }

                yield return new MeshPeerPaired(req.PeerId, req.Endpoint, _peers.Count);
            }
        }
    }
}
