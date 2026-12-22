using System.Text;
using IntoChat.Host.Custody;
using IntoChat.Host.Http.Surface;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using IntoChat.Modules.Identity.Contracts.Accounts;
using IntoChat.Modules.Identity.Secrets;

namespace IntoChat.Kernel.Platform;

public static class KernelPlatformHosting
{
    public static void AddKernelPlatform(this ISiloBuilder silo)
    {
        ArgumentNullException.ThrowIfNull(silo);
        var services = silo.Services;
        if (services.Any(service => service.ServiceType == typeof(KernelPlatformRegistration))) { return; }
        services.AddSingleton<KernelPlatformRegistration>();
        services.AddOptions<OsBrainStoreOptions>().BindConfiguration(OsBrainStoreOptions.Key)
            .PostConfigure<IConfiguration>((options, configuration) =>
            {
                var home = configuration[IntoChat.Host.Configuration.IntoChatOSNames.HomeKey];
                if (!string.IsNullOrWhiteSpace(home)) { options.Directory = Path.Combine(home, "state"); }
            });
        services.AddSiloDiagnostics();
        services.TryAddSingleton<IMasterKeyCustody>(provider => new ConfiguredMasterKeyCustody(
            Encoding.UTF8.GetBytes(provider.GetRequiredService<IOptions<MasterKeyOptions>>().Value.MasterKey)));
        services.TryAddSingleton<IntoChat.Kernel.Platform.BrainTelemetry.BrainActivityHub>();
        services.Replace(ServiceDescriptor.Singleton<IntoChat.Kernel.IBrainActivityTap>(
            static sp => sp.GetRequiredService<IntoChat.Kernel.Platform.BrainTelemetry.BrainActivityHub>()));
        services.TryAddSingleton<IntoChat.Kernel.Platform.BrainTelemetry.WholeBrainGraphService>();
        services.TryAddSingleton<IntoChat.Invocation.IInvocationSink>(static sp => IntoChat.Kernel.Composition.Kernel.KernelInvocationSink.For(sp, string.Empty));
        services.AddGrpc();
        services.TryAddSingleton<NeuronSurface>();
        services.AddKernelBrainRelayTransport();
    }

    public static IEndpointRouteBuilder MapKernelPlatform(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        RuntimeManagementEndpoints.Map(endpoints);
        endpoints.MapSiloDiagnostics();
        endpoints.MapGrpcService<NeuronsGrpcService>().WithMetadata(GuestSurface.Door.Instance);
        return endpoints;
    }

    private sealed class KernelPlatformRegistration;
}
