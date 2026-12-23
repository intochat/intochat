using System.Security.Cryptography;

namespace IntoChat.OS.Supervisor;

public sealed record RollingSoftwareUpdateReport(
    SoftwareId Id,
    bool Succeeded,
    bool RolledBack,
    string ActiveRevision,
    string? PreviousRevision,
    string Summary);

public interface ISoftwareLifecycleDriver
{
    Task<bool> VerifyCandidateAsync(SoftwareReleaseEnvelope release, string stagedArtifactPath, CancellationToken ct);

    Task DrainAsync(SoftwareId id, CancellationToken ct);

    Task<bool> ActivateAndProbeAsync(SoftwareId id, string revision, string artifactPath, CancellationToken ct);
}

public sealed class RollingSoftwareUpdater(
    AtomicSoftwareLockStore lockStore,
    ISoftwareLifecycleDriver driver,
    Func<string, ECDsa?> resolveTrustedReleaseKey)
{
    public async Task<RollingSoftwareUpdateReport> ApplyUpdateAsync(
        SoftwareReleaseEnvelope candidate,
        string stagedArtifactPath,
        SoftwareAllowanceClaims? allowance = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        ArgumentException.ThrowIfNullOrWhiteSpace(stagedArtifactPath);

        var id = new SoftwareId(candidate.Owner, candidate.Name);
        if (!candidate.VerifyWithP256(resolveTrustedReleaseKey))
        {
            return new RollingSoftwareUpdateReport(
                id,
                Succeeded: false,
                RolledBack: false,
                ActiveRevision: lockStore.Find(id)?.ActiveRevision ?? "none",
                PreviousRevision: null,
                Summary: $"Rejected '{id}@{candidate.Version}': cryptographic IntoChat release signature verification failed.");
        }

        if (allowance is not null && !allowance.Allows(id.FullName, candidate.Version))
        {
            return new RollingSoftwareUpdateReport(
                id,
                Succeeded: false,
                RolledBack: false,
                ActiveRevision: lockStore.Find(id)?.ActiveRevision ?? "none",
                PreviousRevision: null,
                Summary: $"Rejected '{id}@{candidate.Version}': blocked by IntoChat.Cloud AllowancePolicy for org '{allowance.OrganisationId}'.");
        }

        if (!await driver.VerifyCandidateAsync(candidate, stagedArtifactPath, ct).ConfigureAwait(false))
        {
            return new RollingSoftwareUpdateReport(
                id,
                Succeeded: false,
                RolledBack: false,
                ActiveRevision: lockStore.Find(id)?.ActiveRevision ?? "none",
                PreviousRevision: null,
                Summary: $"Rejected '{id}@{candidate.Version}': candidate replay/health verification failed prior to activation.");
        }

        var prior = lockStore.Find(id);
        await driver.DrainAsync(id, ct).ConfigureAwait(false);
        var flipped = lockStore.FlipRevision(id, candidate.Version, stagedArtifactPath, candidate.MerkleRootCid);

        var healthy = await driver.ActivateAndProbeAsync(id, flipped.ActiveRevision, flipped.ExecutableOrArtifactPath, ct).ConfigureAwait(false);
        if (healthy)
        {
            return new RollingSoftwareUpdateReport(
                id,
                Succeeded: true,
                RolledBack: false,
                ActiveRevision: flipped.ActiveRevision,
                PreviousRevision: flipped.PreviousRevision,
                Summary: $"Updated '{id}' to '{flipped.ActiveRevision}'.");
        }

        if (prior is not null)
        {
            var rolledBack = lockStore.Rollback(id, prior.ExecutableOrArtifactPath, prior.MerkleRootCid);
            if (rolledBack is not null)
            {
                _ = await driver.ActivateAndProbeAsync(id, rolledBack.ActiveRevision, rolledBack.ExecutableOrArtifactPath, ct).ConfigureAwait(false);
                return new RollingSoftwareUpdateReport(
                    id,
                    Succeeded: false,
                    RolledBack: true,
                    ActiveRevision: rolledBack.ActiveRevision,
                    PreviousRevision: flipped.ActiveRevision,
                    Summary: $"Activation probe failed for '{id}@{flipped.ActiveRevision}'; automatically rolled back to '{rolledBack.ActiveRevision}'.");
            }
        }

        return new RollingSoftwareUpdateReport(
            id,
            Succeeded: false,
            RolledBack: false,
            ActiveRevision: flipped.ActiveRevision,
            PreviousRevision: null,
            Summary: $"Activation probe failed for '{id}@{flipped.ActiveRevision}' with no prior revision to roll back to.");
    }
}
