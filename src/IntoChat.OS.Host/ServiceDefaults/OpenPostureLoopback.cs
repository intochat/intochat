using System.Net;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Host.ServiceDefaults;

public static class OpenPostureLoopback
{
    public const string PostureKey = "IntoChatOS:Auth:Posture";
    public const string AllowOpenOnNetworkKey = "IntoChatOS:Auth:AllowOpenOnNetwork";

    private static readonly string[] UrlKeys = ["urls", "ASPNETCORE_URLS", "DOTNET_URLS"];
    private static readonly string[] PortKeys =
        ["ASPNETCORE_HTTP_PORTS", "ASPNETCORE_HTTPS_PORTS", "DOTNET_HTTP_PORTS", "DOTNET_HTTPS_PORTS", "HTTP_PORTS", "HTTPS_PORTS"];

    public static bool Applies(IConfiguration configuration)
        => BindPolicy.IsLocal(configuration)
            && string.Equals(configuration[PostureKey], "Open", StringComparison.OrdinalIgnoreCase)
            && !configuration.GetValue(AllowOpenOnNetworkKey, false);

    public static void Validate(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (!Applies(configuration)) { return; }
        var offenders = NonLoopbackConfigured(configuration).ToList();
        if (BindPolicy.From(configuration).HasNonLoopback) { offenders.Add($"{BindPolicy.BindKey} beyond loopback"); }
        if (offenders.Count == 0) { return; }
        throw new InvalidOperationException(
            $"Open posture serves every anonymous caller as the owner, so on {BindPolicy.TopologyKey} local it may listen on loopback only. Not loopback: "
            + string.Join(", ", offenders) + $". Bind 127.0.0.1/localhost (remove {BindPolicy.BindKey}), or set {AllowOpenOnNetworkKey}=true to accept network exposure.");
    }

    public static IReadOnlyList<string> NonLoopbackConfigured(IConfiguration configuration)
    {
        var found = new List<string>();
        foreach (var key in UrlKeys)
        {
            foreach (var url in Split(configuration[key]))
            { if (!IsLoopbackUrl(url)) { found.Add(url); } }
        }
        foreach (var endpoint in configuration.GetSection("Kestrel:Endpoints").GetChildren())
        {
            if (endpoint["Url"] is { Length: > 0 } url && !IsLoopbackUrl(url)) { found.Add(url); }
        }
        foreach (var key in PortKeys)
        {
            if (configuration[key] is { Length: > 0 } ports) { found.Add($"{key}={ports} (all interfaces)"); }
        }
        return [.. found.Distinct(StringComparer.Ordinal)];
    }

    public static bool IsLoopbackUrl(string url)
    {
        var rest = url.Trim();
        var scheme = rest.IndexOf("://", StringComparison.Ordinal);
        if (scheme >= 0) { rest = rest[(scheme + 3)..]; }
        var slash = rest.IndexOf('/');
        if (slash >= 0) { rest = rest[..slash]; }
        string host;
        if (rest.StartsWith('[')) { var close = rest.IndexOf(']'); host = close > 0 ? rest[1..close] : rest; }
        else { var colon = rest.LastIndexOf(':'); host = colon >= 0 ? rest[..colon] : rest; }
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase)) { return true; }
        return IPAddress.TryParse(host, out var address) && IPAddress.IsLoopback(address);
    }

    public static bool IsDedicatedMtlsMeshUrl(string url, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (!configuration.GetValue("IntoChatOS:Modules:mesh:Options:Enabled", false)) { return false; }
        var meshPort = configuration.GetValue("IntoChatOS:Modules:mesh:Options:MeshPort", 7443);
        return meshPort > 0
            && Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)
            && string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            && uri.Port == meshPort;
    }

    public static IServiceCollection AddOpenPostureBackstop(this IServiceCollection services)
    {
        services.TryAddSingleton<OpenPostureExit>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, Backstop>());
        return services;
    }

    private static IEnumerable<string> Split(string? urls)
        => (urls ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public class OpenPostureExit
    {
        public virtual void Fail() => Environment.ExitCode = 1;
    }

    private sealed class Backstop(IServiceProvider services, IConfiguration configuration, IHostApplicationLifetime lifetime, ILogger<Backstop> logger, OpenPostureExit exit)
        : IHostedLifecycleService
    {
        public Task StartingAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StartedAsync(CancellationToken cancellationToken)
        {
            if (!BindPolicy.IsLocal(configuration) || !string.Equals(configuration[PostureKey], "Open", StringComparison.OrdinalIgnoreCase)) { return Task.CompletedTask; }
            var addresses = services.GetService<IServer>()?.Features.Get<IServerAddressesFeature>()?.Addresses.ToArray();
            if (addresses is null) { return Task.CompletedTask; }
            if (addresses.Length == 0)
            {
                _ = lifetime.ApplicationStarted.Register(() => Inspect(services.GetService<IServer>()?.Features.Get<IServerAddressesFeature>()?.Addresses.ToArray() ?? []));
                return Task.CompletedTask;
            }
            Inspect(addresses);
            return Task.CompletedTask;
        }

        private void Inspect(string[] addresses)
        {
            var exposed = addresses.Where(address => !IsLoopbackUrl(address) && !IsDedicatedMtlsMeshUrl(address, configuration)).ToArray();
            if (exposed.Length > 0 && !configuration.GetValue(AllowOpenOnNetworkKey, false))
            {
                logger.LogError("Open posture serves every anonymous caller as the owner and may listen on loopback only on a local topology; bound {Urls}. Bind loopback or set {Key}=true.",
                    string.Join(", ", exposed), AllowOpenOnNetworkKey);
                exit.Fail();
                lifetime.StopApplication();
                return;
            }
            logger.LogInformation("Open posture listening on {Urls}", string.Join(", ", addresses));
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
