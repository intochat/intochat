using Orleans.Runtime;
using Orleans.Storage;

namespace DigitalBrain.Runtime.Orleans;

public sealed class UnregisteredClusterStorage : IGrainStorage
{
    public const string Message = "The cluster store is BrainLog; call AddBrainStorage through "
        + ClusterStoreHosting.HookName + " before UseTopology.";

    public Task ReadStateAsync<T>(string stateName, GrainId grainId, IGrainState<T> grainState) => throw new InvalidOperationException(Message);

    public Task WriteStateAsync<T>(string stateName, GrainId grainId, IGrainState<T> grainState) => throw new InvalidOperationException(Message);

    public Task ClearStateAsync<T>(string stateName, GrainId grainId, IGrainState<T> grainState) => throw new InvalidOperationException(Message);
}
