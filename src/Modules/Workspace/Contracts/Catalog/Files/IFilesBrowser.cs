using DigitalBrain;
using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.Apps;

public static class FilesBrowserDefaults
{
    public const string TypeName = "files.browser";
    public const string DefaultKey = "default";
    public const string AppName = "files";

    public static NeuronId Id(BrainId brain) => new(brain, TypeName, DefaultKey);
}

[GenerateSerializer, Alias("files.storage-summary")]
public sealed record StorageSummaryDto(
    [property: Id(0)] string Connection,
    [property: Id(1)] string Label,
    [property: Id(2)] string Kind,
    [property: Id(3)] string[] Flags,
    [property: Id(4)] long? UsedBytes,
    [property: Id(5)] long? TotalBytes,
    [property: Id(6)] string? Error);

[GenerateSerializer, Alias("files.breadcrumb")]
public sealed record BreadcrumbDto(
    [property: Id(0)] string Connection,
    [property: Id(1)] string ItemId,
    [property: Id(2)] string Name);

[GenerateSerializer, Alias("files.directory-entry")]
public sealed record DirectoryEntryDto(
    [property: Id(0)] string Connection,
    [property: Id(1)] string ItemId,
    [property: Id(2)] string Name,
    [property: Id(3)] string Kind,
    [property: Id(4)] long? SizeBytes,
    [property: Id(5)] DateTimeOffset? ModifiedAt,
    [property: Id(6)] string[] Flags,
    [property: Id(7)] string? ContentUrl,
    [property: Id(8)] string NeuronUri,
    [property: Id(9)] string? DisplayPath = null);

[GenerateSerializer, Alias("files.directory-page")]
public sealed record DirectoryPageDto(
    [property: Id(0)] string Connection,
    [property: Id(1)] string? FolderId,
    [property: Id(2)] BreadcrumbDto[] Breadcrumbs,
    [property: Id(3)] DirectoryEntryDto[] Items,
    [property: Id(4)] string? NextCursor,
    [property: Id(5)] string? UploadTicketBaseUrl,
    [property: Id(6)] string? Error);

[GenerateSerializer, Alias("files.search-group")]
public sealed record SearchGroupDto(
    [property: Id(0)] string Connection,
    [property: Id(1)] string Label,
    [property: Id(2)] DirectoryEntryDto[] Items,
    [property: Id(3)] bool Failed,
    [property: Id(4)] bool Bounded,
    [property: Id(5)] string? Cursor);

[GenerateSerializer, Alias("files.search-results")]
public sealed record SearchResultsDto(
    [property: Id(0)] string Query,
    [property: Id(1)] SearchGroupDto[] Groups);

[GenerateSerializer, Alias("files.file-preview")]
public sealed record FilePreviewDto(
    [property: Id(0)] string Connection,
    [property: Id(1)] string ItemId,
    [property: Id(2)] string Name,
    [property: Id(3)] string Kind,
    [property: Id(4)] string? TextContent,
    [property: Id(5)] bool Editable,
    [property: Id(6)] string? ContentUrl,
    [property: Id(7)] string? Note);

[GenerateSerializer, Alias("files.operation-status")]
public sealed record OperationStatusDto(
    [property: Id(0)] string Id,
    [property: Id(1)] string Label,
    [property: Id(2)] double Fraction,
    [property: Id(3)] bool Done,
    [property: Id(4)] bool Failed,
    [property: Id(5)] string? Status);

[Signal("files.create-folder")]
public sealed record FilesCreateFolderCommand(
    string Connection,
    string ParentFolderId,
    string Name) : Signal;

[Signal("files.write-text")]
public sealed record FilesWriteTextCommand(
    string Connection,
    string ParentFolderId,
    string Name,
    string Content,
    ConflictPolicy Conflict = ConflictPolicy.Fail) : Signal;

[Signal("files.rename")]
public sealed record FilesRenameCommand(
    string Connection,
    string ItemId,
    string NewName) : Signal;

[Signal("files.transfer")]
public sealed record FilesTransferCommand(
    string SourceConnection,
    string SourceItemId,
    string DestConnection,
    string DestFolderId,
    bool IsMove,
    ConflictPolicy Conflict = ConflictPolicy.Fail) : Signal;

[Signal("files.trash")]
public sealed record FilesTrashCommand(
    string Connection,
    string ItemId) : Signal;

[Signal("files.cancel-operation")]
public sealed record FilesCancelOperationCommand(
    string OperationId) : Signal;

[Signal("files.changed")]
public sealed record FilesChanged(
    string Connection,
    string? FolderId,
    string? ItemId,
    string Action) : Signal;

// Headless DDD Files browser contract: stateless storage queries and durable operation-gated mutations.
[NeuronAlias(FilesBrowserDefaults.TypeName), DefaultNeuronType(FilesBrowserDefaults.TypeName), DefaultNeuronKey(FilesBrowserDefaults.DefaultKey)]
public interface IFilesBrowser
{
    [ReadOnlyCall]
    Task<StorageSummaryDto[]> ListStorages(CancellationToken ct = default);

    [ReadOnlyCall]
    Task<DirectoryPageDto> Browse(string connection, string? folderId = null, string? cursor = null, int pageSize = 100, CancellationToken ct = default);

    [ReadOnlyCall]
    Task<SearchResultsDto> Search(string query, string? connection = null, string? withinFolderId = null, bool everywhere = false, CancellationToken ct = default);

    [ReadOnlyCall]
    Task<FilePreviewDto> Preview(string connection, string itemId, CancellationToken ct = default);

    [ReadOnlyCall]
    Task<OperationStatusDto[]> ListOperations(CancellationToken ct = default);

    Task<OperationStatusDto> CreateFolder(string connection, string parentFolderId, string name, CancellationToken ct = default);

    Task<OperationStatusDto> WriteTextFile(string connection, string parentFolderId, string name, string content, ConflictPolicy conflict = ConflictPolicy.Fail, CancellationToken ct = default);

    Task<OperationStatusDto> Rename(string connection, string itemId, string newName, CancellationToken ct = default);

    Task<OperationStatusDto> Transfer(string sourceConnection, string sourceItemId, string destConnection, string destFolderId, bool isMove, ConflictPolicy conflict = ConflictPolicy.Fail, CancellationToken ct = default);

    Task<OperationStatusDto> Trash(string connection, string itemId, CancellationToken ct = default);

    Task CancelOperation(string operationId, CancellationToken ct = default);
}
