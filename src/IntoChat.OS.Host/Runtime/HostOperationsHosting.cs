using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Confirmation;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Operations;
using DigitalBrain.Units;
using IntoChat.OS.Host.Kernel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Host.Runtime;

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

        services.TryAddSingleton<ApprovalWaiters>();
        services.TryAddSingleton<IConfirmations, HostAmbientConfirmations>();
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

    private sealed class HostAmbientConfirmations(
        IServiceProvider services,
        ICallerAmbient callers,
        ApprovalWaiters waiters,
        TimeProvider? time = null,
        ILogger<AwaitedConfirmations>? logger = null) : IConfirmations
    {
        private static readonly BrainId DefaultOwnerBrain = new("owner");

        private BrainId ActiveBrain => callers.Current?.Brain is { IsEmpty: false } active ? active : DefaultOwnerBrain;

        private AwaitedConfirmations Current()
        {
            var brain = ActiveBrain;
            var proxies = services.GetRequiredService<INeuronProxies>();
            var requests = proxies.Get<IConfirmationRequests>(IConfirmationRequests.Of(brain));
            var inbox = proxies.Get<IConfirmationInbox>(new NeuronId(brain, ConfirmationsNeuron.NeuronType, IConfirmations.ConfirmationsNeuronKey));
            var policy = services.GetService<ConfirmationPolicies>()?.For(brain.Value) ?? ConfirmationPolicy.DestructiveOnly;
            return new AwaitedConfirmations(requests, inbox, policy, waiters, time, logger);
        }

        public ConfirmationPolicy Policy
            => services.GetService<ConfirmationPolicies>()?.For(ActiveBrain.Value) ?? ConfirmationPolicy.DestructiveOnly;

        public Task<ConfirmationResult> Confirm(ConfirmationPlan plan, CancellationToken ct = default)
            => Current().Confirm(plan, ct);

        public Task Resolve(string planId, bool approve, CancellationToken ct = default)
            => Current().Resolve(planId, approve, ct);

        public Task ResolveOption(string planId, int optionIndex, CancellationToken ct = default)
            => Current().ResolveOption(planId, optionIndex, ct);
    }
}
