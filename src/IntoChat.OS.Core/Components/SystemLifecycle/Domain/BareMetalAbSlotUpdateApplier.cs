using System.Runtime.InteropServices;

namespace IntoChat.SystemLifecycle.Domain;

/// <summary>
/// Bare-Metal Sovereign OS adapter for <see cref="ISystemUpdateApplier"/> wrapping
/// <see cref="Ed25519ReleaseVerifier"/>, <see cref="ISystemUpdatePayloadSource"/>, and
/// <see cref="InactiveSlotBlockWriter"/> (<c>OS-A</c> &lt;-&gt; <c>OS-B</c> <c>EROFS</c> + <c>dm-verity</c> + UEFI <c>+3-0.efi</c> staging).
/// </summary>
public sealed class BareMetalAbSlotUpdateApplier : ISystemUpdateApplier
{
    public const string Kind = "bare-metal-ab";

    private readonly Ed25519ReleaseVerifier _verifier;
    private readonly ISystemUpdatePayloadSource? _payloadSource;
    private readonly InactiveSlotBlockWriter? _slotWriter;
    private readonly Func<SignedOsReleaseManifest, CancellationToken, Task>? _rebootActuator;
    private readonly string _expectedArchitecture;

    public BareMetalAbSlotUpdateApplier(
        Ed25519ReleaseVerifier? verifier = null,
        ISystemUpdatePayloadSource? payloadSource = null,
        InactiveSlotBlockWriter? slotWriter = null,
        Func<SignedOsReleaseManifest, CancellationToken, Task>? rebootActuator = null,
        string? expectedArchitectureOverride = null)
    {
        _verifier = verifier ?? new Ed25519ReleaseVerifier();
        _payloadSource = payloadSource;
        _slotWriter = slotWriter;
        _rebootActuator = rebootActuator;
        _expectedArchitecture = !string.IsNullOrWhiteSpace(expectedArchitectureOverride)
            ? expectedArchitectureOverride.Trim()
            : (RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "arm64" : "x86_64");
    }

    public string ApplierKind => Kind;

    public async Task<SignedOsReleaseManifest?> CheckLatestAsync(
        string currentVersion,
        long minimumSecurityEpoch,
        IReadOnlyList<Uri> peerCacheUris,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(peerCacheUris);
        if (_payloadSource is null)
        {
            return null;
        }

        var (manifest, _, _) = await _payloadSource.FetchLatestAsync(peerCacheUris, ct).ConfigureAwait(false);
        if (manifest is null)
        {
            return null;
        }

        _verifier.VerifyOrThrow(manifest, minimumSecurityEpoch, _expectedArchitecture);
        if (!string.IsNullOrWhiteSpace(currentVersion)
            && !IsStrictlyNewerOrDistinctVersion(currentVersion, manifest.Version))
        {
            return null;
        }

        return manifest;
    }

    public async Task<(OsSlot TargetSlot, string VerityOrPackageHash)> StageAsync(
        SignedOsReleaseManifest manifest,
        long minimumSecurityEpoch,
        IReadOnlyList<Uri> peerCacheUris,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(peerCacheUris);

        if (_payloadSource is null || _slotWriter is null)
        {
            throw new InvalidOperationException("InactiveSlotBlockWriter or OS update source is not configured in this host.");
        }

        var (latestManifest, openStream, ukiBytes) = await _payloadSource.FetchLatestAsync(peerCacheUris, ct).ConfigureAwait(false);
        var effectiveManifest = latestManifest ?? manifest;
        if (openStream is null || ukiBytes is null)
        {
            throw new InvalidOperationException("No verified OS release payload is available to stage.");
        }

        await using var stream = await openStream(ct).ConfigureAwait(false);
        var stagedSlot = await _slotWriter.WriteAndStageInactiveSlotAsync(
            effectiveManifest,
            minimumSecurityEpoch,
            _expectedArchitecture,
            stream,
            ukiBytes,
            ct).ConfigureAwait(false);

        return (stagedSlot, effectiveManifest.DmVerityRootHash);
    }

    public Task ApplyAndRestartAsync(SignedOsReleaseManifest stagedManifest, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(stagedManifest);
        return _rebootActuator is not null
            ? _rebootActuator(stagedManifest, ct)
            : Task.CompletedTask;
    }

    internal static bool IsStrictlyNewerOrDistinctVersion(string currentVersion, string candidateVersion)
    {
        if (string.Equals(currentVersion.Trim(), candidateVersion.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (TryParseCoreVersion(currentVersion, out var cur) && TryParseCoreVersion(candidateVersion, out var cand))
        {
            return cand > cur;
        }

        return true;
    }

    private static bool TryParseCoreVersion(string raw, out Version parsed)
    {
        var core = raw.Trim().TrimStart('v', 'V').Split(['-', '+'], 2)[0];
        return Version.TryParse(core, out parsed!);
    }
}
