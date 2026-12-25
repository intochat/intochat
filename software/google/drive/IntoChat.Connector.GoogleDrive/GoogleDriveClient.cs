using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace IntoChat.Connector.GoogleDrive;

internal sealed record GoogleDriveUploadMetadata(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("parents"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string[]? Parents = null);

internal sealed record GoogleDriveFileResponse(
    [property: JsonPropertyName("id")] string? Id,
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("mimeType")] string? MimeType);

[JsonSerializable(typeof(GoogleDriveUploadMetadata))]
[JsonSerializable(typeof(GoogleDriveFileResponse))]
internal sealed partial class GoogleDriveJsonContext : JsonSerializerContext;

public sealed class GoogleDriveClient(
    HttpClient http,
    string? workspaceRoot = null)
{
    public const string HttpClientName = "IntoChat.Connector.GoogleDrive";
    private const string FilesEndpoint = "https://www.googleapis.com/drive/v3/files";
    private const string UploadEndpoint = "https://www.googleapis.com/upload/drive/v3/files?uploadType=multipart";

    private readonly HttpClient _http = http ?? throw new ArgumentNullException(nameof(http));
    private readonly string _workspaceRoot = Path.GetFullPath(
        string.IsNullOrWhiteSpace(workspaceRoot) ? Directory.GetCurrentDirectory() : workspaceRoot);

    public async Task<string> ListFilesAsync(string query = "", CancellationToken ct = default)
    {
        var url = string.IsNullOrWhiteSpace(query)
            ? $"{FilesEndpoint}?fields=files(id,name,mimeType)"
            : $"{FilesEndpoint}?fields=files(id,name,mimeType)&q={Uri.EscapeDataString(query)}";
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
    }

    public async Task<GoogleDriveFileInfo> DownloadToWorkspaceAsync(
        string fileId,
        string targetWorkspacePath,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileId);
        var fullPath = ResolveConfinedPath(targetWorkspacePath);
        var url = $"{FilesEndpoint}/{Uri.EscapeDataString(fileId)}?alt=media";
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        var bytes = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        var dir = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(dir)) { Directory.CreateDirectory(dir); }
        await File.WriteAllBytesAsync(fullPath, bytes, ct).ConfigureAwait(false);

        var mimeType = response.Content.Headers.ContentType?.MediaType ?? "application/octet-stream";
        var name = Path.GetFileName(fullPath);
        return new GoogleDriveFileInfo(fileId, string.IsNullOrWhiteSpace(name) ? fileId : name, mimeType, fullPath);
    }

    public async Task<GoogleDriveFileInfo> UploadCopyAsync(
        string sourceWorkspacePath,
        string copyName,
        string? parentFolderId = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(copyName);
        var fullSource = ResolveConfinedPath(sourceWorkspacePath);
        var fileBytes = await File.ReadAllBytesAsync(fullSource, ct).ConfigureAwait(false);
        using var multipart = BuildMultipartContent(copyName, parentFolderId, fileBytes);
        using var request = new HttpRequestMessage(HttpMethod.Post, UploadEndpoint) { Content = multipart };

        using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        var payload = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        var uploaded = string.IsNullOrWhiteSpace(payload)
            ? null
            : JsonSerializer.Deserialize(payload, GoogleDriveJsonContext.Default.GoogleDriveFileResponse);
        return new GoogleDriveFileInfo(
            string.IsNullOrWhiteSpace(uploaded?.Id) ? copyName : uploaded.Id,
            string.IsNullOrWhiteSpace(uploaded?.Name) ? copyName : uploaded.Name,
            string.IsNullOrWhiteSpace(uploaded?.MimeType) ? "application/octet-stream" : uploaded.MimeType,
            fullSource);
    }

    internal string ResolveConfinedPath(string workspacePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workspacePath);
        var combined = Path.IsPathRooted(workspacePath)
            ? Path.GetFullPath(workspacePath)
            : Path.GetFullPath(Path.Combine(_workspaceRoot, workspacePath));
        var rootWithSep = _workspaceRoot.EndsWith(Path.DirectorySeparatorChar)
            ? _workspaceRoot
            : _workspaceRoot + Path.DirectorySeparatorChar;
        if (!combined.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(combined, _workspaceRoot, StringComparison.OrdinalIgnoreCase))
        {
            throw new UnauthorizedAccessException($"Path '{workspacePath}' escapes the workspace root.");
        }

        return combined;
    }

    private static MultipartContent BuildMultipartContent(string copyName, string? parentFolderId, byte[] fileBytes)
    {
        var metadata = new GoogleDriveUploadMetadata(
            copyName,
            string.IsNullOrWhiteSpace(parentFolderId) ? null : [parentFolderId]);
        var metadataJson = JsonSerializer.Serialize(metadata, GoogleDriveJsonContext.Default.GoogleDriveUploadMetadata);
        var multipart = new MultipartContent("related");
        multipart.Add(new StringContent(metadataJson, Encoding.UTF8, "application/json"));
        var mediaContent = new ByteArrayContent(fileBytes);
        mediaContent.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        multipart.Add(mediaContent);
        return multipart;
    }
}
