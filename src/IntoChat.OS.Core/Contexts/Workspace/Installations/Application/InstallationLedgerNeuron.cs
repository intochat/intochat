using DigitalBrain.Access;
using DigitalBrain.Invocation;
using DigitalBrain.Runtime.Http.Surface;
using DigitalBrain.UI;
using IntoChat.OS.Modules.Apps.Installations;

namespace IntoChat.OS.Modules.Apps;

/// <summary>
/// The one per-brain installation ledger (<c>apps.installations</c>): single-head <see cref="Installation"/> records keyed by
/// <see cref="CapabilityRef"/>, for apps, packages, experiences and skills alike. It replaces the parallel experience record
/// and skill registry pieces; a legacy record it has never seen is read once from its old neuron record, folded in and
/// marked migrated, and the old record stays in place as a rollback copy.
/// </summary>
[Neuron("apps.installations")]
[OwnerSurface]
[Publishes(typeof(InstallationChanged))]
internal sealed partial class InstallationLedgerNeuron
    : Neuron<InstallationState>, IInstallationStore
{
    static InstallationLedgerNeuron()
    {
        RuntimeProtocol.Register(InstallationJsonContext.Default);
    }

    private Installation[] Records => State.Records ?? [];

    public Task<Installation[]> List(CancellationToken ct = default)
    {
        RequireSameBrain();
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(Records);
    }

    public Task<Installation?> Read(CapabilityRef id, CancellationToken ct = default)
    {
        RequireSameBrain();
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(Records.FirstOrDefault(record => record.Id == id));
    }

    public async Task<Installation> Write(Installation installation, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(installation);
        RequireSameBrain();
        ct.ThrowIfCancellationRequested();

        var previous = Records.FirstOrDefault(record => record.Id == installation.Id);
        if (previous is not null && Same(previous, installation))
        {
            return previous;
        }

        var remaining = Records.Where(record => record.Id != installation.Id).ToList();
        remaining.Add(installation);
        Installation[] next = [.. remaining.OrderBy(record => record.Id.Key, StringComparer.Ordinal)];
        await Save(
            State with { Records = next },
            new InstallationChanged(installation.Id, installation.Kind, installation.Enabled, Installed: true, installation.CasHash, installation.Version)).ConfigureAwait(true);
        return installation;
    }

    public async Task<bool> Remove(CapabilityRef id, CancellationToken ct = default)
    {
        RequireSameBrain();
        ct.ThrowIfCancellationRequested();
        var existing = Records.FirstOrDefault(record => record.Id == id);
        if (existing is null)
        {
            return false;
        }

        var next = Records.Where(record => record.Id != id).ToArray();
        await Save(
            State with { Records = next },
            new InstallationChanged(existing.Id, existing.Kind, Enabled: false, Installed: false, existing.CasHash, existing.Version)).ConfigureAwait(true);
        return true;
    }

    private static bool Same(Installation left, Installation right)
        => left.Kind == right.Kind
            && left.Version == right.Version
            && left.Digest == right.Digest
            && left.CasHash == right.CasHash
            && left.Enabled == right.Enabled
            && left.Consent == right.Consent
            && left.Name == right.Name
            && left.Source == right.Source;
}
