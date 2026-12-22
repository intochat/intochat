using IntoChat.OS.Capabilities.Http;
using IntoChat.OS.Host.ServiceDefaults;
using IntoChat.OS.Modules.Configuration;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.OS.Modules.Microsoft.Playwright;

public static class PlaywrightHosting
{
    public const string ManifestName = "playwright";

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddOsEgressHost(configuration);
        services.AddEgressClient(PlaywrightSessionProvider.HttpClientName, EgressPolicy.Public)
            .ConfigureHttpClient(static client => client.Timeout = TimeSpan.FromSeconds(20));
        services.AddPlaywright();
    }

    public static IServiceCollection AddPlaywright(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton<IBrowserSessionProvider, PlaywrightSessionProvider>();
        return services;
    }
}
