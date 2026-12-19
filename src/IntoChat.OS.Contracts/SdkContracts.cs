namespace IntoChat.Sdk;

public enum FolderAccess
{
    Read = 0,
    ReadWrite = 1,
}

[GenerateSerializer, Alias("sdk.folder-entry")]
public sealed record FolderEntry(
    [property: Id(0)] string Name,
    [property: Id(1)] string RelativePath,
    [property: Id(2)] bool IsDirectory,
    [property: Id(3)] long SizeBytes,
    [property: Id(4)] DateTimeOffset ModifiedUtc);

[DigitalBrain.Signal("windows.file-changed")]
public sealed record FileChanged(
    string Slot,
    string Kind,
    string RelativePath,
    long SizeBytes,
    DateTimeOffset OccurredUtc) : DigitalBrain.Signal;

public interface IFolder
{
    Task<FolderEntry[]> ListAsync(string relativePath = "", CancellationToken cancellationToken = default);
    Task<string> ReadTextAsync(string relativePath, CancellationToken cancellationToken = default);
    Task<byte[]> ReadBytesAsync(string relativePath, CancellationToken cancellationToken = default);
    Task WriteTextAsync(string relativePath, string content, CancellationToken cancellationToken = default);
    Task WriteBytesAsync(string relativePath, byte[] content, CancellationToken cancellationToken = default);
    Task<bool> ExistsAsync(string relativePath, CancellationToken cancellationToken = default);
    Task DeleteAsync(string relativePath, CancellationToken cancellationToken = default);
    Task MoveAsync(string sourceRelativePath, string destinationRelativePath, CancellationToken cancellationToken = default);
}

public enum NotificationPriority
{
    Low = 0,
    Normal = 1,
    High = 2,
    Urgent = 3,
}

[GenerateSerializer, Alias("sdk.notification-request")]
public sealed record NotificationRequest(
    [property: Id(0)] string Title,
    [property: Id(1)] string Body,
    [property: Id(2)] NotificationPriority Priority = NotificationPriority.Normal,
    [property: Id(3)] string? Category = null,
    [property: Id(4)] string? ActionUrl = null,
    [property: Id(5)] string? DedupeKey = null);

[GenerateSerializer, Alias("sdk.notification-receipt")]
public sealed record NotificationReceipt(
    [property: Id(0)] string Id,
    [property: Id(1)] bool Deduplicated,
    [property: Id(2)] DateTimeOffset CreatedUtc);

[GenerateSerializer, Alias("sdk.notification-item")]
public sealed record NotificationItem(
    [property: Id(0)] string Id,
    [property: Id(1)] string BrainId,
    [property: Id(2)] string SourceApp,
    [property: Id(3)] string Title,
    [property: Id(4)] string Body,
    [property: Id(5)] NotificationPriority Priority,
    [property: Id(6)] string? Category,
    [property: Id(7)] string? ActionUrl,
    [property: Id(8)] bool Read,
    [property: Id(9)] DateTimeOffset CreatedUtc,
    [property: Id(10)] DateTimeOffset? ReadUtc);

[DigitalBrain.Signal("notifications.sent")]
public sealed record NotificationSent(
    string NotificationId,
    string SourceApp,
    string Title,
    NotificationPriority Priority,
    DateTimeOffset OccurredUtc) : DigitalBrain.Signal;

public interface IBrainNotifications
{
    Task<NotificationReceipt> SendAsync(NotificationRequest request, CancellationToken cancellationToken = default);
    Task<NotificationReceipt> NotifyAsync(string title, string body, NotificationPriority priority = NotificationPriority.Normal, CancellationToken cancellationToken = default);
    Task<NotificationItem[]> ListAsync(int limit = 50, bool unreadOnly = false, CancellationToken cancellationToken = default);
    Task MarkReadAsync(string notificationId, CancellationToken cancellationToken = default);
    Task MarkAllReadAsync(CancellationToken cancellationToken = default);
}
