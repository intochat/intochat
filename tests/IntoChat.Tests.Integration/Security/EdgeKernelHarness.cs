using System.Globalization;
using System.Security.Cryptography;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Boot.Contracts;
using IntoChat.Sdk.Cloud.Boot;
using IntoChat.Capabilities.Identity;
using IntoChat.Host.Configuration;
using IntoChat.Host.Machine;
using IntoChat.Kernel;
using IntoChat.Sdk.Sandbox;
using IntoChat.Kernel.Mcp;
using IntoChat.Configuration;
using IntoChat.Identity.Accounts;
using IntoChat.Runtime;
using IntoChat.Runtime.Hosting;
using IntoChat.Sdk.Orleans.Serialization;
using IntoChat.Testing;
using IntoChat.Testing.Orleans;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Tests.Integration.Security;

internal sealed class EdgeKernelHarness : IAsyncDisposable
{
    private static readonly TimeSpan ReadyBudget = TimeSpan.FromSeconds(120);

    private readonly WebApplication _app;
    private readonly IDisposable _ports;
    private readonly string _homeDir;

    private EdgeKernelHarness(WebApplication app, HttpClient client, IDisposable ports, string homeDir, string scope, string presenceToken, int gatewayPort)
    {
        GatewayPort = gatewayPort;
        _app = app;
        Client = client;
        _ports = ports;
        _homeDir = homeDir;
        Scope = scope;
        PresenceToken = presenceToken;
    }

    public HttpClient Client { get; }
    public Uri BaseAddress => Client.BaseAddress!;
    public IServiceProvider Services => _app.Services;
    public string Scope { get; }
    public string PresenceToken { get; }
    public int GatewayPort { get; }

    public static async Task<EdgeKernelHarness> StartAsync(
        CancellationToken ct,
        Action<WebApplicationBuilder>? configure = null,
        bool openGateway = false,
        bool dashboard = false,
        IReadOnlyDictionary<string, string?>? settings = null)
    {
        var homeDir = Path.Combine(Path.GetTempPath(), "intochat-edge-it-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(homeDir, "run"));
        var rawPresence = RandomNumberGenerator.GetBytes(32);
        await File.WriteAllBytesAsync(Path.Combine(homeDir, "run", "presence"), rawPresence, ct);

        var ports = PortReservation.ReservePair();
        WebApplication? app = null;
        HttpClient? client = null;
        try
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                EnvironmentName = "Development",
                ApplicationName = typeof(RuntimeModules).Assembly.GetName().Name,
                ContentRootPath = Path.GetTempPath(),
            });
            builder.WebHost.UseSetting(WebHostDefaults.PreventHostingStartupKey, "true");
            builder.WebHost.UseUrls("http://127.0.0.1:0");

            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
            {
                [IntoChatOSNames.TopologyKey] = IntoChatOSNames.TopologyLocal,
                [IntoChatOSNames.HomeKey] = homeDir,
                [MachineHosting.IdFileKey] = Path.Combine(homeDir, "machine-id"),
                [IntoChatOSNames.ShellEnabledKey] = "false",
                [IntoChatOSNames.FrontEnabledKey] = "false",
                [AuthKeys.Posture] = "Open",
                [TopologyContext.SiloPortKey] = ports.SiloPort.ToString(CultureInfo.InvariantCulture),
            });
            if (openGateway)
            {
                builder.Configuration[TopologyContext.GatewayPortKey] = ports.GatewayPort.ToString(CultureInfo.InvariantCulture);
            }

            OsTopologyDefaults.ApplyTopologyDefaults(builder.Configuration);
            if (settings is not null)
            {
                builder.Configuration.AddInMemoryCollection(settings);
            }

            builder.AddIntoChatRuntime(
                RuntimeModules.LocalInProcess,
                new RuntimeHostOptions(EnableOrleansDashboard: dashboard),
                static s => s.AddRuntimeApps());
            builder.Services.AddIntoChatOSMcp(builder.Configuration);
            configure?.Invoke(builder);

            app = builder.Build();
            app.MapIntoChatRuntime();
            app.MapIntoChatOSMcp();
            await app.StartAsync(ct);

            var baseUrl = app.Urls.First();
            client = new HttpClient { BaseAddress = new Uri(baseUrl, UriKind.Absolute) };
            var scope = AccountSession.DefaultLogin;
            var proof = app.Services.GetRequiredService<IPresenceProof>();

            await AsyncWait.EventuallyAsync(
                async () =>
                {
                    try
                    {
                        using var res = await client.GetAsync("/ready", ct);
                        return res.IsSuccessStatusCode;
                    }
                    catch (HttpRequestException)
                    {
                        return false;
                    }
                },
                timeout: ReadyBudget,
                message: $"EdgeKernelHarness at '{baseUrl}' did not become ready within {ReadyBudget}.",
                ct: ct);

            return new EdgeKernelHarness(app, client, ports, homeDir, scope, proof.Token, ports.GatewayPort);
        }
        catch
        {
            client?.Dispose();
            if (app is not null)
            {
                try
                {
                    using var stopCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                    await app.StopAsync(stopCts.Token);
                }
                catch (Exception ex) when (ex is OperationCanceledException or TimeoutException or InvalidOperationException or ObjectDisposedException or IOException)
                {
                    _ = ex;
                }

                await app.DisposeAsync();
            }

            ports.Dispose();
            TempDirectory.DeleteIfPresent(homeDir);
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            Client.Dispose();
            try
            {
                await _app.StopAsync();
            }
            finally
            {
                await _app.DisposeAsync();
            }
        }
        finally
        {
            _ports.Dispose();
            TempDirectory.DeleteIfPresent(_homeDir);
        }
    }
}

public sealed class EdgeKernelFixture : IAsyncLifetime
{
    internal EdgeKernelHarness Host { get; private set; } = null!;

    public async ValueTask InitializeAsync()
        => Host = await EdgeKernelHarness.StartAsync(CancellationToken.None);

    public async ValueTask DisposeAsync()
    {
        if (Host is not null)
        {
            await Host.DisposeAsync();
        }
    }
}
