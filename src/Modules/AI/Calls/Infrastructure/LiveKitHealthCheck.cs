using System.Net;
using System.Net.Http.Headers;
using System.Text;
using DigitalBrain.Capabilities.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI.Calls.Infrastructure;

/// <summary>
/// Health probe verifying that configured LiveKit server credentials (<c>LiveKit:ApiKey</c> + <c>LiveKit:ApiSecret</c>)
/// actually authenticate against <c>LiveKit:InternalUrl</c> / <c>LiveKit:ServerUrl</c> via Twirp
/// <c>RoomService/ListRooms</c>, catching project/key mismatches or invalid tokens on <c>/health</c> instead of mid-call.
/// </summary>
internal sealed partial class LiveKitHealthCheck(
    IConfiguration configuration,
    IEgress egress,
    TimeProvider clock,
    ILogger<LiveKitHealthCheck>? logger = null) : IHealthCheck
{
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<LiveKitHealthCheck>.Instance;
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var rawServerUrl = configuration[$"{LiveKitOptions.SectionName}:ServerUrl"];
        var rawInternalUrl = configuration[$"{LiveKitOptions.SectionName}:InternalUrl"];
        var topology = configuration[IntoChat.OS.Host.Configuration.IntoChatOSNames.TopologyKey];
        if (string.IsNullOrWhiteSpace(rawServerUrl) && string.IsNullOrWhiteSpace(rawInternalUrl))
        {
            return string.Equals(topology, IntoChat.OS.Host.Configuration.IntoChatOSNames.TopologyCloud, StringComparison.OrdinalIgnoreCase)
                ? HealthCheckResult.Degraded("LiveKit is not configured on cloud topology.")
                : HealthCheckResult.Healthy("LiveKit is not configured; direct local 1:1 UDS/WebSocket voice transport is active.");
        }

        // In bare-metal Sovereign topology, ignore loopback dev container defaults (ws://localhost:7880 + devkey)
        // when no real remote SFU is configured so /health stays 100% green offline.
        if (IntoChat.OS.Host.Configuration.IntoChatOSNames.IsSovereignTopology(topology)
            && string.IsNullOrWhiteSpace(rawInternalUrl)
            && Uri.TryCreate(rawServerUrl?.Trim(), UriKind.Absolute, out var sovereignCandidate)
            && sovereignCandidate.IsLoopback
            && string.Equals(
                configuration[$"{LiveKitOptions.SectionName}:ApiKey"] ?? LiveKitOptions.DefaultDevKey,
                LiveKitOptions.DefaultDevKey,
                StringComparison.Ordinal))
        {
            return HealthCheckResult.Healthy("Sovereign OS uses containerless direct UDS audio transport for 1:1 Ino voice.");
        }

        var options = new LiveKitOptions();
        configuration.GetSection(LiveKitOptions.SectionName).Bind(options);
        try
        {
            options.EnsureSecureCredentials();
        }
        catch (InvalidOperationException ex)
        {
            return HealthCheckResult.Degraded(ex.Message);
        }

        // Skip network Twirp probe when using the default unconfigured loopback dev fallback without an explicit section.
        if (string.IsNullOrWhiteSpace(rawServerUrl)
            && string.IsNullOrWhiteSpace(rawInternalUrl)
            && string.Equals(options.ApiKey, LiveKitOptions.DefaultDevKey, StringComparison.Ordinal))
        {
            return HealthCheckResult.Healthy("LiveKit is not configured.");
        }

        var targetBase = string.IsNullOrWhiteSpace(options.InternalUrl) ? options.ServerUrl : options.InternalUrl;
        var httpBase = targetBase
            .Replace("wss://", "https://", StringComparison.OrdinalIgnoreCase)
            .Replace("ws://", "http://", StringComparison.OrdinalIgnoreCase)
            .TrimEnd('/');

        var now = clock.GetUtcNow();
        var adminJwt = LiveKitMediaRoomAdapter.CreateLiveKitAdminJwt(
            options.ApiKey,
            options.ApiSecret,
            roomName: string.Empty,
            nbf: now.AddSeconds(-30).ToUnixTimeSeconds(),
            exp: now.AddMinutes(2).ToUnixTimeSeconds(),
            roomList: true);

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{httpBase}/twirp/livekit.RoomService/ListRooms")
            {
                Content = new StringContent("{\"names\":[\"__intochat_healthcheck__\"]}", Encoding.UTF8, "application/json"),
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminJwt);

            using var client = egress.Client(LiveKitMediaRoomAdapter.HttpClientName);
            using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                var keyPrefix = options.ApiKey.Length <= 6 ? options.ApiKey : options.ApiKey[..6] + "…";
                return HealthCheckResult.Unhealthy(
                    $"LiveKit server '{httpBase}' rejected token ({(int)response.StatusCode}). Verify LiveKit:ServerUrl matches LiveKit:ApiKey ('{keyPrefix}') and LiveKit:ApiSecret.");
            }

            return response.IsSuccessStatusCode
                ? HealthCheckResult.Healthy($"LiveKit '{httpBase}' authenticated.")
                : HealthCheckResult.Degraded($"LiveKit '{httpBase}' returned HTTP {(int)response.StatusCode}.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogHealthCheckUnreachable(_logger, ex, httpBase);
            return HealthCheckResult.Degraded($"LiveKit '{httpBase}' unreachable: {ex.Message}");
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "LiveKit '{HttpBase}' health check unreachable")]
    private static partial void LogHealthCheckUnreachable(ILogger logger, Exception error, string httpBase);
}
