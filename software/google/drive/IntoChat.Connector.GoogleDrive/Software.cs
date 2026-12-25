using IntoChat.Capabilities.Http;
using IntoChat.Secrets;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Orleans;
using Orleans.Concurrency;

namespace IntoChat.Connector.GoogleDrive;

[SoftwarePackage("google", "drive", "1.0.0")]
public sealed class GoogleDriveSoftware : ISoftware
{
    public static readonly SoftwareId PackageId = new("google", "drive");

    public static SoftwareDescriptor Descriptor { get; } = new(PackageId, "1.0.0")
    {
        Title = "Google Drive",
        Description = "Google Drive REST v3 integration for listing, downloading into workspace, and saving copies back to Drive.",
        Isolation = SoftwareIsolation.HostTrusted,
        AllowOsNativeFallback = true,
        SoftwareType = typeof(GoogleDriveSoftware),
        ConfigureServicesAction = ConfigureServices,
        ContractsAssembly = typeof(IGoogleDrive).Assembly,
        AllowedEgressSniHosts = ["www.googleapis.com", "oauth2.googleapis.com"],
        Secrets =
        [
            new SecretDeclaration(
                "oauth_token",
                "Google Drive OAuth Token",
                AllowedSniHosts: ["www.googleapis.com", "oauth2.googleapis.com"]),
        ],
    };

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddSingleton(Descriptor);
        services.AddSoftwareHttpClient<GoogleDriveClient>(
            PackageId,
            EgressPolicy.Public,
            auth: SecretHeaderBinding.Bearer("oauth_token"),
            resilience: HttpResilienceProfile.Standard);
    }
}

[StatelessWorker]
[GrainType(IGoogleDrive.TypeName)]
public sealed class GoogleDrive(GoogleDriveClient? client = null) : Grain, IGoogleDrive
{
    public Task<string> ListFilesAsync(string query = "", CancellationToken ct = default)
        => RequireClient().ListFilesAsync(query, ct);

    public Task<GoogleDriveFileInfo> DownloadToWorkspaceAsync(
        string fileId,
        string targetWorkspacePath,
        CancellationToken ct = default)
        => RequireClient().DownloadToWorkspaceAsync(fileId, targetWorkspacePath, ct);

    public Task<GoogleDriveFileInfo> UploadCopyAsync(
        string sourceWorkspacePath,
        string copyName,
        string? parentFolderId = null,
        CancellationToken ct = default)
        => RequireClient().UploadCopyAsync(sourceWorkspacePath, copyName, parentFolderId, ct);

    private GoogleDriveClient RequireClient()
        => client ?? throw new InvalidOperationException("GoogleDriveClient is not configured for GoogleDrive.");
}
