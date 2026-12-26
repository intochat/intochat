using IntoChat.Kernel;
namespace IntoChat.Sdk.Identity.Access;

public sealed record ObservedWire(NeuronId Publisher, NeuronId Subscriber, string Signal, string Kind);

public sealed record SignalDelivery(long Sequence, NeuronId Publisher, string Signal, DateTimeOffset Timestamp);

public interface IBrainObserver
{
    IAsyncEnumerable<BrainInstance> Instances<T>(CancellationToken cancellationToken) where T : class;

    IAsyncEnumerable<BrainInstance> Instances(string? type, CancellationToken cancellationToken = default);

    Task<BrainType[]> Types(CancellationToken cancellationToken = default);

    Task<string[]> Brains(CancellationToken cancellationToken = default);

    Task<ObservedWire[]> Wires(CancellationToken cancellationToken = default);

    IAsyncEnumerable<SignalDelivery> Deliveries(CancellationToken cancellationToken = default);

    Task<System.Text.Json.JsonElement?> State(NeuronId id, CancellationToken cancellationToken = default);
}
