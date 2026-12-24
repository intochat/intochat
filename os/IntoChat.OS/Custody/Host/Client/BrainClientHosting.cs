using IntoChat.Host.Brains;
using IntoChat.Host.Http;
using IntoChat.Host.Orleans;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Host.Client;

public static class BrainClientHosting
{
    public static IServiceCollection AddIntoChatOSClient(this IServiceCollection services)
    {
        Configuration.IntoChatOSHostConventions.EnsureRegistered();
        services.TryAddSingleton<BrainClient>();
        services.TryAddSingleton<IIntoChatOSBrains>(provider => provider.GetRequiredService<BrainClient>());
        services.TryAddSingleton<IBrainRouteInitializer, OsBrainRouteInitializer>();
        services.AddNeuronProxies();
        return services;
    }
}
