using System.Net.Http.Headers;
using System.Text;
using IntoChat.Capabilities.Http;
using IntoChat.Modules.AI.Calls.Application;
using IntoChat.Modules.AI.Calls.Domain;
using IntoChat.Modules.AI.Media;
using Microsoft.Extensions.Configuration;

namespace IntoChat.Modules.AI.Calls.Infrastructure;

internal sealed record CloudRtcTokenWireRequest(string RoomName, string? ParticipantName, int? TtlSeconds = null);

internal sealed record CloudRtcTokenWireResponse(
    string Token,
    string ServerUrl,
    string RoomName,
    string ParticipantIdentity,
    DateTimeOffset ExpiresAtUtc,
    bool SoftWarningReached);

internal sealed class CloudRtcCallTransport(IConfiguration configuration, IEgress egress) : ICallTransport
{
    internal const string HttpClientName = "ai.calls.cloud-rtc";

    public CallTransportKind Kind => CallTransportKind.CloudRtc;

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(configuration["IntoChatOS:Cloud:BaseUrl"])
        && !string.IsNullOrWhiteSpace(configuration["IntoChatOS:Cloud:EntitlementToken"]);

    public async Task<RoomJoinToken> ConnectAsync(CallId roomId, Participant participant, CancellationToken ct)
    {
        var baseUrl = configuration["IntoChatOS:Cloud:BaseUrl"]?.TrimEnd('/')
            ?? throw new InvalidOperationException("IntoChat Cloud base URL is not configured.");
        var bearer = configuration["IntoChatOS:Cloud:EntitlementToken"]?.Trim()
            ?? throw new InvalidOperationException("IntoChat Cloud entitlement token is not configured.");

        var payload = JsonSerializer.Serialize(
            new CloudRtcTokenWireRequest(roomId.Value, participant.DisplayName),
            PluginsMediaJsonContext.Default.CloudRtcTokenWireRequest);

        using var request = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/compute/v1/rtc/token")
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);

        using var response = await egress.Client(HttpClientName).SendAsync(request, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        var wire = await JsonSerializer.DeserializeAsync(
            stream, PluginsMediaJsonContext.Default.CloudRtcTokenWireResponse, ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException("IntoChat Cloud returned an empty RTC token response.");

        return new RoomJoinToken(wire.ServerUrl, wire.Token, wire.RoomName, wire.ParticipantIdentity);
    }

    public Task<AgentDispatchResult> DispatchAgentAsync(CallId roomId, string brainId, string conversationId, CancellationToken ct)
        => Task.FromResult(new AgentDispatchResult(Dispatched: true));
}
