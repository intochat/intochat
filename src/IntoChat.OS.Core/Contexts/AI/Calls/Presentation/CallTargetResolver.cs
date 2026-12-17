using DigitalBrain;
using IntoChat.OS.Modules.Flutter.Conversations;

namespace IntoChat.OS.Modules.AI.Calls.Presentation;

internal static class CallTargetResolver
{
    public static bool TryResolveHostBrain(string? requestedHostBrain, BrainId callerBrain, out BrainId hostBrain)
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

    public static bool TryResolveSharedCallTarget(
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

    public static string NormalizeRoomId(string rawRoomId, string canonicalConversationId)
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

    public static string FormatCallMessageId(string? roomId, string turnOrCallId)
    {
        var safeRoom = SanitizeRunSegment(string.IsNullOrWhiteSpace(roomId) ? "room" : roomId);
        var safeTurn = SanitizeRunSegment(turnOrCallId);
        return $"call-{safeRoom}-{safeTurn}/user";
    }

    public static string NormalizeConversationKey(string conversationId, string brainId)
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

    private static string SanitizeRunSegment(string value)
        => value.Trim().Replace('/', '-');
}
