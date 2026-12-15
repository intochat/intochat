using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Contracts;
using DigitalBrain.Kernel;
using DigitalBrain.Runtime.Http.Surface;
using IntoChat.OS.Host.Kernel;
using IntoChat.OS.Host.Modules;
using IntoChat.OS.Kernel;

namespace IntoChat.OS.Tests.Unit;

// The owner-trusted agent tool surface of a brain: what an agent acting for the owner in its own brain may call, derived
// from the live compiled catalog through the kernel access oracle (never from an authored contract list).
internal static class AgentSurfaceProbe
{
    internal static readonly IContractAssemblySource ContractAssemblies = new ModuleInventory(OperatingSystemModules.Modules);

    internal static BrainType[] HostedTypes => new CompiledTypes(new ModuleInventory(OperatingSystemModules.Modules), []).Entries;

    internal static Caller OwnerAgent(BrainId brain)
        => TestEdge.Authority.Agent(new Actor.Person("owner", "owner"), brain);

    internal static NeuronSurface Surface() => new(observer: new StaticObserver(HostedTypes));

    internal static async Task<Type[]> OwnerAgentContractsAsync(BrainId? brain = null, CancellationToken ct = default)
    {
        var derived = await Surface().ForCallerAsync(OwnerAgent(brain ?? new BrainId("owner")), ct).ConfigureAwait(false);
        var names = await derived.Contracts(ct).ConfigureAwait(false);
        return [.. names.Select(LoadedContracts.Find).Distinct()];
    }

    internal static async Task<ToolSchema[]> OwnerAgentToolSchemasAsync(CancellationToken ct = default)
    {
        var contracts = await OwnerAgentContractsAsync(ct: ct).ConfigureAwait(false);
        return [.. contracts.SelectMany(ToolSchemas.Of)];
    }

    private sealed class StaticObserver(BrainType[] types) : IBrainObserver
    {
        public IAsyncEnumerable<BrainInstance> Instances<T>(CancellationToken cancellationToken) where T : class
            => AsyncEnumerable.Empty<BrainInstance>();

        public IAsyncEnumerable<BrainInstance> Instances(string? type, CancellationToken cancellationToken = default)
            => AsyncEnumerable.Empty<BrainInstance>();

        public Task<BrainType[]> Types(CancellationToken cancellationToken = default) => Task.FromResult(types);

        public Task<string[]> Brains(CancellationToken cancellationToken = default) => Task.FromResult<string[]>([]);

        public Task<ObservedWire[]> Wires(CancellationToken cancellationToken = default) => Task.FromResult<ObservedWire[]>([]);

        public IAsyncEnumerable<SignalDelivery> Deliveries(CancellationToken cancellationToken = default)
            => AsyncEnumerable.Empty<SignalDelivery>();

        public Task<System.Text.Json.JsonElement?> State(NeuronId id, CancellationToken cancellationToken = default)
            => Task.FromResult<System.Text.Json.JsonElement?>(null);
    }
}
