using IntoChat.Capabilities;
namespace IntoChat.Sdk.Connectors.Connections;

public sealed record BrainConnection(string Key, string Label, bool Connected, IReadOnlyList<CapabilityId> Provides, string? Root);

public interface ICapabilityConnections
{
    Task<IReadOnlyList<BrainConnection>> ListInOrder(BrainId brain, CancellationToken ct);

    Task<TCapability> Bind<TCapability>(BrainId brain, string key, string callerApp, CancellationToken ct) where TCapability : class;

    Task RequestConnection(BrainId brain, CapabilityId capability, string callerApp, CancellationToken ct);
}

public interface ICapabilityBindingInterceptor
{
    TCapability Wrap<TCapability>(BrainId brain, BrainConnection connection, string callerApp, TCapability capability) where TCapability : class;
}
