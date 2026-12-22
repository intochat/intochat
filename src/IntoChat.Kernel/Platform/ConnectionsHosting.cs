using Microsoft.Extensions.DependencyInjection.Extensions;
using IntoChat.Capabilities.Connections;
using IntoChat.Capabilities.Secrets;
using IntoChat.Host.Kernel;
using IntoChat.Modules.Identity.Hosting;

namespace IntoChat.Kernel.Platform;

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
        services.TryAddSingleton<IntoChat.Host.Http.Surface.INeuronContractSearch>(sp => sp.GetRequiredService<NeuronTypeSearch>());
        return services;
    }

    public static ISiloBuilder AddIntoChatOSConnections(this ISiloBuilder silo)
    {
        ArgumentNullException.ThrowIfNull(silo);
        silo.Services.AddIntoChatOSConnections();
        return silo;
    }
}
