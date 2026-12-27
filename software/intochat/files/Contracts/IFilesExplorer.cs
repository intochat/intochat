using System.ComponentModel.DataAnnotations;
using IntoChat.Sdk.Storage;
using IntoChat.Sdk.UI.Screens;
using Microsoft.Extensions.Options;

namespace IntoChat.Software.Files.Contracts;

public sealed class FilesOptions
{
    public string[] DefaultConsentedRoots { get; set; } = [];

    [Range(1, 1000)]
    public int DefaultPageSize { get; set; } = 100;
}

[OptionsValidator]
internal sealed partial class FilesOptionsValidator : IValidateOptions<FilesOptions>;

[GenerateSerializer, Immutable, Alias("files.mount-summary")]
public sealed record StorageMountSummary(
    [property: Id(0)] string ConnectionKey,
    [property: Id(1)] string Label,
    [property: Id(2)] StorageUri RootUri,
    [property: Id(3)] string Kind,
    [property: Id(4)] ItemFlags Capabilities);

[GenerateSerializer, Immutable, Alias("files.app-launch-intent")]
public sealed record AppLaunchIntent(
    [property: Id(0)] StorageUri FileUri,
    [property: Id(1)] string TargetSoftware,
    [property: Id(2)] string MediaType,
    [property: Id(3)] bool ReadOnly = false);

[NeuronAlias(TypeName), DefaultNeuronType(TypeName), DefaultNeuronKey(DefaultKey)]
public interface ILocalDiskStorage : INeuron, IStorage
{
    const string TypeName = "storage.local-disk";
    const string DefaultKey = "default";

    Task ConfigureRootsAsync(string[] consentedRoots, CancellationToken ct = default);
}

[NeuronAlias("app.files"), DefaultNeuronType("app.files")]
public interface IFilesScreen : IScreen;

[NeuronAlias(TypeName), DefaultNeuronType(TypeName), DefaultNeuronKey(DefaultKey)]
public interface IFilesExplorer : INeuron
{
    const string TypeName = "files.explorer";
    const string DefaultKey = "default";

    Task<StorageMountSummary[]> ListMountsAsync(CancellationToken ct = default);
    Task<Page<Item>> BrowseAsync(StorageUri folderUri, ListQuery query, CancellationToken ct = default);
    Task<StorageRef> CopyAcrossMountsAsync(StorageUri source, StorageUri targetFolder, string? newName = null, CancellationToken ct = default);
    Task<AppLaunchIntent> ResolveOpenIntentAsync(StorageUri fileUri, CancellationToken ct = default);
}
