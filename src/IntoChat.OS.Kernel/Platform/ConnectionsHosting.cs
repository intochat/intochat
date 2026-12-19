using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Secrets;
using IntoChat.OS.Host.Kernel;
using IntoChat.OS.Modules.Identity.Hosting;

namespace IntoChat.OS.Kernel.Platform;

public static class ConnectionsHosting
{
    public static IServiceCollection AddIntoChatOSConnections(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddIdentityBrainMembership();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IModuleTypeSource, ConnectionTypeSource>());
        services.TryAddSingleton<ISecretRedactor, SecretRedactor>();
        services.TryAddSingleton<IConnectionBindings, NoConnectionBindings>();
        services.TryAddSingleton(NeuronTypeSearch.Create);
        services.TryAddSingleton<DigitalBrain.Runtime.Http.Surface.INeuronContractSearch>(sp => sp.GetRequiredService<NeuronTypeSearch>());
        return services;
    }

    public static ISiloBuilder AddIntoChatOSConnections(this ISiloBuilder silo)
    {
        ArgumentNullException.ThrowIfNull(silo);
        silo.Services.AddIntoChatOSConnections();
        return silo;
    }
}
