using DigitalBrain;
using DigitalBrain.Kernel;

namespace IntoChat.OS.Host.Kernel;

public interface IKernel : IBrainObserver
{
    IAsyncEnumerable<BrainInstance> InstancesIn(string brain, string? type, CancellationToken cancellationToken = default);

    Task<BrainInstance[]> Running(CancellationToken cancellationToken = default);

    string TypeOf(Type contract);

    Task Retire(string type, string key, CancellationToken cancellationToken = default);

    Task<Feature[]> Features(string brain, CancellationToken cancellationToken = default);

    Task LoadFeature(string brain, Feature feature, BrainType[] types, CancellationToken cancellationToken = default);

    Task UnloadFeature(string brain, string name, CancellationToken cancellationToken = default);

    Task CancelFlow(BrainId brain, NeuronId flowId, string? operationId, string reason, CancellationToken cancellationToken = default);
}
