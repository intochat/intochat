using System.Net;
using System.Net.Http.Headers;
using System.Text;
using DigitalBrain.Capabilities.Http;
using IntoChat.OS.Host.Configuration;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Calls.Infrastructure;

internal sealed partial class LiveKitHealthCheck(
    IConfiguration configuration,
    IEgress egress,
    TimeProvider clock,
    ILogger<LiveKitHealthCheck>? logger = null) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var rawServerUrl = configuration[$"{LiveKitOptions.SectionName}:ServerUrl"];
        var rawInternalUrl = configuration[$"{LiveKitOptions.SectionName}:InternalUrl"];
        var topology = configuration[IntoChatOSNames.TopologyKey];

        if (string.IsNullOrWhiteSpace(rawServerUrl) && string.IsNullOrWhiteSpace(rawInternalUrl))
        {
            return string.Equals(topology, IntoChatOSNames.TopologyCloud, StringComparison.OrdinalIgnoreCase)
                ? HealthCheckResult.Degraded("LiveKit is not configured on cloud topology.")
                : HealthCheckResult.Healthy("LiveKit is not configured; direct local 1:1 UDS/WebSocket voice transport is active.");
        }

        if (IsSovereignDefaultLoopback(topology, rawServerUrl, rawInternalUrl))
        {
            return HealthCheckResult.Healthy("Sovereign OS uses containerless direct UDS audio transport for 1:1 Ino voice.");
        }

        var options = new LiveKitOptions();
        configuration.GetSection(LiveKitOptions.SectionName).Bind(options);
        try { options.EnsureSecureCredentials(); }
        catch (InvalidOperationException ex) { return HealthCheckResult.Degraded(ex.Message); }

        return await ProbeLiveKitAsync(options, cancellationToken).ConfigureAwait(false);
    }

    private bool IsSovereignDefaultLoopback(string? topology, string? rawServerUrl, string? rawInternalUrl)
        => IntoChatOSNames.IsSovereignTopology(topology)
            && string.IsNullOrWhiteSpace(rawInternalUrl)
            && Uri.TryCreate(rawServerUrl?.Trim(), UriKind.Absolute, out var candidate)
            && candidate.IsLoopback
            && string.Equals(
                configuration[$"{LiveKitOptions.SectionName}:ApiKey"] ?? LiveKitOptions.DefaultDevKey,
                LiveKitOptions.DefaultDevKey,
                StringComparison.Ordinal);

    private async Task<HealthCheckResult> ProbeLiveKitAsync(LiveKitOptions options, CancellationToken ct)
    {
        var targetBase = string.IsNullOrWhiteSpace(options.InternalUrl) ? options.ServerUrl : options.InternalUrl;
        var httpBase = targetBase
            .Replace("wss://", "https://", StringComparison.OrdinalIgnoreCase)
            .Replace("ws://", "http://", StringComparison.OrdinalIgnoreCase)
            .TrimEnd('/');

        var now = clock.GetUtcNow();
        var adminJwt = LiveKitMediaRoomAdapter.CreateLiveKitAdminJwt(
            options.ApiKey, options.ApiSecret, string.Empty,
            now.AddSeconds(-30).ToUnixTimeSeconds(), now.AddMinutes(2).ToUnixTimeSeconds(), roomList: true);

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{httpBase}/twirp/livekit.RoomService/ListRooms")
            {
                Content = new StringContent("{\"names\":[\"__intochat_healthcheck__\"]}", Encoding.UTF8, "application/json"),
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminJwt);

            using var client = egress.Client(LiveKitMediaRoomAdapter.HttpClientName);
            using var response = await client.SendAsync(request, ct).ConfigureAwait(false);
            return EvaluateProbeResponse(httpBase, options.ApiKey, response.StatusCode, response.IsSuccessStatusCode);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (logger is not null) { LogHealthCheckUnreachable(logger, ex, httpBase); }
            return HealthCheckResult.Degraded($"LiveKit '{httpBase}' unreachable: {ex.Message}");
        }
    }

    private static HealthCheckResult EvaluateProbeResponse(string httpBase, string apiKey, HttpStatusCode status, bool ok)
    {
        if (status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            var keyPrefix = apiKey.Length <= 6 ? apiKey : apiKey[..6] + "…";
            return HealthCheckResult.Unhealthy(
                $"LiveKit server '{httpBase}' rejected token ({(int)status}). Verify LiveKit:ServerUrl matches LiveKit:ApiKey ('{keyPrefix}') and LiveKit:ApiSecret.");
        }

        return ok
            ? HealthCheckResult.Healthy($"LiveKit '{httpBase}' authenticated.")
            : HealthCheckResult.Degraded($"LiveKit '{httpBase}' returned HTTP {(int)status}.");
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "LiveKit '{HttpBase}' health check unreachable")]
    private static partial void LogHealthCheckUnreachable(ILogger logger, Exception error, string httpBase);
}
