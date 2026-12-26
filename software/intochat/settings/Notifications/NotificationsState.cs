using IntoChat.Sdk;

namespace IntoChat.Notifications;

[GenerateSerializer, Alias("notifications.record")]
internal sealed record StoredNotification
{
    [Id(0)] public NotificationItem Item { get; init; } = null!;
    [Id(1)] public string? DedupeKey { get; init; }
}

[GenerateSerializer, Alias("notifications.inbox-state")]
internal sealed record NotificationsState
{
    [Id(0)] public StoredNotification[] Items { get; init; } = [];
}
