using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain.Capabilities.Storage;

namespace IntoChat.OS.Modules.Apps;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(StorageSummaryDto))]
[JsonSerializable(typeof(StorageSummaryDto[]))]
[JsonSerializable(typeof(BreadcrumbDto))]
[JsonSerializable(typeof(BreadcrumbDto[]))]
[JsonSerializable(typeof(DirectoryEntryDto))]
[JsonSerializable(typeof(DirectoryEntryDto[]))]
[JsonSerializable(typeof(DirectoryPageDto))]
[JsonSerializable(typeof(SearchGroupDto))]
[JsonSerializable(typeof(SearchGroupDto[]))]
[JsonSerializable(typeof(SearchResultsDto))]
[JsonSerializable(typeof(FilePreviewDto))]
[JsonSerializable(typeof(OperationStatusDto))]
[JsonSerializable(typeof(OperationStatusDto[]))]
[JsonSerializable(typeof(FilesCreateFolderCommand))]
[JsonSerializable(typeof(FilesWriteTextCommand))]
[JsonSerializable(typeof(FilesRenameCommand))]
[JsonSerializable(typeof(FilesTransferCommand))]
[JsonSerializable(typeof(FilesTrashCommand))]
[JsonSerializable(typeof(FilesCancelOperationCommand))]
[JsonSerializable(typeof(FilesChanged))]
[JsonSerializable(typeof(ConflictPolicy))]
public sealed partial class FilesBrowserJsonContext : JsonSerializerContext;
