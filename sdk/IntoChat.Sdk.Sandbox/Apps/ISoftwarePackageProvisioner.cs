namespace IntoChat.Sdk.Sandbox.Apps;

/// <summary>Live installation status for an on-demand or GitHub-provisioned software bundle.</summary>
public sealed record SoftwareProvisionStatus(
    string PackageId,
    bool IsInstalled,
    string? InstalledVersion,
    bool IsDownloading = false,
    double? Progress = null,
    string? State = null,
    string? Message = null,
    string? Error = null);

/// <summary>Resolves, installs, and reports availability for downloadable software/studio bundles.</summary>
public interface ISoftwarePackageProvisioner
{
    bool CanHandle(string packageId);

    SoftwareProvisionStatus GetStatus(string packageId);

    Task<SoftwareProvisionStatus> EnsureInstalledAsync(string packageId, CancellationToken ct = default);
}
