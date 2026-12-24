using IntoChat.Sdk;
using IntoChat.State;

namespace IntoChat.Modules.Notifications;

public sealed class NotificationsOptions
{
    public int MaxItems { get; set; } = 200;

    public void Validate()
    {
        if (MaxItems <= 0) { throw new ArgumentOutOfRangeException(nameof(MaxItems), MaxItems, "MaxItems must be positive."); }
    }
}

[GenerateSerializer, Alias("notifications.record")]
internal sealed record StoredNotification
{
    [Id(0)] public NotificationItem Item { get; init; } = null!;
    [Id(1)] public string? DedupeKey { get; init; }
}

[GenerateSerializer, Alias("notifications.inbox-state"), ExportableState]
internal sealed record NotificationsState
{
    [Id(0)] public StoredNotification[] Items { get; init; } = [];
}
