using IntoChat.Capabilities.Connections;
using IntoChat.Capabilities.Storage;
using IntoChat.Host.Kernel;
using IntoChat.Host.Machine;
using IntoChat.Host.Modules;
using IntoChat.Host.Orleans;
using IntoChat.Kernel;
using IntoChat.Modules;
using IntoChat.Modules.Identity.Hosting;
using IntoChat.Operations;
using IntoChat.Persistence;
using IntoChat.Software;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Orleans.Configuration;
using Orleans.Versions.Compatibility;
using Orleans.Versions.Selector;

namespace IntoChat.BrainHost.Kernel;

public static class BrainHostSiloExtensions
{
    public static ISiloBuilder AddIntoChatBrainHost(
        this ISiloBuilder silo,
        IEnumerable<SoftwareDescriptor> modules,
        Action<IServiceCollection>? registerAdditionalNeurons = null,
        Action<DigitalBrain.Runtime.Orleans.Serialization.OrleansJsonRegistry>? registerJsonTypes = null)
    {
        ArgumentNullException.ThrowIfNull(silo);
        var selected = modules.ToArray();
        _ = silo.Services.AddSingleton(provider => new ModuleInventory(selected, provider.GetService<IReadOnlyList<ModuleStatus>>()));
        silo.Services.TryAddSingleton<IntoChat.Host.Http.Surface.IContractAssemblySource>(provider => provider.GetRequiredService<ModuleInventory>());
        foreach (var module in selected)
        {
            foreach (var setting in module.Settings) { setting.Bind?.Invoke(silo.Services); }
        }
        _ = silo.Services.AddMachineId();
        silo.Services.TryAddSingleton(provider => new CompiledTypes(
            provider.GetRequiredService<ModuleInventory>(),
            provider.GetServices<IModuleTypeSource>()));
        silo.Services.TryAddSingleton(TimeProvider.System);
        silo.Services.TryAddSingleton<IOperationDriverLifetime, HostInstanceLifetime>();
        silo.Services.TryAddSingleton<IOperationHandler<WritePlan>, StorageWriteHandler>();
        _ = silo.Services.AddOptions<Orleans.Hosting.ReminderOptions>().Configure<IConfiguration>((options, configuration) =>
        {
            var period = configuration.GetValue<TimeSpan?>(IntoChat.Modules.Time.TimeHosting.MinimumReminderPeriodKey);
            if (period is { } value && value > TimeSpan.Zero) { options.MinimumReminderPeriod = value; }
        });

        silo.AddIntoChatPersistence();
        _ = silo.UseIntoChatDigitalBrainRuntime(registry =>
        {
            RegisterBrainHostJsonTypes(registry);
            registerJsonTypes?.Invoke(registry);
        });
        registerAdditionalNeurons?.Invoke(silo.Services);
        ConfigureFiltersAndKernelObserver(silo);
        _ = silo.Services.AddIntoChatOSConnections();
        return silo;
    }

    private static void RegisterBrainHostJsonTypes(DigitalBrain.Runtime.Orleans.Serialization.OrleansJsonRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        _ = registry
            .RegisterSignal<IntoChat.Modules.AI.Calls.CallRoomStateChanged>()
            .RegisterSignal<IntoChat.Modules.AI.Calls.CallStarted>()
            .RegisterSignal<IntoChat.Modules.AI.Calls.SpeechTranscribed>()
            .RegisterSignal<IntoChat.Modules.AI.Calls.CallEnded>()
            .RegisterSignal<IntoChat.Signals.CallStarted>()
            .RegisterSignal<IntoChat.Signals.CallAudioSegment>()
            .RegisterSignal<IntoChat.Signals.CallEnded>()
            .RegisterSignal<IntoChat.Signals.SpeechTranscribed>()
            .RegisterSignal<IntoChat.Signals.ChatMessagePosted>()
            .RegisterSignal<IntoChat.Signals.ChatTurnCompleted>();
    }

    public static IServiceCollection AddIntoChatOSConnections(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _ = services.AddIdentityBrainMembership();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IModuleTypeSource, ConnectionTypeSource>());
        services.TryAddSingleton<ISecretRedactor, SecretRedactor>();
        services.TryAddSingleton<IConnectionBindings, NoConnectionBindings>();
        services.TryAddSingleton(NeuronTypeSearch.Create);
        services.TryAddSingleton<IntoChat.Host.Http.Surface.INeuronContractSearch>(sp => sp.GetRequiredService<NeuronTypeSearch>());
        return services;
    }

    private static void ConfigureFiltersAndKernelObserver(ISiloBuilder silo)
    {
        silo.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IIncomingGrainCallFilter, SiloAccessCallFilter>());
        silo.Services.TryAddSingleton<OsKernel>();
        silo.Services.TryAddSingleton<IKernel>(sp => sp.GetRequiredService<OsKernel>());
        _ = silo.Services.Replace(ServiceDescriptor.Singleton<IBrainObserver>(sp => sp.GetRequiredService<OsKernel>()));
        _ = silo.Services.AddOptions<InstanceDirectoryOptions>().BindConfiguration(InstanceDirectoryOptions.Key)
            .Validate(options => options.Limit > 0, "The instance directory limit must be positive.").ValidateOnStart();
        _ = silo.Configure<GrainVersioningOptions>(options =>
        {
            options.DefaultCompatibilityStrategy = nameof(BackwardCompatible);
            options.DefaultVersionSelectorStrategy = nameof(LatestVersion);
        });
    }

    private sealed class ConnectionTypeSource : IModuleTypeSource
    {
        public IEnumerable<BrainType> TypesOf(SoftwareDescriptor module)
        {
            ArgumentNullException.ThrowIfNull(module);
            return module.Connectors.Select(connector => new BrainType(
                connector.Id,
                connector.Id,
                TypeKind.Connector,
                module.RuntimeId.ToString(),
                connector.DisplayName,
                [.. connector.Neurons.Concat(connector.Signals).Select(type => type.FullName!)],
                []));
        }
    }
}
