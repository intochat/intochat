using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using DigitalBrain.Kernel;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.Runtime.Orleans.Storage;
using DigitalBrain.Runtime.Orleans.Synapses;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Orleans.BroadcastChannel;
using Orleans.Hosting;
using Orleans.Journaling;
using Orleans.Journaling.Json;
using Orleans.Storage;
using OrleansSdk = Orleans;

namespace DigitalBrain.Runtime.Orleans;

/// <summary>
/// Registers official Orleans grain storage (<c>cluster</c>), <c>Orleans.Streams</c>, <c>Orleans.BroadcastChannel</c>,
/// and <c>Orleans.Journaling</c> (<c>DurableGrain</c>) for DigitalBrain neurons without any custom binary <c>BrainLog</c> files.
/// </summary>
public static class BrainStorageHosting
{
    public const string BroadcastProviderName = "BrainUi";
    public const string StreamProviderName = "BrainStreams";
    public static ISiloBuilder AddBrainStorage(this ISiloBuilder silo, params Assembly[] signalAssemblies)
    {
        ArgumentNullException.ThrowIfNull(silo);
        AddBrainStorageServices(silo.Services, signalAssemblies);
        ConfigureOrleansStreamsBroadcastAndJournaling(silo);
        return silo;
    }

    public static IServiceCollection AddJournalPayloads(this IServiceCollection services, params Assembly[] assemblies)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(assemblies);
        services.AddSingleton(new SignalAssemblies(assemblies));
        services.TryAddSingleton(sp => new SignalTypeMap(
            sp.GetServices<SignalAssemblies>()
                .SelectMany(item => item.Assemblies)
                .Concat(Capabilities.CapabilityHosting.RegisteredPortAssemblies(sp))
                .Distinct(),
            TopologyHosting.ComposedModules(sp)
                .Concat(Capabilities.CapabilityHosting.RegisteredPortModules(sp))
                .Distinct()));
        services.TryAddSingleton<JournalPayloads>();
        return services;
    }

    public static IServiceCollection AddJournalFormatResolver(
        this IServiceCollection services,
        IJsonTypeInfoResolver resolver)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(resolver);
        services.Configure<JsonJournalOptions>(options => options.AddTypeInfoResolver(resolver));
        return services;
    }

    public static IServiceCollection AddDefaultJournalFormatResolvers(this IServiceCollection services)
        => AddJournalFormatResolver(services, BrainJournalPrimitiveJsonContext.Default);

    private static void ConfigureOrleansStreamsBroadcastAndJournaling(ISiloBuilder silo)
    {
        if (!silo.Services.Any(static d => d.ServiceType == typeof(OrleansPrimitivesRegistered)))
        {
            silo.Services.AddSingleton(new OrleansPrimitivesRegistered());
            silo.AddBroadcastChannel(OrleansBrainCoordinator.BroadcastProviderName, static o => o.FireAndForgetDelivery = false);

            // Default in-memory streams & volatile journaling if Azure / CloudStorage did not already bind AzureQueueStreams & AzureBlobJournalStorage.
            if (!silo.Services.Any(static d => d.IsKeyedService && Equals(d.ServiceKey, OrleansBrainCoordinator.StreamProviderName)))
            {
                silo.AddMemoryStreams(OrleansBrainCoordinator.StreamProviderName);
                if (!silo.Services.Any(static d => d.ServiceType == typeof(IGrainStorage) && Equals(d.ServiceKey, "PubSubStore")))
                {
                    silo.AddMemoryGrainStorage("PubSubStore");
                }
            }

            if (!silo.Services.Any(static d => d.ServiceType == typeof(IJournalStorageProvider)))
            {
                silo.AddVolatileJournalStorage();
            }

            silo.UseJsonJournalFormat(BrainJournalPrimitiveJsonContext.Default);
        }
    }

    internal static IServiceCollection AddBrainStorageServices(IServiceCollection services, Assembly[] signalAssemblies)
    {
        DigitalBrain.Invocation.RuntimeProtocol.Register(BrainOutboxJsonContext.Default);
        AddDefaultJournalFormatResolvers(services);
        var runtime = RuntimeOptions.From(services);
        services.AddOptions<BrainStoreOptions>()
            .PostConfigure<IConfiguration>((options, configuration) => options.Directory = StateHome.Resolve(configuration, runtime).State);
        services.AddJournalPayloads(signalAssemblies);
        SynapseRetentionHosting.AddRetentionOptions(services, runtime);
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IRetentionPolicy, DefaultRetentionPolicy>();
        services.TryAddSingleton<IBrainKeyCustody, ConfiguredBrainKeyCustody>();
        services.TryAddSingleton<BrainStorageKeys>();
        services.TryAddSingleton<DigitalBrain.Brains.IBrainCapabilityPolicy, DigitalBrain.Brains.DefaultBrainCapabilityPolicy>();
        services.TryAddSingleton(sp =>
        {
            var index = new DeclarativeReactsIndex();
            if (sp.GetService<NeuronTypeRegistry>() is { } types)
            {
                index.RegisterRange(types.Registrations.Select(static r => (r.Type, r.Class)));
            }
            return index;
        });
        services.TryAddSingleton(sp =>
        {
            var coordinator = new OrleansBrainCoordinator(
                sp,
                RuntimeOptions.From(sp),
                sp.GetRequiredService<JournalPayloads>(),
                sp.GetRequiredService<TimeProvider>(),
                sp.GetRequiredService<IRetentionPolicy>(),
                sp.GetService<DigitalBrain.Brains.IBrainResidencyRegistry>(),
                sp.GetService<BrainStorageKeys>());

            coordinator.OnJournalCreated = journal =>
            {
                var types = sp.GetService<NeuronTypeRegistry>();
                var grains = sp.GetService<OrleansSdk.IGrainFactory>();
                var faults = sp.GetService<PublishFaults>();
                var payloads = sp.GetService<JournalPayloads>();
                var loggerFactory = sp.GetService<ILoggerFactory>();
                var nudge = sp.GetService<INudge>()
                    ?? (grains is not null && types is not null
                        ? new GrainNudge(grains, types, payloads, faults, loggerFactory?.CreateLogger<GrainNudge>(), sp.GetService<HeldSynapses>(), sp.GetService<DigitalBrain.Units.UnitResolver>())
                        : null);
                if (nudge is not null)
                {
                    var signalTypes = payloads?.Types;
                    var declarativeReacts = sp.GetService<DeclarativeReactsIndex>();
                    journal.Fanout = new Fanout(
                        journal,
                        nudge,
                        alias => signalTypes is not null && signalTypes.TryResolve(alias, out var signalType) ? signalType : null,
                        (pub, sigs) =>
                        {
                            if (faults?.ShouldFail(pub) == true)
                            {
                                throw new InvalidOperationException("PublishFaults: FailAfterAppend.");
                            }
                            sp.GetService<Signalling.ClusterListeners>()?.Offer(pub, sigs);
                            PublishToBroadcastChannel(sp, journal.Brain.Value, pub, sigs, payloads, sp.GetRequiredService<TimeProvider>());
                        },
                        declarativeReacts,
                        neuronType => types?.TryGetRegistration(neuronType, out var r) == true ? r.Class : null,
                        journal.Brain,
                        loggerFactory?.CreateLogger<Fanout>());
                }
            };
            return coordinator;
        });

        services.TryAddSingleton<DigitalBrain.Brains.IBrainResidencyStorage>(sp => sp.GetRequiredService<OrleansBrainCoordinator>());
        services.TryAddSingleton<Func<BrainId, ISignalHistory>>(sp =>
        {
            var coordinator = sp.GetRequiredService<OrleansBrainCoordinator>();
            return brain => coordinator.For(brain.Value);
        });
        services.TryAddSingleton<IBrainJournalWriter>(sp => new BrainJournalWriter(sp.GetRequiredService<OrleansBrainCoordinator>()));

        foreach (var descriptor in services.Where(d => d.ServiceType == typeof(IGrainStorage) && Equals(d.ServiceKey, runtime.ClusterGrainStorage)).ToArray())
        {
            services.Remove(descriptor);
        }
        services.AddKeyedSingleton<IGrainStorage>(runtime.ClusterGrainStorage, (sp, _) => new OrleansClusterGrainStorage(sp.GetRequiredService<OrleansBrainCoordinator>()));
        return services;
    }

    private static void PublishToBroadcastChannel(
        IServiceProvider services,
        string brainId,
        NeuronId publisher,
        IReadOnlyList<Signal> signals,
        JournalPayloads? payloads,
        TimeProvider clock)
    {
        if (payloads is null || signals.Count == 0) { return; }
        var client = services.GetService<OrleansSdk.IClusterClient>();
        if (client is null) { return; }
        try
        {
            var broadcast = client.GetBroadcastChannelProvider(OrleansBrainCoordinator.BroadcastProviderName);
            var writer = broadcast.GetChannelWriter<BrainSignalBroadcastFrame>(ChannelId.Create("brain.signals", brainId));
            var nowMs = clock.GetUtcNow().ToUnixTimeMilliseconds();
            var (traceId, causationId) = CurrentCause.Stamp();
            foreach (var signal in signals)
            {
                var encoded = payloads.EncodeSignal(signal);
                _ = writer.Publish(new BrainSignalBroadcastFrame(
                    brainId, 0, 0, publisher.ToString(), encoded.Type, encoded.Json, traceId, causationId, nowMs));
            }
        }
        catch
        {
            // Best-effort live UI broadcast; durable state and streams are independent.
        }
    }

    private sealed class OrleansPrimitivesRegistered;
}

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(byte[]))]
[JsonSerializable(typeof(bool))]
[JsonSerializable(typeof(byte))]
[JsonSerializable(typeof(sbyte))]
[JsonSerializable(typeof(short))]
[JsonSerializable(typeof(ushort))]
[JsonSerializable(typeof(int))]
[JsonSerializable(typeof(uint))]
[JsonSerializable(typeof(long))]
[JsonSerializable(typeof(ulong))]
[JsonSerializable(typeof(float))]
[JsonSerializable(typeof(double))]
[JsonSerializable(typeof(decimal))]
[JsonSerializable(typeof(Guid))]
[JsonSerializable(typeof(DateTime))]
[JsonSerializable(typeof(DateTimeOffset))]
[JsonSerializable(typeof(TimeSpan))]
[JsonSerializable(typeof(Dictionary<string, uint>))]
[JsonSerializable(typeof(Dictionary<uint, string>))]
[JsonSerializable(typeof(Dictionary<string, string>))]
internal sealed partial class BrainJournalPrimitiveJsonContext : JsonSerializerContext;

public sealed class BrainStorageRegistration(params Assembly[] signalAssemblies) : IClusterStoreRegistration
{
    public void Register(ISiloBuilder silo) => silo.AddBrainStorage(signalAssemblies);
}
