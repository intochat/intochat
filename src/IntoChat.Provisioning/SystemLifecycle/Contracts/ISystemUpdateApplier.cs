namespace IntoChat.SystemLifecycle;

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
