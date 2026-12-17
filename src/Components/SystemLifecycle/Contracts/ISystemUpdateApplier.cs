namespace IntoChat.SystemLifecycle;

/// <summary>
/// Hexagonal port abstracting OS update staging and activation across Hosted Desktop Harness
/// (Velopack binary deltas on macOS/Windows) and Bare-Metal Sovereign OS (A/B EROFS + dm-verity slots).
/// </summary>
public interface ISystemUpdateApplier
{
    string ApplierKind { get; }

    Task<SignedOsReleaseManifest?> CheckLatestAsync(
        string currentVersion,
        long minimumSecurityEpoch,
        IReadOnlyList<Uri> peerCacheUris,
        CancellationToken ct = default);

    Task<(OsSlot TargetSlot, string VerityOrPackageHash)> StageAsync(
        SignedOsReleaseManifest manifest,
        long minimumSecurityEpoch,
        IReadOnlyList<Uri> peerCacheUris,
        CancellationToken ct = default);

    Task ApplyAndRestartAsync(SignedOsReleaseManifest stagedManifest, CancellationToken ct = default);
}
