using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.Capabilities.Http;

namespace IntoChat.Connector.GoogleDrive;

public delegate ValueTask<string?> GoogleDriveTokenResolver(CancellationToken ct = default);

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
    IEgress egress,
    GoogleDriveTokenResolver? tokenResolver = null,
    string? workspaceRoot = null)
{
    public const string HttpClientName = "IntoChat.Connector.GoogleDrive";
    private const string FilesEndpoint = "https://www.googleapis.com/drive/v3/files";
    private const string UploadEndpoint = "https://www.googleapis.com/upload/drive/v3/files?uploadType=multipart";

    private readonly IEgress _egress = egress ?? throw new ArgumentNullException(nameof(egress));
    private readonly string _workspaceRoot = Path.GetFullPath(
        string.IsNullOrWhiteSpace(workspaceRoot) ? Directory.GetCurrentDirectory() : workspaceRoot);

    public async Task<string> ListFilesAsync(string query = "", CancellationToken ct = default)
    {
        var url = string.IsNullOrWhiteSpace(query)
            ? $"{FilesEndpoint}?fields=files(id,name,mimeType)"
            : $"{FilesEndpoint}?fields=files(id,name,mimeType)&q={Uri.EscapeDataString(query)}";
        using var request = await CreateAuthorizedRequestAsync(HttpMethod.Get, url, ct).ConfigureAwait(false);
        using var client = _egress.Client(HttpClientName);
        using var response = await client.SendAsync(request, ct).ConfigureAwait(false);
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
        using var request = await CreateAuthorizedRequestAsync(HttpMethod.Get, url, ct).ConfigureAwait(false);
        using var client = _egress.Client(HttpClientName);
        using var response = await client.SendAsync(request, ct).ConfigureAwait(false);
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
        using var request = await CreateAuthorizedRequestAsync(HttpMethod.Post, UploadEndpoint, ct).ConfigureAwait(false);
        request.Content = multipart;

        using var client = _egress.Client(HttpClientName);
        using var response = await client.SendAsync(request, ct).ConfigureAwait(false);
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

    private async Task<HttpRequestMessage> CreateAuthorizedRequestAsync(HttpMethod method, string url, CancellationToken ct)
    {
        if (tokenResolver is null)
        {
            throw new InvalidOperationException("GoogleDriveTokenResolver is not configured.");
        }

        var token = await tokenResolver(ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(token))
        {
            throw new InvalidOperationException("Google Drive OAuth token was not resolved.");
        }

        var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Trim());
        return request;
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
