using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Confirmation;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Operations;
using DigitalBrain.Runtime.Orleans.Capabilities.Storage;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.Runtime.Orleans.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Orleans.Hosting;

namespace DigitalBrain.Runtime.Orleans.Signalling;

internal static class RuntimeServicesHosting
{
    internal static ISiloBuilder AddRuntimeServices(this ISiloBuilder silo)
    {
        _ = silo.AddNeuronHosting(typeof(RuntimeServicesHosting).Assembly);
        _ = silo.Services.AddOptions<SessionSynapseOptions>().BindConfiguration(RuntimeOptions.From(silo.Services).SignallingSection);
        RegisterCoreServices(silo.Services);
        RegisterOperations(silo.Services);
        RegisterNeuronBindings(silo.Services);
        _ = silo.Services.AddJournalPayloads(typeof(OperationStarted).Assembly);
        return silo;
    }

    private static void RegisterCoreServices(IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        _ = services.AddSingleton<RuntimeClock>();
        _ = services.AddSingleton<BrainListeners>();
        _ = services.AddSingleton<IBrainListeners>(sp => sp.GetRequiredService<BrainListeners>());
        _ = services.AddSingleton<ClusterListeners>();
        _ = services.AddSingleton<IClusterListeners>(sp => sp.GetRequiredService<ClusterListeners>());
        services.AddNeuronProxies();
        services.TryAddSingleton<DeliveryHub>();
        services.TryAddSingleton<IBrainObserver, ClusterBrainObserver>();
        services.TryAddSingleton(sp => new AskProgressHub(sp.GetService<TimeProvider>() ?? TimeProvider.System));
        services.TryAddSingleton<IAskProgress>(sp => sp.GetRequiredService<AskProgressHub>());
        services.TryAddSingleton<ApprovalWaiters>();
    }

    private static void RegisterOperations(IServiceCollection services)
    {
        _ = services.AddSingleton<OperationRegistry>();
        services.TryAddSingleton<IOperationDriverLifetime, SiloDriverLifetime>();
        services.TryAddSingleton<IStorageOwnerSource, BrokerStorageOwners>();
        services.TryAddSingleton<IOperationHandler<WritePlan>, StorageWriteHandler>();
        _ = services.AddSingleton(sp =>
        {
            var handlers = new OperationHandlers();
            if (sp.GetService<IOperationHandler<WritePlan>>() is { } storageHandler) { handlers.Register(storageHandler); }
            return handlers;
        });
    }

    private static void RegisterNeuronBindings(IServiceCollection services)
    {
        _ = services.AddSingleton(new NeuronBinding(typeof(IOperations), (sp, id) => new NeuronOperations(sp, id.Brain, id.ToString(), sp.GetService<ILogger<NeuronOperations>>())));
        _ = services.AddSingleton(new NeuronBinding(typeof(IOperationsQuery), (sp, id) => new NeuronOperationsQuery(sp, id.Brain)));
        _ = services.AddSingleton(new NeuronBinding(typeof(ISignalHistory), (sp, id) => (sp.GetService<Func<BrainId, ISignalHistory>>()
            ?? throw new InvalidOperationException("Signal history needs BrainStorageRegistration."))(id.Brain)));
        _ = services.AddSingleton(new NeuronBinding(typeof(IConfirmations), (sp, id) =>
        {
            var req = NeuronHosting.Get<IConfirmationRequests>(sp, IConfirmationRequests.Of(id.Brain));
            var inbox = NeuronHosting.Get<IConfirmationInbox>(sp, IConfirmationRequests.Of(id.Brain));
            var policy = (sp.GetService(typeof(ConfirmationPolicies)) as ConfirmationPolicies)?.For(id.Brain.Value) ?? ConfirmationPolicy.DestructiveOnly;
            return new AwaitedConfirmations(req, inbox, policy, sp.GetService<ApprovalWaiters>(), logger: sp.GetService<ILogger<AwaitedConfirmations>>());
        }));
    }
}
