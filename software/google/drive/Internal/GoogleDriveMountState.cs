using IntoChat.Capabilities.Storage;

namespace IntoChat.GoogleDrive.Internal;

[GenerateSerializer]
public sealed class GoogleDriveMountState
{
    [Id(0)]
    public long? UsedBytes { get; set; }

    [Id(1)]
    public long? TotalBytes { get; set; }

    public Quota Quota => UsedBytes is { } u && TotalBytes is { } t ? Quota.Known(u, t) : Quota.Unknown;
}
