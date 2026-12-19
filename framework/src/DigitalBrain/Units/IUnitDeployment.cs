using DigitalBrain.Contracts;

namespace DigitalBrain.Units;

[NeuronAlias("synapse.deployment")]
public interface IUnitDeployment
{
    Task<DeployOutcome> Propose(
        StoredBuild build,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> bindings,
        CancellationToken ct = default);

    [ReadOnlyCall]
    Task<BuildRef?> Ref(UnitView view, CancellationToken ct = default);

    [ReadOnlyCall]
    Task<StoredBuild?> Build(string hash, CancellationToken ct = default);

    [ReadOnlyCall]
    Task<UnitSourceView?> Source(CancellationToken ct = default);

    Task<string?> MarkStale(string currentContractAbiHash, CancellationToken ct = default);

    [OneWayCall]
    Task Refuse(string hash, string reason, CancellationToken ct = default);

    Task Retire(CancellationToken ct = default);
}
