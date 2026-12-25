using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Connector.GoogleDrive;

[JsonSerializable(typeof(Dictionary<string, string>))]
internal sealed partial class GoogleDriveJsonContext : JsonSerializerContext;

[SoftwarePackage("google", "drive", "1.0.0")]
public sealed class GoogleDriveSoftware : ISoftware
{
    public static readonly SoftwareId PackageId = new("google", "drive");

    public static SoftwareDescriptor Descriptor { get; } = new(PackageId, "1.0.0")
    {
        Title = "Google Drive",
        Description = "Google Drive MCP integration for listing, downloading into workspace, and saving copies back to Drive.",
        Isolation = SoftwareIsolation.HostTrusted,
        AllowOsNativeFallback = true,
        SoftwareType = typeof(GoogleDriveSoftware),
        ConfigureServicesAction = ConfigureServices,
        ContractsAssembly = typeof(IGoogleDrive).Assembly,
        Mcp = SoftwareMcp.Http(
            "https://www.googleapis.com/drive/v3",
            new Dictionary<string, string> { ["GOOGLE_DRIVE_TOKEN"] = "vault:google/drive-token" }),
        AllowedEgressSniHosts = ["www.googleapis.com", "oauth2.googleapis.com"],
    };

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddSingleton(Descriptor);
    }
}

[GrainType(IGoogleDrive.TypeName)]
public sealed class GoogleDrive(ISoftwareMcpToolProvider? mcpTools = null) : Grain, IGoogleDrive
{
    public async Task<string> ListFilesAsync(string query = "", CancellationToken ct = default)
    {
        var provider = RequireProvider();
        var args = JsonSerializer.Serialize(new Dictionary<string, string> { ["q"] = query }, GoogleDriveJsonContext.Default.DictionaryStringString);
        var result = await provider.InvokeToolAsync(GoogleDriveSoftware.PackageId, "drive_list_files", args, ct: ct);
        return result.Succeeded ? result.Content : throw new InvalidOperationException(result.Error ?? "Google Drive list failed.");
    }

    public async Task<GoogleDriveFileInfo> DownloadToWorkspaceAsync(string fileId, string targetWorkspacePath, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileId);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetWorkspacePath);
        var provider = RequireProvider();
        var args = JsonSerializer.Serialize(new Dictionary<string, string>
        {
            ["fileId"] = fileId,
            ["targetWorkspacePath"] = targetWorkspacePath,
        }, GoogleDriveJsonContext.Default.DictionaryStringString);
        var result = await provider.InvokeToolAsync(GoogleDriveSoftware.PackageId, "drive_download_file", args, ct: ct);
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(result.Error ?? $"Failed to download Google Drive file '{fileId}'.");
        }

        var name = Path.GetFileName(targetWorkspacePath);
        return new GoogleDriveFileInfo(fileId, string.IsNullOrWhiteSpace(name) ? fileId : name, "application/octet-stream", targetWorkspacePath);
    }

    public async Task<GoogleDriveFileInfo> UploadCopyAsync(string sourceWorkspacePath, string copyName, string? parentFolderId = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceWorkspacePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(copyName);
        var provider = RequireProvider();
        var dict = new Dictionary<string, string>
        {
            ["sourceWorkspacePath"] = sourceWorkspacePath,
            ["name"] = copyName,
        };
        if (!string.IsNullOrWhiteSpace(parentFolderId))
        {
            dict["parentFolderId"] = parentFolderId;
        }

        var result = await provider.InvokeToolAsync(GoogleDriveSoftware.PackageId, "drive_upload_copy", JsonSerializer.Serialize(dict, GoogleDriveJsonContext.Default.DictionaryStringString), ct: ct);
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(result.Error ?? $"Failed to upload copy '{copyName}' to Google Drive.");
        }

        return new GoogleDriveFileInfo(
            string.IsNullOrWhiteSpace(result.Content) ? copyName : result.Content.Trim(),
            copyName,
            "application/octet-stream",
            sourceWorkspacePath);
    }

    private ISoftwareMcpToolProvider RequireProvider()
        => mcpTools ?? throw new InvalidOperationException("ISoftwareMcpToolProvider is not configured for GoogleDrive.");
}
