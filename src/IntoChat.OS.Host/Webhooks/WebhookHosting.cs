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
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Host.Webhooks;

public static class WebhookHosting
{
    // Every module that owns a webhook connector calls this; it registers the hooks route's pieces once. A local kernel runs a
    // cloudflared tunnel in front of the isolated hooks listener when a connection demands one (IntoChatOS:Webhooks:Tunnel);
    // a hosted kernel serves the route on its edge when ServeOnEdge is set.
    public static IServiceCollection AddOsWebhooks(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (services.Any(static d => d.ServiceType == typeof(PublicIngress))) { return services; }

        services.AddOptions<WebhookOptions>().Bind(configuration.GetSection(WebhookOptions.Section));
        var options = configuration.GetSection(WebhookOptions.Section).Get<WebhookOptions>() ?? new WebhookOptions();
        // A tunnel can run only where the topology is set to a local one (a desktop or a dev run sets it; a bare test host does
        // not), and only once the owner turns it on (TunnelSwitch) or configuration does.
        var local = !string.IsNullOrWhiteSpace(configuration[BindPolicy.TopologyKey]) && BindPolicy.IsLocal(configuration);
        var mode = CloudflaredTunnel.ModeOf(options, local);
        var managed = CloudflaredTunnel.ManagedSwitch(options);
        if (CloudflaredTunnel.UnknownSetting(options) is { } unknown)
        {
            // Logged once the host's logging exists; the default applies meanwhile, so an old setting never stops the kernel.
            services.AddHostedService(sp => new UnknownTunnelSettingWarning(unknown, sp.GetRequiredService<ILogger<UnknownTunnelSettingWarning>>()));
        }
        // A quick tunnel's URL is learned when it starts; otherwise the configured base URL is the ingress.
        services.AddSingleton(new PublicIngress(mode == TunnelMode.Quick ? null : PublicIngress.Parse(options.PublicBaseUrl)));
        services.AddSingleton<IPublicIngress>(static sp => sp.GetRequiredService<PublicIngress>());
        services.AddSingleton<HooksListener>();
        if (mode != TunnelMode.Off)
        {
            var directory = string.IsNullOrWhiteSpace(options.CloudflaredDirectory)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IntoChat", "cloudflared")
                : options.CloudflaredDirectory;
            services.AddSingleton(new TunnelSwitch(managed, Path.Combine(directory, "tunnel.json")));
            // The release download and the hosts GitHub redirects it to, nothing else (IEgress).
            services.AddOsEgressHost(configuration);
            services.AddEgressClient(CloudflaredBinary.HttpClientName, EgressPolicy.FixedHosts(CloudflaredBinary.DownloadHosts))
                .ConfigureHttpClient(static client => client.Timeout = TimeSpan.FromMinutes(5));
            services.AddSingleton(sp => new CloudflaredBinary(sp.GetRequiredService<IEgress>(), directory));
            services.AddHostedService<CloudflaredTunnel>();
        }
        else if (options.ListenPort > 0)
        {
            // A tunnel run elsewhere (an AppHost resource) points at this fixed port.
            services.AddHostedService<HooksListenerStart>();
        }

        if (options.ServeOnEdge)
        {
            services.TryAddEnumerable(ServiceDescriptor.Singleton<IHttpSurface, EdgeHooksSurface>());
        }

        return services;
    }
}

// Warns once at start about an IntoChatOS:Webhooks:Tunnel value this kernel does not know (such as the retired "auto").
internal sealed class UnknownTunnelSettingWarning(string value, ILogger<UnknownTunnelSettingWarning> logger) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        logger.LogWarning("{Section}:Tunnel is '{Value}', which is not on, named, quick or off; the default applies (the tunnel switch decides).",
            WebhookOptions.Section, value);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

// Starts the hooks listener with the host when something outside this process tunnels to its fixed port.
internal sealed class HooksListenerStart(HooksListener listener) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken) => listener.EnsureStartedAsync(cancellationToken);

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

// /hooks/* on a hosted kernel's edge, ahead of everything else: the same handler as the hooks listener.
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
