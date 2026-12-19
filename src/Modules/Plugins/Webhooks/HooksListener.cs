using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Host.Webhooks;

public sealed partial class HooksListener(IServiceProvider services, IOptions<WebhookOptions> options, ILogger<HooksListener> logger) : IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private WebApplication? _app;
    private int _port;

    public async Task<int> EnsureStartedAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_app is not null) { return _port; }
            var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ApplicationName = "IntoChat.OS.Hooks", Args = [] });
            builder.Configuration.Sources.Clear();
            builder.Logging.ClearProviders();
            builder.WebHost.UseKestrel(kestrel =>
            {
                kestrel.AddServerHeader = false;
                kestrel.Limits.MaxRequestBodySize = WebhookEndpoint.MaxBodyBytes;
                kestrel.Listen(IPAddress.Loopback, Math.Max(0, options.Value.ListenPort));
            });
            var app = builder.Build();
            var receivers = services.GetServices<IWebhookReceiver>().ToArray();
            app.Run(context => WebhookEndpoint.HandleAsync(context, receivers, logger));
            await app.StartAsync(cancellationToken).ConfigureAwait(false);
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()?.Addresses.FirstOrDefault();
            _port = address is not null && Uri.TryCreate(address, UriKind.Absolute, out var bound) ? bound.Port : options.Value.ListenPort;
            _app = app;
            LogListenerStarted(logger, _port);
            return _port;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_app is { } app)
        {
            _app = null;
            await app.StopAsync(CancellationToken.None).ConfigureAwait(false);
            await app.DisposeAsync().ConfigureAwait(false);
        }
        _gate.Dispose();
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Hooks listener on 127.0.0.1:{Port} serves /hooks/* only.")]
    private static partial void LogListenerStarted(ILogger logger, int port);
}
