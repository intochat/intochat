using Orleans;

namespace IntoChat.Sqlite.Contracts;

[GenerateSerializer]
[Alias("intochat.sqlite.storage-status")]
public sealed record SqliteStorageStatus(
    [property: Id(0)] string DatabasePath,
    [property: Id(1)] bool WalEnabled);
