namespace DigitalBrain.Capabilities;

public interface ICapabilityBroker
{
    Task<TCapability> Resolve<TCapability>(BrainId brain, CancellationToken ct) where TCapability : class;

    Task<IReadOnlyList<CapabilityConnection<TCapability>>> ResolveAll<TCapability>(BrainId brain, CancellationToken ct) where TCapability : class;
}

public sealed record CapabilityConnection<TCapability>(string ConnectionKey, string Label, TCapability Capability) where TCapability : class;
