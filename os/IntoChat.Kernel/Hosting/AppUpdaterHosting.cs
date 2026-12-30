using System.Reflection;
using System.Text;
using System.Text.Json;
using IntoChat.Capabilities.Identity;
using IntoChat.OS.Supervisor.Updates;
using IntoChat.Sdk.Connectors.Http;
using IntoChat.Updates;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Kernel.Hosting;

internal static class AppUpdaterHosting
{
    public static IServiceCollection AddAppUpdater(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton<IAppUpdater, LoopbackAppUpdaterClient>();
        return services;
    }

    public static IEndpointRouteBuilder MapAppUpdaterEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        var group = endpoints.MapGroup("/api/os/updates")
            .RequireAuthorization(IntoChatAuthSchemes.Policy);

        _ = group.MapGet("/status", static async (IAppUpdater updater, CancellationToken ct) =>
            Results.Json(await updater.GetStatusAsync(ct).ConfigureAwait(false), AppUpdateJsonContext.Default.AppUpdateStatus));

        _ = group.MapPost("/check", static async (IAppUpdater updater, CancellationToken ct) =>
            Results.Json(await updater.CheckForUpdatesAsync(ct).ConfigureAwait(false), AppUpdateJsonContext.Default.AppUpdateStatus));

        _ = group.MapPost("/apply", static async (ApplyUpdateRequest? req, IAppUpdater updater, CancellationToken ct) =>
            Results.Json(await updater.ApplyUpdateAsync(req?.Restart ?? true, ct).ConfigureAwait(false), AppUpdateJsonContext.Default.AppUpdateStatus));

        _ = group.MapPost("/auto-updates", static async (SetAutoUpdatesRequest? req, IAppUpdater updater, CancellationToken ct) =>
            Results.Json(await updater.SetAutoUpdatesAsync(req?.Enabled ?? true, ct).ConfigureAwait(false), AppUpdateJsonContext.Default.AppUpdateStatus));

        return endpoints;
    }
}

internal sealed class LoopbackAppUpdaterClient : IAppUpdater, IDisposable
{
    private readonly string? _baseUrl;
    private readonly string? _token;
    private readonly HttpClient? _http;
    private bool _autoUpdates = true;

    public LoopbackAppUpdaterClient()
    {
        var url = Environment.GetEnvironmentVariable(VelopackAppUpdater.UpdaterUrlEnvironmentVariable);
        var token = Environment.GetEnvironmentVariable(VelopackAppUpdater.UpdaterTokenEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(url) && !string.IsNullOrWhiteSpace(token))
        {
            _baseUrl = url.Trim().TrimEnd('/');
            _token = token.Trim();
            _http = Egress.OwnedClient(EgressPolicy.LoopbackAllowed, EgressHost.OwnMachine);
            _http.Timeout = TimeSpan.FromMinutes(10);
        }
    }

    public Task<AppUpdateStatus> GetStatusAsync(CancellationToken ct = default)
        => SendAsync(HttpMethod.Get, "/status", bodyJson: null, ct);

    public Task<AppUpdateStatus> CheckForUpdatesAsync(CancellationToken ct = default)
        => SendAsync(HttpMethod.Post, "/check", bodyJson: null, ct);

    public Task<AppUpdateStatus> ApplyUpdateAsync(bool restart = true, CancellationToken ct = default)
        => SendAsync(HttpMethod.Post, "/apply", JsonSerializer.Serialize(new ApplyUpdateRequest(restart), AppUpdateJsonContext.Default.ApplyUpdateRequest), ct);

    public Task<AppUpdateStatus> SetAutoUpdatesAsync(bool enabled, CancellationToken ct = default)
    {
        _autoUpdates = enabled;
        return SendAsync(HttpMethod.Post, "/auto-updates", JsonSerializer.Serialize(new SetAutoUpdatesRequest(enabled), AppUpdateJsonContext.Default.SetAutoUpdatesRequest), ct);
    }

    private async Task<AppUpdateStatus> SendAsync(HttpMethod method, string path, string? bodyJson, CancellationToken ct)
    {
        if (_http is null || _baseUrl is null || _token is null)
        {
            return new AppUpdateStatus(
                AppUpdatePhase.NotInstalled,
                ResolveAssemblyVersion(),
                AutoUpdatesEnabled: _autoUpdates);
        }

        try
        {
            using var req = new HttpRequestMessage(method, $"{_baseUrl}{path}");
            req.Headers.TryAddWithoutValidation(VelopackAppUpdater.UpdaterTokenHeaderName, _token);
            if (bodyJson is not null)
            {
                req.Content = new StringContent(bodyJson, Encoding.UTF8, "application/json");
            }

            using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();
            var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            return JsonSerializer.Deserialize(json, AppUpdateJsonContext.Default.AppUpdateStatus)
                ?? new AppUpdateStatus(AppUpdatePhase.Error, ResolveAssemblyVersion(), AutoUpdatesEnabled: _autoUpdates, Error: "Empty updater response.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new AppUpdateStatus(
                AppUpdatePhase.Error,
                ResolveAssemblyVersion(),
                AutoUpdatesEnabled: _autoUpdates,
                Error: ex.Message);
        }
    }

    private static string ResolveAssemblyVersion()
    {
        var info = typeof(LoopbackAppUpdaterClient).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(info))
        {
            var plus = info.IndexOf('+', StringComparison.Ordinal);
            return plus > 0 ? info[..plus] : info;
        }

        return typeof(LoopbackAppUpdaterClient).Assembly.GetName().Version?.ToString(3) ?? "0.0.0-dev";
    }

    public void Dispose() => _http?.Dispose();
}
