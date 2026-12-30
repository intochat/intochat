using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.Invocation;

namespace IntoChat.Sdk.Storage.Signals;

[JsonConverter(typeof(JsonStringEnumConverter<NativeFileDialogKind>))]
public enum NativeFileDialogKind
{
    Open = 0,
    Save = 1,
    Folder = 2,
}

[GenerateSerializer, Immutable, Alias("files.open")]
[Signal("files.open")]
public sealed record OpenFile(
    [property: Id(0)] StorageUri File,
    [property: Id(1)] string? TargetAppId = null) : Signal;

[GenerateSerializer, Immutable, Alias("files.select")]
[Signal("files.select")]
public sealed record SelectFiles(
    [property: Id(0)] string RequestId,
    [property: Id(1)] string? CallerAppId = null,
    [property: Id(2)] string[]? Extensions = null,
    [property: Id(3)] bool AllowMultiple = false,
    [property: Id(4)] StorageUri? InitialFolder = null) : Signal;

[GenerateSerializer, Immutable, Alias("files.save")]
[Signal("files.save")]
public sealed record SaveFile(
    [property: Id(0)] string RequestId,
    [property: Id(1)] string SuggestedName,
    [property: Id(2)] string? CallerAppId = null,
    [property: Id(3)] string[]? Extensions = null,
    [property: Id(4)] StorageUri? InitialFolder = null) : Signal;

[GenerateSerializer, Immutable, Alias("files.browse")]
[Signal("files.browse")]
public sealed record BrowseFolder(
    [property: Id(0)] StorageUri Folder,
    [property: Id(1)] string? MountId = null) : Signal;

[GenerateSerializer, Immutable, Alias("files.create-folder")]
[Signal("files.create-folder")]
public sealed record CreateFolder(
    [property: Id(0)] StorageUri Parent,
    [property: Id(1)] string Name) : Signal;

[GenerateSerializer, Immutable, Alias("files.create-document")]
[Signal("files.create-document")]
public sealed record CreateNewDocument(
    [property: Id(0)] string AppId,
    [property: Id(1)] StorageUri? Folder = null) : Signal;

[GenerateSerializer, Immutable, Alias("files.selected")]
[Signal("files.selected")]
public sealed record FilesSelected(
    [property: Id(0)] string RequestId,
    [property: Id(1)] StorageUri[] Files) : Signal;

[GenerateSerializer, Immutable, Alias("files.save-target-selected")]
[Signal("files.save-target-selected")]
public sealed record SaveTargetSelected(
    [property: Id(0)] string RequestId,
    [property: Id(1)] StorageUri Target) : Signal;

[GenerateSerializer, Immutable, Alias("files.selection-cancelled")]
[Signal("files.selection-cancelled")]
public sealed record FileSelectionCancelled(
    [property: Id(0)] string RequestId) : Signal;

[GenerateSerializer, Immutable, Alias("files.native-dialog-requested")]
[Signal("files.native-dialog-requested")]
public sealed record RequestNativeFileDialog(
    [property: Id(0)] string RequestId,
    [property: Id(1)] NativeFileDialogKind Kind,
    [property: Id(2)] string? SuggestedName = null,
    [property: Id(3)] string[]? Extensions = null,
    [property: Id(4)] bool AllowMultiple = false) : Signal;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(OpenFile))]
[JsonSerializable(typeof(SelectFiles))]
[JsonSerializable(typeof(SaveFile))]
[JsonSerializable(typeof(BrowseFolder))]
[JsonSerializable(typeof(CreateFolder))]
[JsonSerializable(typeof(CreateNewDocument))]
[JsonSerializable(typeof(FilesSelected))]
[JsonSerializable(typeof(SaveTargetSelected))]
[JsonSerializable(typeof(FileSelectionCancelled))]
[JsonSerializable(typeof(RequestNativeFileDialog))]
[JsonSerializable(typeof(StorageUri))]
[JsonSerializable(typeof(StorageUri[]))]
[JsonSerializable(typeof(NativeFileDialogKind))]
internal sealed partial class FileSignalsJsonContext : JsonSerializerContext;

internal static class FileSignalsModuleInitializer
{
    [SuppressMessage("Usage", "CA2255:The 'ModuleInitializer' attribute should not be used in libraries", Justification = "Registers storage file signals with RuntimeProtocol on assembly load.")]
    [ModuleInitializer]
    internal static void Initialize()
    {
        RuntimeProtocol.Register(FileSignalsJsonContext.Default);
    }
}
