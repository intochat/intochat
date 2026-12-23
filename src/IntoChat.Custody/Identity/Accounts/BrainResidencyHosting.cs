using IntoChat.Brains;
using IntoChat.Capabilities.Identity;
using IntoChat.Host.Boot;
using IntoChat.Host.Configuration;
using IntoChat.Host.Http;
using IntoChat.Host.Http.Surface;
using IntoChat.Modules.Identity.Authority;
using IntoChat.Modules.Identity.Edge;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace IntoChat.Modules.Identity.Accounts;

public static class BrainResidencyHosting
{
    public static IServiceCollection AddBrainResidency(this IServiceCollection services)
    {
        services.AddOptions<EphemeralBrainOptions>()
            .BindConfiguration(EphemeralBrainOptions.SectionName);
        services.ConfigureOptions<SovereignEphemeralTrialPolicy>();

        services.TryAddSingleton(provider => new EphemeralBrainRegistry(
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<IOptions<EphemeralBrainOptions>>(),
            () => provider.GetService<IBrainResidencyStorage>(),
            provider.GetService<AuthorityMirror>()));
        services.TryAddSingleton<IBrainResidencyRegistry>(provider => provider.GetRequiredService<EphemeralBrainRegistry>());
        services.TryAddSingleton<IBrainCapabilityPolicy, DefaultBrainCapabilityPolicy>();
        services.TryAddSingleton(provider =>
        {
            var limit = Math.Max(1, provider.GetRequiredService<IOptions<EphemeralBrainOptions>>().Value.MintPerMinutePerIpPrefix);
            return new Day0EphemeralBootstrap.MintThrottle(
                new SlidingWindowThrottle(limit, TimeSpan.FromMinutes(1), provider.GetRequiredService<TimeProvider>()));
        });
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, EphemeralBrainSweeper>());
        return services;
    }

    private sealed class SovereignEphemeralTrialPolicy(IConfiguration config)
        : IPostConfigureOptions<EphemeralBrainOptions>
    {
        public void PostConfigure(string? name, EphemeralBrainOptions options)
        {
            if (IntoChatOSNames.IsSovereignTopology(config[IntoChatOSNames.TopologyKey])
                && SovereignBootModes.TryParse(config[IntoChatOSNames.BootModeKey], out var mode)
                && mode == SovereignBootMode.Ephemeral)
            {
                options.MaxTrialTurns = int.MaxValue;
            }
        }
    }
}
