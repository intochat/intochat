using DigitalBrain.Capabilities.Http;
using DigitalBrain.Modules;
using DigitalBrain.Modules.Configuration;
using IntoChat.OS.Host.ServiceDefaults;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.OS.Modules.Microsoft.Playwright;

[Module(ManifestName)]
public sealed class PlaywrightModule : Module
{
    internal const string ManifestName = "playwright";

    public static ModuleManifest Manifest { get; } = new(
        Provides: [],
        Requires: [],
        Needs: [],
        Settings: [Setting.Of<PlaywrightModuleOptions>(ModuleConfiguration.ModuleOptionsSection(ManifestName))],
        Secrets: []);

    public static System.Reflection.Assembly? Contracts => typeof(IPlaywright).Assembly;

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddOsEgressHost(configuration);
        services.AddEgressClient(PlaywrightSessionProvider.HttpClientName, EgressPolicy.Public)
            .ConfigureHttpClient(static client => client.Timeout = TimeSpan.FromSeconds(20));
        services.AddPlaywright();
    }
}

internal static class PlaywrightHosting
{
    public static IServiceCollection AddPlaywright(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton<IBrowserSessionProvider, PlaywrightSessionProvider>();
        return services;
    }
}
