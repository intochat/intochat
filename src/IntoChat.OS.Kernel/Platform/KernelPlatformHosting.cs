using System.Text;
using IntoChat.OS.Host.Custody;
using IntoChat.OS.Host.Http.Surface;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Modules.Identity.Secrets;

namespace IntoChat.OS.Kernel.Platform;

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
                var home = configuration[IntoChat.OS.Host.Configuration.IntoChatOSNames.HomeKey];
                if (!string.IsNullOrWhiteSpace(home)) { options.Directory = Path.Combine(home, "state"); }
            });
        services.AddSiloDiagnostics();
        services.TryAddSingleton<IMasterKeyCustody>(provider => new ConfiguredMasterKeyCustody(
            Encoding.UTF8.GetBytes(provider.GetRequiredService<IOptions<MasterKeyOptions>>().Value.MasterKey)));
        services.TryAddSingleton<IntoChat.OS.Kernel.Platform.BrainTelemetry.BrainActivityHub>();
        services.Replace(ServiceDescriptor.Singleton<IntoChat.OS.Kernel.IBrainActivityTap>(
            static sp => sp.GetRequiredService<IntoChat.OS.Kernel.Platform.BrainTelemetry.BrainActivityHub>()));
        services.TryAddSingleton<IntoChat.OS.Kernel.Platform.BrainTelemetry.WholeBrainGraphService>();
        services.TryAddSingleton<IntoChat.OS.Invocation.IInvocationSink>(static sp => IntoChat.OS.Kernel.Composition.Kernel.KernelInvocationSink.For(sp, string.Empty));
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
