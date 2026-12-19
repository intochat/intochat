using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Compute;
using DigitalBrain.Capabilities.Connections.Broker;
using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Confirmation;
using DigitalBrain.Contracts;
using DigitalBrain.Hosting;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Operations;
using DigitalBrain.Runtime.Orleans.Capabilities;
using DigitalBrain.Runtime.Orleans.Capabilities.Storage;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.Runtime.Orleans.Testing;
using DigitalBrain.Runtime.Orleans.Tests.Integration.Hosting;
using DigitalBrain.Testing.Conformance.Storage;
using Microsoft.Extensions.DependencyInjection;
using Orleans.Hosting;

namespace DigitalBrain.Runtime.Orleans.Tests.Integration.Operations;

public sealed class OperationConnections : ICapabilityConnections
{
    public InMemoryStorage A { get; } = new("a");
    public SlowStorage B { get; } = new(new InMemoryStorage("b"));

    public Task<IReadOnlyList<BrainConnection>> ListInOrder(BrainId brain, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<BrainConnection>>(
        [
            new BrainConnection("a", "A", true, [Capability.Storage.V1], null),
            new BrainConnection("b", "B", true, [Capability.Storage.V1], null),
        ]);

    public Task<TCapability> Bind<TCapability>(BrainId brain, string key, string callerApp, CancellationToken ct) where TCapability : class
        => Task.FromResult((TCapability)(object)(key == "a" ? A : B));

    public Task RequestConnection(BrainId brain, CapabilityId capability, string callerApp, CancellationToken ct) => Task.CompletedTask;

    public static Task<OperationResult> Result(IStorage storage, OperationId id, CancellationToken ct)
    {
        while (storage is RecordingStorage recording) { storage = recording.Inner; }
        if (storage is SlowStorage slow) { storage = slow.Inner; }
        return ((InMemoryStorage)storage).Operations.WaitFor(id, ct);
    }
}

public sealed class SlowStorage(InMemoryStorage inner) : IStorage
{
    public InMemoryStorage Inner { get; } = inner;
    public TimeSpan Delay { get; set; }

    public Task<StorageDescriptor> Describe(CancellationToken ct = default) => Inner.Describe(ct);
    public Task<IReadOnlyList<Item>> Roots(CancellationToken ct = default) => Inner.Roots(ct);
    public Task<Page<Item>> List(ItemId folder, ListQuery query, CancellationToken ct = default) => Inner.List(folder, query, ct);
    public Task<Item> Stat(ItemId id, CancellationToken ct = default) => Inner.Stat(id, ct);
    public Task<Content> Read(ItemId id, ByteRange? range, CancellationToken ct = default) => Inner.Read(id, range, ct);
    public Task<OperationId> Write(WritePlan plan, CancellationToken ct = default) => Inner.Write(plan, ct);
    public Task<Page<Item>> Search(SearchQuery query, CancellationToken ct = default) => Inner.Search(query, ct);
    public Task<IReadOnlyList<Item>> Ancestors(ItemId id, CancellationToken ct = default) => Inner.Ancestors(id, ct);
    public Task<StorageReadStream> OpenRead(ItemId item, ByteRange? range, CancellationToken ct = default) => Inner.OpenRead(item, range, ct);

    public async Task<StorageWriteStream> OpenWrite(WritePlan plan, CancellationToken ct = default)
    {
        if (Delay > TimeSpan.Zero)
        {
            using var timer = new PeriodicTimer(Delay);
            await timer.WaitForNextTickAsync(ct);
        }
        return await Inner.OpenWrite(plan, ct);
    }
}

[NeuronAlias("test.writer")]
public interface IWriter
{
    Task<string> CreateFolder(string parent, string name);
}

[Neuron("probe.writer")]
public sealed class WriterNeuron(IOperations operations) : Neuron, IWriter
{
    public async Task<string> CreateFolder(string parent, string name)
        => (await operations.Start(WritePlan.CreateFolder(new ItemId(parent), name), CancellationToken.None)).Id.Value;
}

public sealed class OperationSilo : IAsyncLifetime
{
    internal const string DriverLifetime = "operation-silo-process";
    private readonly TempHome _home = new();
    private IInProcessHost? _host;

    public OperationConnections Connections { get; } = new();
    internal bool? DriverEnded { get; set; }
    public IServiceProvider Services => (_host ?? throw new InvalidOperationException("Not started.")).Services;
    public Task Restart(CancellationToken ct) => _host!.Restart(ct);

    internal NeuronOperations Operations(string brain) => new(Services, new BrainId(brain), "fact");
    internal IOperationNeuron Entity(string brain, OperationId id) => NeuronOperationsQuery.ResolveNeuron(Services, new BrainId(brain), id);

    internal async Task<List<Signal>> Signals(string brain, OperationId id, CancellationToken ct)
    {
        var history = Services.GetRequiredService<DigitalBrain.Runtime.Orleans.Storage.OrleansBrainCoordinator>().For(brain);
        var page = await history.Read(new NeuronId(new BrainId(brain), OperationNeuron.NeuronType, id.Value), 0, SignalPage.MaxLimit, ct);
        return [.. page.Signals.Select(item => item.Signal)];
    }

    public async ValueTask InitializeAsync()
        => _host = await new LocalSiloHostFactory(new Stores(), services =>
        {
            services.AddSingleton<ICapabilityConnections>(Connections);
            services.AddSingleton<StorageWriteResult>(OperationConnections.Result);
            services.AddSingleton(new ConfirmationPolicies
            {
                DefaultPolicy = ConfirmationPolicy.Never,
                Brains = new(StringComparer.Ordinal)
                {
                    ["op-wait-human"] = ConfirmationPolicy.Always,
                    ["op-new-endpoint"] = ConfirmationPolicy.Always,
                    ["op-gate"] = ConfirmationPolicy.Always,
                }
            });
            services.AddSingleton<IOperationDriverLifetime>(new Lifetime(this));
        }).Start(new InProcessHostOptions { Home = _home.Path, Modules = [typeof(HostingModule)] }, CancellationToken.None);

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (_host is not null) { await _host.DisposeAsync(); }
        }
        finally
        {
            _home.Dispose();
        }
    }

    private sealed class Stores : IClusterStoreRegistration
    {
        public void Register(ISiloBuilder silo) => silo.AddBrainStorage(typeof(HostingModule).Assembly);
    }

    private sealed class Lifetime(OperationSilo owner) : IOperationDriverLifetime
    {
        public string? Capture() => DriverLifetime;
        public bool? HasEnded(string token) => token == DriverLifetime ? owner.DriverEnded : null;
    }
}

internal static class OperationTrees
{
    public static async Task<List<Item>> Children(this IStorage storage, ItemId folder)
        => [.. (await storage.List(folder, new ListQuery(null, ListQuery.MaxPageSize))).Items];
}
