using CallTranscriptLine = IntoChat.Software.Calls.Contracts.CallTranscriptLine;
using IntoChat.Software.Calls.Contracts;
using IntoChat.Software.Calls.Infrastructure.Voice;
using System.Collections.Concurrent;
using IntoChat.Software.Calls.Application;
using IntoChat.Software.Calls.Domain;

namespace IntoChat.Software.Calls.Infrastructure;

public sealed class LiveKitOptions
{
    public const string SectionName = "LiveKit";
    public const string DefaultDevKey = "devkey";
    public const string DefaultDevSecret = "secret";

    public string ServerUrl { get; set; } = string.Empty;
    public string? InternalUrl { get; set; }
    public string ApiKey { get; set; } = DefaultDevKey;
    public string ApiSecret { get; set; } = DefaultDevSecret;
    public TimeSpan TokenTtl { get; set; } = TimeSpan.FromHours(1);

    public void EnsureSecureCredentials()
    {
        ServerUrl = ServerUrl?.Trim() ?? string.Empty;
        InternalUrl = string.IsNullOrWhiteSpace(InternalUrl) ? null : InternalUrl.Trim();
        ApiKey = ApiKey?.Trim() ?? string.Empty;
        ApiSecret = ApiSecret?.Trim() ?? string.Empty;

        if (Uri.TryCreate(ServerUrl, UriKind.Absolute, out var uri)
            && !uri.IsLoopback
            && !string.Equals(uri.Host, "livekit", StringComparison.OrdinalIgnoreCase)
            && (string.IsNullOrWhiteSpace(ApiKey)
                || string.IsNullOrWhiteSpace(ApiSecret)
                || string.Equals(ApiKey, DefaultDevKey, StringComparison.Ordinal)
                || string.Equals(ApiSecret, DefaultDevSecret, StringComparison.Ordinal)))
        {
            throw new InvalidOperationException(
                "Remote LiveKit servers cannot use empty or default 'devkey'/'secret' credentials. Configure LiveKit:ApiKey and a strong LiveKit:ApiSecret.");
        }
    }
}
