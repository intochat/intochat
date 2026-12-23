using IntoChat.Access;
using IntoChat.Capabilities.Storage;
using IntoChat.Confirmation;
using IntoChat.Host.Kernel;
using IntoChat.Kernel;
using IntoChat.Neurons;
using IntoChat.Operations;
using IntoChat.Units;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace IntoChat.Host.Runtime;

internal static class HostOperationsHosting
{
    public static void AddHostOperationsAndSynapses(this IServiceCollection services)
    {
        services.TryAddSingleton<SynapseCatalogSource>(static sp =>
        {
            var compiled = sp.GetService<CompiledTypes>();
            if (compiled is not null)
            {
                try
                {
                    return new SynapseCatalogSource(SynapseCatalog.Scan([.. compiled.Assemblies.Distinct()]));
                }
                catch
                {
                }
            }

            return new SynapseCatalogSource(SynapseCatalog.Scan());
        });
        services.TryAddSingleton<ISynapseCatalogSource>(static sp => sp.GetRequiredService<SynapseCatalogSource>());

        services.TryAddSingleton<OperationRegistry>();
        services.TryAddSingleton<StorageWriteHandler>(static sp =>
            new StorageWriteHandler(sp.GetRequiredService<IStorageOwnerSource>()));
        services.TryAddSingleton<OperationHandlers>(static sp =>
        {
            var handlers = new OperationHandlers();
            handlers.Register(sp.GetRequiredService<StorageWriteHandler>());
            return handlers;
        });

        services.TryAddSingleton<HostAmbientOperations>();
        services.TryAddSingleton<IOperations>(static sp => sp.GetRequiredService<HostAmbientOperations>());
        services.TryAddSingleton<IOperationsQuery>(static sp => sp.GetRequiredService<HostAmbientOperations>());

        services.TryAddSingleton<ISignalHistory, HostEmptySignalHistory>();
        services.TryAddSingleton<HostInMemoryHeldSynapses>();
        services.TryAddSingleton<IHeldSynapses>(static sp => sp.GetRequiredService<HostInMemoryHeldSynapses>());
    }

    private sealed class HostEmptySignalHistory : ISignalHistory
    {
        private static readonly Task<SignalPage> Empty = Task.FromResult(new SignalPage(0, 0, []));

        public Task<SignalPage> Read(NeuronId publisher, long since, int limit, CancellationToken ct) => Empty;
        public Task<SignalPage> Read(long since, int limit, CancellationToken ct) => Empty;
        public Task<SignalPage> ReadTrace(string traceId, long since, int limit, CancellationToken ct) => Empty;
    }

    private sealed class HostAmbientOperations(
        IServiceProvider services,
        ICallerAmbient callers,
        ILogger<NeuronOperations>? logger = null) : IOperations, IOperationsQuery
    {
        private static readonly BrainId DefaultOwnerBrain = new("owner");

        private NeuronOperations Current()
        {
            var brain = callers.Current?.Brain is { IsEmpty: false } active ? active : DefaultOwnerBrain;
            return new NeuronOperations(services, brain, "host", logger);
        }

        public Task<IOperation> Start(OperationPlan plan, CancellationToken ct = default)
            => Current().Start(plan, ct);

        public Task Cancel(OperationId id, CancellationToken ct = default)
            => Current().Cancel(id, ct);

        public Task<OperationView?> Read(OperationId id, CancellationToken ct = default)
            => Current().Read(id, ct);
    }
}
