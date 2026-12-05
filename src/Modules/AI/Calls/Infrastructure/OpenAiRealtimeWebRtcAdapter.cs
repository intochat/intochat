using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using DigitalBrain.Capabilities.Http;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Voice;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Calls.Infrastructure;

internal sealed record RealtimeWebRtcSessionTicket(
    string ClientSecret,
    string Model,
    string Voice,
    string RealtimeUrl);

internal interface IRealtimeWebRtcTokenPort
{
    Task<RealtimeWebRtcSessionTicket> MintSessionAsync(string brainId, string? voice, string? instructions, CancellationToken ct);

    Task<(bool Ready, string? UnavailableReason)> CheckReadinessAsync(string brainId, CancellationToken ct)
        => DefaultCheckReadinessAsync(brainId, ct);

    private async Task<(bool Ready, string? UnavailableReason)> DefaultCheckReadinessAsync(string brainId, CancellationToken ct)
    {
        try
        {
            _ = await MintSessionAsync(brainId, voice: null, instructions: null, ct).ConfigureAwait(false);
            return (true, null);
        }
        catch (InvalidOperationException ex)
        {
            return (false, ex.Message);
        }
    }
}

/// <summary>
/// Mints a short-lived OpenAI Realtime WebRTC ephemeral token (`POST /v1/realtime/sessions`).
/// Flutter connects directly to OpenAI over WebRTC with hardware AEC — zero audio proxying through C#.
/// </summary>
internal sealed class OpenAiRealtimeWebRtcAdapter(
    IAiCredentials credentials,
    IConfiguration configuration,
    IEgress egress,
    ILogger<OpenAiRealtimeWebRtcAdapter>? logger = null) : IRealtimeWebRtcTokenPort
{
    internal const string HttpClientName = "ai.calls.openai-realtime";
    private const string DefaultModel = "gpt-realtime";
    private const string DefaultVoice = "alloy";
    private const string DefaultBaseUrl = "https://api.openai.com";

    public async Task<(bool Ready, string? UnavailableReason)> CheckReadinessAsync(string brainId, CancellationToken ct)
    {
        var apiKey = await ResolveApiKeyAsync(brainId, ct).ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(apiKey)
            ? (false, "OpenAI API key is not configured (set OpenAI:ApiKey or OPENAI_API_KEY).")
            : (true, null);
    }

    public async Task<RealtimeWebRtcSessionTicket> MintSessionAsync(string brainId, string? voice, string? instructions, CancellationToken ct)
    {
        var apiKey = await ResolveApiKeyAsync(brainId, ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new InvalidOperationException("OpenAI API key is not configured (set OpenAI:ApiKey or OPENAI_API_KEY).");
        }

        var model = configuration["OpenAI:RealtimeModel"] ?? DefaultModel;
        var chosenVoice = VoiceSettings.ResolveOpenAiRealtimeVoice(
            string.IsNullOrWhiteSpace(voice) ? configuration["OpenAI:RealtimeVoice"] : voice,
            DefaultVoice);
        var baseUrl = (configuration["OpenAI:BaseUrl"] ?? DefaultBaseUrl).TrimEnd('/');

        // OpenAI GA Realtime API: POST /v1/realtime/client_secrets
        var payload = new
        {
            session = new
            {
                type = "realtime",
                model,
                instructions = string.IsNullOrWhiteSpace(instructions)
                    ? "You are a helpful voice assistant in IntoChat.OS. Keep spoken answers clear, natural, and concise."
                    : instructions,
                audio = new
                {
                    output = new
                    {
                        voice = chosenVoice,
                    },
                },
                tools = new object[]
                {
                    new
                    {
                        type = "function",
                        name = "run_brain_turn",
                        description = "Run an IntoChat.OS brain turn to inspect memory, search the web, check files, or open/build apps.",
                        parameters = new
                        {
                            type = "object",
                            properties = new { request = new { type = "string", description = "The user's request." } },
                            required = new[] { "request" },
                        },
                    },
                },
            },
        };

        using var req = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/v1/realtime/client_secrets")
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json"),
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());

        using var client = egress.Client(HttpClientName);
        using var resp = await client.SendAsync(req, ct).ConfigureAwait(false);
        var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

        if (!resp.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"OpenAI realtime session mint failed ({(int)resp.StatusCode}): {body}");
        }

        using var doc = JsonDocument.Parse(body);
        string? secret = null;
        if (doc.RootElement.TryGetProperty("value", out var valueProp))
        {
            secret = valueProp.GetString();
        }
        else if (doc.RootElement.TryGetProperty("client_secret", out var csProp) &&
                 csProp.TryGetProperty("value", out var nestedValueProp))
        {
            secret = nestedValueProp.GetString();
        }

        if (string.IsNullOrWhiteSpace(secret))
        {
            throw new InvalidOperationException("OpenAI response did not include an ephemeral client secret value.");
        }

        return new RealtimeWebRtcSessionTicket(
            ClientSecret: secret,
            Model: model,
            Voice: chosenVoice,
            RealtimeUrl: $"{baseUrl}/v1/realtime/calls");
    }

    private async Task<string?> ResolveApiKeyAsync(string brainId, CancellationToken ct)
        => await credentials.BrainKey(brainId, AiProvider.OpenAI, ct).ConfigureAwait(false)
            ?? await TryMaterializeOpenAiKeyAsync(ct).ConfigureAwait(false)
            ?? configuration["OpenAI:ApiKey"]
            ?? configuration["OPENAI_API_KEY"]
            ?? Environment.GetEnvironmentVariable("OPENAI_API_KEY");

    private async Task<string?> TryMaterializeOpenAiKeyAsync(CancellationToken ct)
    {
        try
        {
            var material = await credentials.MaterializeAsync(AiIntegrations.IdOf(AiProvider.OpenAI), ct).ConfigureAwait(false);
            return material.Values.TryGetValue(AiIntegrations.ApiKeyField, out var key) && !string.IsNullOrWhiteSpace(key)
                ? key
                : null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogDebug(ex, "Could not materialize OpenAI integration key; falling back to configuration.");
            return null;
        }
    }
}
