using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.AI.Calls.Application;
using IntoChat.OS.Modules.AI.Calls.Domain;
using IntoChat.OS.Modules.AI.Calls.Infrastructure;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Voice;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Calls.Presentation;

internal static partial class CallsEndpoints
{
    private static bool TryResolveHostBrain(string? requestedHostBrain, BrainId callerBrain, out BrainId hostBrain)
    {
        if (string.IsNullOrWhiteSpace(requestedHostBrain))
        {
            hostBrain = callerBrain;
            return true;
        }

        var trimmed = requestedHostBrain.Trim();
        if (!BrainId.IsValid(trimmed))
        {
            hostBrain = default;
            return false;
        }

        hostBrain = new BrainId(trimmed);
        return true;
    }

    internal static bool TryResolveSharedCallTarget(
        string? requestedHostBrain,
        string rawConversationId,
        BrainId callerBrain,
        out BrainId hostBrain,
        out string canonicalConversationId)
    {
        var cleanConv = (rawConversationId ?? string.Empty).Trim();
        if (ThreadRef.TryParse(cleanConv, out var thread) && thread.Key.StartsWith(ThreadRef.KeyPrefix, StringComparison.Ordinal))
        {
            hostBrain = thread.Host;
            if (!string.IsNullOrWhiteSpace(requestedHostBrain)
                && !string.Equals(requestedHostBrain.Trim(), thread.Host.Value, StringComparison.Ordinal)
                && !TryResolveHostBrain(requestedHostBrain, callerBrain, out hostBrain))
            {
                canonicalConversationId = string.Empty;
                return false;
            }

            canonicalConversationId = thread.ShortKey;
            return true;
        }

        if (!TryResolveHostBrain(requestedHostBrain, callerBrain, out hostBrain))
        {
            canonicalConversationId = string.Empty;
            return false;
        }

        canonicalConversationId = ThreadRef.Local(hostBrain, cleanConv).ShortKey;
        return true;
    }

    internal static string NormalizeRoomId(string rawRoomId, string canonicalConversationId)
    {
        var trimmed = (rawRoomId ?? string.Empty).Trim();
        if (trimmed.StartsWith("call-", StringComparison.OrdinalIgnoreCase))
        {
            var body = trimmed["call-".Length..];
            if (ThreadRef.TryParse(body, out var parsed))
            {
                return $"call-{SanitizeRunSegment(parsed.ShortKey)}";
            }
        }
        return trimmed.Contains('/', StringComparison.Ordinal)
            ? $"call-{SanitizeRunSegment(canonicalConversationId)}"
            : trimmed;
    }

    private static async Task TryNotifyConversationCallActivityAsync(
        INeuronProxies brains,
        BrainId hostBrain,
        string canonicalConversationId,
        string roomId,
        bool active,
        bool videoEnabled,
        IServiceProvider services,
        ILogger logger,
        string? callHost = null)
    {
        try
        {
            var convKey = NormalizeConversationKey(canonicalConversationId, hostBrain.Value);
            var convNeuronId = new NeuronId(hostBrain, IntoChat.OS.Modules.Flutter.Conversations.IConversation.Type, convKey);
            IDisposable? hostScope = null;
            var callers = services.GetService<ICallerAmbient>();
            var edge = services.GetService<EdgeAuthority>();
            if (edge is not null)
            {
                if (callers?.Current is { } current && current.Brain != hostBrain)
                {
                    hostScope = edge.Enter(edge.Module(AIModule.ModuleName, hostBrain));
                }
                else if (callers?.Current is null)
                {
                    var identity = services.GetService<IIdentityClient>();
                    var stamp = await BrainOwners.ResolveOwnerStampAsync(identity, hostBrain).ConfigureAwait(false);
                    hostScope = edge.Enter(stamp is not null ? stamp.ToPersonCaller(edge) : edge.Module(AIModule.ModuleName, hostBrain));
                }
            }
            using (hostScope)
            {
                await brains.Get<IntoChat.OS.Modules.Flutter.Conversations.IConversation>(convNeuronId)
                    .NotifyCallActivity(roomId, active, videoEnabled, hostBrain: callHost)
                    .ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Optional shared call activity fanout skipped for room '{RoomId}'.", roomId);
        }
    }

    private static async Task<(string? ModelId, string? Voice)> TryReadBrainVoicePreferencesAsync(
        INeuronProxies brains,
        BrainId brainId,
        ILogger logger,
        CancellationToken ct)
    {
        _ = ct;
        try
        {
            var settings = await brains.Get<IUserSettings>(new NeuronId(brainId, "os.settings", "settings")).Read().ConfigureAwait(false);
            var model = settings.RoleOf(ModelRole.Chat)?.Value;
            var rawVoice = settings.Variables?.FirstOrDefault(static v => string.Equals(v.Key, "ai.voice.persona", StringComparison.Ordinal))?.Value;
            var voice = VoiceSettings.NormalizeVoicePersona(rawVoice);
            return (string.IsNullOrWhiteSpace(model) ? null : model.Trim(), voice);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Could not read voice preferences for brain {BrainId}.", brainId.Value);
            return (null, null);
        }
    }

    internal static string FormatCallMessageId(string? roomId, string turnOrCallId)
    {
        var safeRoom = SanitizeRunSegment(string.IsNullOrWhiteSpace(roomId) ? "room" : roomId);
        var safeTurn = SanitizeRunSegment(turnOrCallId);
        return $"call-{safeRoom}-{safeTurn}/user";
    }

    private static string SanitizeRunSegment(string value)
        => value.Trim().Replace('/', '-');

    internal static string NormalizeConversationKey(string conversationId, string brainId)
    {
        var clean = (conversationId ?? string.Empty).Trim().TrimStart('/');
        if (!string.IsNullOrWhiteSpace(brainId))
        {
            var brainPrefix = brainId.Trim() + "/";
            if (clean.StartsWith(brainPrefix, StringComparison.Ordinal))
            {
                clean = clean[brainPrefix.Length..].TrimStart('/');
            }
        }

        const string conversationsPrefix = "conversations/";
        while (clean.StartsWith(conversationsPrefix, StringComparison.OrdinalIgnoreCase))
        {
            clean = clean[conversationsPrefix.Length..].TrimStart('/');
        }

        if (string.IsNullOrWhiteSpace(clean))
        {
            clean = "main";
        }

        return $"{conversationsPrefix}{clean}";
    }
}
