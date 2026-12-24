using System.Runtime.CompilerServices;
using System.Text;
using DigitalBrain.Engine;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Software.Relatedb.Relate;

[Signal("relate.delta.apply")]
public sealed record RelateDeltaApplyRequested(long SequenceId, string SourceNodeId, string Relation, string TargetNodeId) : Signal;

[Signal("relate.delta.applied")]
public sealed record RelateDeltaApplied(long SequenceId, bool Applied, int TotalEdges) : Signal;

[SoftwarePackage("relatedb", "relate", "1.0.0")]
public sealed class RelatePackage : ISoftware
{
    public static readonly SoftwareId PackageId = new("relatedb", "relate");

    public static SoftwareDescriptor Descriptor => new(PackageId, "1.0.0")
    {
        Title = "RelateDB Property Graph",
        Description = "Idempotent IRelate property graph engine tailing Postgres delta_envelopes by monotonic SequenceId.",
        Isolation = SoftwareIsolation.HostTrusted,
        AllowOsNativeFallback = false,
        ProvidedCapabilities = ["storage.graph"],
        Requires = [new SoftwareId("postgres", "postgres")],
    };

    public static void Mount(ISoftwareContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var target = new NeuronId(context.BrainId, "relate.graph", "main");
        _ = context
            .Neuron((brainId, sp) => new RelateGraphDeltaNeuron(new NeuronId(brainId, "relate.graph", "main"), sp.GetService<ISoftwareStateProvider>()))
            .Synapse(WeightedSynapse.Pin<RelateDeltaApplyRequested>(new SynapseId("relate.delta.apply"), NeuronTarget.All, target));
    }

    private sealed class RelateGraphDeltaNeuron(NeuronId id, ISoftwareStateProvider? store) : INeuron
    {
        private readonly HashSet<string> _edges = new(StringComparer.Ordinal);
        private long _highWaterSequence;

        public NeuronId Id { get; } = id;

        public async IAsyncEnumerable<Signal> ProcessAsync(
            ReadOnlyMemory<Signal> signals,
            [EnumeratorCancellation] CancellationToken ct = default)
        {
            for (var i = 0; i < signals.Length; i++)
            {
                ct.ThrowIfCancellationRequested();
                if (signals.Span[i] is not RelateDeltaApplyRequested req) { continue; }
                if (req.SequenceId <= _highWaterSequence)
                {
                    yield return new RelateDeltaApplied(req.SequenceId, Applied: false, _edges.Count);
                    continue;
                }

                _highWaterSequence = req.SequenceId;
                var edgeKey = $"{req.SourceNodeId}-[{req.Relation}]->{req.TargetNodeId}";
                _edges.Add(edgeKey);
                if (store is not null)
                {
                    await store.WriteAsync(PackageId, $"checkpoint/seq", Encoding.UTF8.GetBytes(_highWaterSequence.ToString(System.Globalization.CultureInfo.InvariantCulture)), ct);
                    await store.WriteAsync(PackageId, $"edges/{req.SequenceId:D6}", Encoding.UTF8.GetBytes(edgeKey), ct);
                }

                yield return new RelateDeltaApplied(req.SequenceId, Applied: true, _edges.Count);
            }
        }
    }
}
