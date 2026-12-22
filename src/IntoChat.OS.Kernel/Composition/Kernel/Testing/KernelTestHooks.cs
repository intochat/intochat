using System.Runtime.CompilerServices;
using System.Text.Json;
using DigitalBrain.Invocation;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.OS.Kernel.Composition.Kernel;
using Microsoft.Extensions.DependencyInjection;
using Orleans.Runtime;

namespace IntoChat.OS.Kernel.Composition.Kernel.Testing;

public static class KernelTestHooks
{
    public const string BrainAffineHost = "neuron.host";

    public static GrainId HostOf(DigitalBrain.NeuronId neuron, string? hostType = null)
        => GrainId.Create(hostType ?? KernelInvocationSink.HostTypeOfLoaded(neuron.Type) ?? BrainAffineHost, neuron.ToString());

    public static IAddressable Host(IServiceProvider services, DigitalBrain.NeuronId neuron)
        => Grains(services).GetGrain(HostOf(neuron));

    public static Task Remind(IServiceProvider services, GrainId host, string reminder, CancellationToken cancellationToken = default)
        => Grains(services).GetGrain<IRemindable>(host).ReceiveReminder(reminder, default, cancellationToken);

    public static Task Remind(IServiceProvider services, DigitalBrain.NeuronId neuron, string reminder, CancellationToken cancellationToken = default)
        => Remind(services, HostOf(neuron), reminder, cancellationToken);

    public static Task CollectIdleActivations(IServiceProvider services, CancellationToken cancellationToken = default)
        => Grains(services).GetGrain<IManagementGrain>(0).ForceActivationCollection(TimeSpan.Zero, cancellationToken);

    public static async Task<bool> IsActive(IServiceProvider services, GrainId grain, CancellationToken cancellationToken = default)
        => (await Grains(services).GetGrain<IManagementGrain>(0).GetActiveGrains(grain.Type, cancellationToken)).Contains(grain);

    public static IInvocationSink HostSink(IServiceProvider services, string hostType = BrainAffineHost)
    {
        _ = hostType;
        return services.GetRequiredService<IInvocationSink>();
    }

    public static IServiceCollection ShareGrains(this IServiceCollection target, IServiceProvider brain)
    {
        ArgumentNullException.ThrowIfNull(target);
        target.AddSingleton(Grains(brain));
        return target;
    }

    private static IGrainFactory Grains(IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services.GetRequiredService<IGrainFactory>();
    }
}
