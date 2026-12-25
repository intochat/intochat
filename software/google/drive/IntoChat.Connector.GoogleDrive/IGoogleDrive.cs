using IntoChat.Contracts;
using Orleans;

namespace IntoChat.Connector.GoogleDrive;

[GenerateSerializer, Immutable, Alias("google.drive-file")]
public sealed record GoogleDriveFileInfo(
    [property: Id(0)] string FileId,
    [property: Id(1)] string Name,
    [property: Id(2)] string MimeType,
    [property: Id(3)] string? WorkspacePath = null);

[NeuronAlias("google.drive"), DefaultNeuronType("google.drive"), DefaultNeuronKey("default")]
public interface IGoogleDrive : IGrainWithStringKey
{
    const string TypeName = "google.drive";

    Task<string> ListFilesAsync(string query = "", CancellationToken ct = default);

    Task<GoogleDriveFileInfo> DownloadToWorkspaceAsync(string fileId, string targetWorkspacePath, CancellationToken ct = default);

    Task<GoogleDriveFileInfo> UploadCopyAsync(string sourceWorkspacePath, string copyName, string? parentFolderId = null, CancellationToken ct = default);
}
