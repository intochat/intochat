using System.Text.Json;
using DigitalBrain;
using IntoChat.OS.Modules.Notifications;
using IntoChat.Sdk;

namespace IntoChat.OS.Modules.Flutter.Conversations;

internal static class ThreadDirectoryNotifications
{
    internal static string OpenThreadActionUrl(string entryId, string? roomId = null, bool videoEnabled = false, string? hostBrain = null)
    {
        var hostPart = string.IsNullOrWhiteSpace(hostBrain) ? string.Empty : $",\"hostBrain\":\"{JsonEncodedText.Encode(hostBrain)}\"";
        var roomPart = string.IsNullOrWhiteSpace(roomId)
            ? string.Empty
            : $",\"roomId\":\"{JsonEncodedText.Encode(roomId)}\",\"video\":{(videoEnabled ? "true" : "false")}";
        var argsJson = $"{{\"conversationId\":\"{JsonEncodedText.Encode(entryId)}\"{hostPart}{roomPart}}}";
        return $"os://window/open?app=ino&args={Uri.EscapeDataString(argsJson)}";
    }

    public static Task NotifyInviteAsync(
        Func<NotificationRequest, Task> send, string entryId, string cleanTitle, ThreadKind resolvedKind)
        => send(new NotificationRequest(
            Title: resolvedKind == ThreadKind.DirectPerson ? $"New direct message: {cleanTitle}" : $"Room invite: {cleanTitle}",
            Body: $"You were invited to '{cleanTitle}'.",
            Priority: NotificationPriority.Normal,
            Category: "messenger.invite",
            ActionUrl: OpenThreadActionUrl(entryId),
            DedupeKey: $"thread-invite:{entryId}"));

    public static Task NotifyActivityAsync(
        Func<NotificationRequest, Task> send, ThreadEntry entry, long nextRevision, int unread)
    {
        var isDm = entry.Kind == ThreadKind.DirectPerson;
        var label = string.IsNullOrWhiteSpace(entry.Title) ? entry.Id : entry.Title;
        return send(new NotificationRequest(
            Title: isDm ? $"New message from {label}" : $"New activity in {label}",
            Body: $"{unread} unread update(s) in '{label}'.",
            Priority: NotificationPriority.Normal,
            Category: isDm ? "messenger.dm" : "messenger.mention",
            ActionUrl: OpenThreadActionUrl(entry.Id),
            DedupeKey: $"thread-rev:{entry.Id}:{nextRevision}"));
    }

    public static Task NotifyCallAsync(
        Func<NotificationRequest, Task> send,
        string entryId,
        string label,
        string? existingTitle,
        string roomId,
        bool videoEnabled,
        string? hostBrain,
        DateTimeOffset now)
    {
        var mediaLabel = videoEnabled ? "video" : "voice";
        return send(new NotificationRequest(
            Title: $"Incoming {mediaLabel} call from {label}",
            Body: $"Tap to open '{existingTitle ?? label}' and join the live {mediaLabel} call.",
            Priority: NotificationPriority.Urgent,
            Category: "messenger.call",
            ActionUrl: OpenThreadActionUrl(entryId, roomId: roomId, videoEnabled: videoEnabled, hostBrain: hostBrain),
            DedupeKey: $"thread-call:{roomId}:{now.ToUnixTimeSeconds() / 15}"));
    }
}
