using IntoChat.OS.Host.Brains;
using IntoChat.OS.Host.Http;
using IntoChat.OS.Host.Orleans;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.OS.Host.Client;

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
