using DigitalBrain.Capabilities.Http;
using DigitalBrain.Runtime.Http.Surface;
using DigitalBrain.Runtime.Http.Webhooks;
using IntoChat.OS.Host.ServiceDefaults;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Host.Webhooks;

public static class WebhookHosting
{
    public static IServiceCollection AddOsWebhooks(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (services.Any(static d => d.ServiceType == typeof(PublicIngress))) { return services; }

        services.AddOptions<WebhookOptions>().Bind(configuration.GetSection(WebhookOptions.Section));
        var options = configuration.GetSection(WebhookOptions.Section).Get<WebhookOptions>() ?? new WebhookOptions();
        var local = !string.IsNullOrWhiteSpace(configuration[BindPolicy.TopologyKey]) && BindPolicy.IsLocal(configuration);
        var mode = CloudflaredTunnel.ModeOf(options, local);
        RegisterCoreIngress(services, options, mode);
        if (mode != TunnelMode.Off)
        {
            RegisterTunnel(services, configuration, options, CloudflaredTunnel.ManagedSwitch(options));
        }
        else if (options.ListenPort > 0)
        {
            services.AddHostedService<HooksListenerStart>();
        }
        if (options.ServeOnEdge)
        {
            services.TryAddEnumerable(ServiceDescriptor.Singleton<IHttpSurface, EdgeHooksSurface>());
        }
        return services;
    }

    private static void RegisterCoreIngress(IServiceCollection services, WebhookOptions options, TunnelMode mode)
    {
        if (CloudflaredTunnel.UnknownSetting(options) is { } unknown)
        {
            services.AddHostedService(sp => new UnknownTunnelSettingWarning(unknown, sp.GetRequiredService<ILogger<UnknownTunnelSettingWarning>>()));
        }
        services.AddSingleton(new PublicIngress(mode == TunnelMode.Quick ? null : PublicIngress.Parse(options.PublicBaseUrl)));
        services.AddSingleton<IPublicIngress>(static sp => sp.GetRequiredService<PublicIngress>());
        services.AddSingleton<HooksListener>();
    }

    private static void RegisterTunnel(IServiceCollection services, IConfiguration configuration, WebhookOptions options, bool? managed)
    {
        var directory = string.IsNullOrWhiteSpace(options.CloudflaredDirectory)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IntoChat", "cloudflared")
            : options.CloudflaredDirectory;
        services.AddSingleton(new TunnelSwitch(managed, Path.Combine(directory, "tunnel.json")));
        services.AddOsEgressHost(configuration);
        services.AddEgressClient(CloudflaredBinary.HttpClientName, EgressPolicy.FixedHosts(CloudflaredBinary.DownloadHosts))
            .ConfigureHttpClient(static client => client.Timeout = TimeSpan.FromMinutes(5));
        services.AddSingleton(sp => new CloudflaredBinary(sp.GetRequiredService<IEgress>(), directory));
        services.AddHostedService<CloudflaredTunnel>();
    }
}

internal sealed partial class UnknownTunnelSettingWarning(string value, ILogger<UnknownTunnelSettingWarning> logger) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        WarnUnknownTunnelSetting(logger, WebhookOptions.Section, value);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Section}:Tunnel is '{Value}', which is not on, named, quick or off; the default applies.")]
    private static partial void WarnUnknownTunnelSetting(ILogger logger, string section, string value);
}

internal sealed class HooksListenerStart(HooksListener listener) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken) => listener.EnsureStartedAsync(cancellationToken);

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

internal sealed class EdgeHooksSurface(IServiceProvider services, ILogger<EdgeHooksSurface> logger) : IHttpSurface
{
    public void Map(IApplicationBuilder app)
        => app.Use(async (context, next) =>
        {
            if (!WebhookEndpoint.Matches(context.Request.Path))
            {
                await next(context).ConfigureAwait(false);
                return;
            }
            await WebhookEndpoint.HandleAsync(context, services.GetServices<IWebhookReceiver>(), logger).ConfigureAwait(false);
        });
}
