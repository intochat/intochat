using System.Buffers.Text;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DigitalBrain.Capabilities.Http;
using IntoChat.OS.Host.Conversations;
using IntoChat.OS.Modules.AI.Calls.Application;
using IntoChat.OS.Modules.AI.Calls.Domain;
using IntoChat.OS.Modules.AI.Media;
using IntoChat.OS.Modules.AI.Voice;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Calls.Infrastructure;

internal sealed partial class LiveKitMediaRoomAdapter(
    IConfiguration configuration,
    IEgress egress,
    TimeProvider clock,
    ILogger<LiveKitMediaRoomAdapter> logger,
    ConversationDefaults? defaults = null) : IMediaRoomPort
{
    internal const string HttpClientName = "ai.calls.livekit";

    public bool IsConfigured => !string.IsNullOrWhiteSpace(configuration[$"{LiveKitOptions.SectionName}:ServerUrl"]);

    private LiveKitOptions ReadOptions()
    {
        var options = new LiveKitOptions();
        configuration.GetSection(LiveKitOptions.SectionName).Bind(options);
        options.EnsureSecureCredentials();
        return options;
    }

    public Task<RoomJoinToken> IssueJoinTokenAsync(CallId roomId, Participant participant, CancellationToken ct)
    {
        var options = ReadOptions();
        var now = clock.GetUtcNow();
        var jwt = CreateLiveKitJwt(
            options.ApiKey.Trim(),
            options.ApiSecret.Trim(),
            roomId.Value,
            participant.Id.Value,
            participant.DisplayName,
            now.AddSeconds(-30).ToUnixTimeSeconds(),
            now.Add(options.TokenTtl).ToUnixTimeSeconds(),
            participant.Kind == ParticipantKind.Agent ? CallParticipantRole.Assistant : CallParticipantRole.Human);

        return Task.FromResult(new RoomJoinToken(options.ServerUrl, jwt, roomId.Value, participant.Id.Value));
    }

    public Task<AgentDispatchResult> DispatchAgentAsync(CallId roomId, string brainId, string conversationId, CancellationToken ct)
        => DispatchAgentAsync(roomId, brainId, conversationId, options: null, ct);

    public async Task<AgentDispatchResult> DispatchAgentAsync(
        CallId roomId, string brainId, string conversationId, CallAgentDispatchOptions? options, CancellationToken ct)
    {
        var liveKit = ReadOptions();
        var dispatchBase = string.IsNullOrWhiteSpace(liveKit.InternalUrl) ? liveKit.ServerUrl : liveKit.InternalUrl;
        var httpBase = dispatchBase
            .Replace("wss://", "https://", StringComparison.OrdinalIgnoreCase)
            .Replace("ws://", "http://", StringComparison.OrdinalIgnoreCase)
            .TrimEnd('/');

        var now = clock.GetUtcNow();
        var adminJwt = CreateLiveKitAdminJwt(
            liveKit.ApiKey, liveKit.ApiSecret, roomId.Value,
            now.AddSeconds(-5).ToUnixTimeSeconds(), now.AddMinutes(5).ToUnixTimeSeconds());

        using var request = BuildDispatchRequest(httpBase, adminJwt, roomId, brainId, conversationId, options);
        return await SendDispatchAsync(request, roomId, ct).ConfigureAwait(false);
    }

    private HttpRequestMessage BuildDispatchRequest(
        string httpBase, string adminJwt, CallId roomId, string brainId, string conversationId, CallAgentDispatchOptions? options)
    {
        var rawVoice = string.IsNullOrWhiteSpace(options?.Voice) ? configuration["OpenAI:RealtimeVoice"] : options.Voice;
        var voiceAgentName = configuration["LiveKit:VoiceAgentName"];
        if (string.IsNullOrWhiteSpace(voiceAgentName))
        {
            voiceAgentName = $"{(defaults ?? ConversationDefaults.Generic).DefaultAgentId}-voice";
        }

        var metadata = JsonSerializer.Serialize(
            new LiveKitDispatchMetadataWire(
                brainId, conversationId, roomId.Value, true, options?.VideoEnabled ?? false,
                string.IsNullOrWhiteSpace(options?.ModelId) ? null : options.ModelId.Trim(),
                configuration["OpenAI:RealtimeModel"],
                VoiceSettings.ResolveOpenAiRealtimeVoice(rawVoice)),
            PluginsMediaJsonContext.Default.LiveKitDispatchMetadataWire);

        var body = JsonSerializer.Serialize(
            new LiveKitDispatchWireRequest(voiceAgentName, roomId.Value, metadata),
            PluginsMediaJsonContext.Default.LiveKitDispatchWireRequest);

        var request = new HttpRequestMessage(HttpMethod.Post, $"{httpBase}/twirp/livekit.AgentDispatchService/CreateDispatch")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminJwt);
        return request;
    }

    private async Task<AgentDispatchResult> SendDispatchAsync(HttpRequestMessage request, CallId roomId, CancellationToken ct)
    {
        try
        {
            using var client = egress.Client(HttpClientName);
            using var response = await client.SendAsync(request, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                var error = $"LiveKit agent dispatch returned {(int)response.StatusCode}: {body}".Trim();
                LogDispatchStatus(logger, (int)response.StatusCode, roomId.Value);
                return new AgentDispatchResult(Dispatched: false, Error: error);
            }

            return new AgentDispatchResult(Dispatched: true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogDispatchFailed(logger, ex, roomId.Value);
            return new AgentDispatchResult(Dispatched: false, Error: ex.Message);
        }
    }

    internal static string CreateLiveKitAdminJwt(string apiKey, string apiSecret, string roomName, long nbf, long exp, bool roomList = false)
    {
        var payloadJson = JsonSerializer.Serialize(
            new LiveKitAdminJwtWire(apiKey.Trim(), nbf, exp, new LiveKitAdminVideoGrantWire(true, true, roomList ? true : null, roomName)),
            PluginsMediaJsonContext.Default.LiveKitAdminJwtWire);
        return SignJwt(apiSecret.Trim(), payloadJson);
    }

    internal static string CreateLiveKitJwt(
        string apiKey, string apiSecret, string roomName, string identity, string displayName,
        long nbf, long exp, CallParticipantRole role = CallParticipantRole.Human)
    {
        var video = role == CallParticipantRole.Human
            ? new LiveKitParticipantVideoGrantWire(true, roomName, true, true, true)
            : new LiveKitParticipantVideoGrantWire(true, roomName, true, true, true, true, "agent");
        var attributes = role == CallParticipantRole.Human
            ? null
            : new Dictionary<string, string>(StringComparer.Ordinal) { [CallParticipantRoleAttributes.Attribute] = role.Wire() };
        var payloadJson = JsonSerializer.Serialize(
            new LiveKitParticipantJwtWire(apiKey.Trim(), identity, displayName, nbf, exp, attributes, video),
            PluginsMediaJsonContext.Default.LiveKitParticipantJwtWire);
        return SignJwt(apiSecret.Trim(), payloadJson);
    }

    private static string SignJwt(string secret, string payloadJson)
    {
        const string headerJson = """{"alg":"HS256","typ":"JWT"}""";
        var signingInput = $"{Base64Url.EncodeToString(Encoding.UTF8.GetBytes(headerJson))}.{Base64Url.EncodeToString(Encoding.UTF8.GetBytes(payloadJson))}";
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        var signature = hmac.ComputeHash(Encoding.UTF8.GetBytes(signingInput));
        return $"{signingInput}.{Base64Url.EncodeToString(signature)}";
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "LiveKit agent dispatch returned {StatusCode} for room {RoomId}.")]
    private static partial void LogDispatchStatus(ILogger logger, int statusCode, string roomId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "LiveKit agent dispatch failed for room {RoomId}.")]
    private static partial void LogDispatchFailed(ILogger logger, Exception error, string roomId);
}
