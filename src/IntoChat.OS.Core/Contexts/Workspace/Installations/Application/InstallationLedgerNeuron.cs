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

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken).ConfigureAwait(true);
        var normalized = NormalizeRecords(State.Records, out var changed);
        if (changed)
        {
            await Store(State with { Records = normalized }).ConfigureAwait(true);
        }
    }

    private Installation[] Records => NormalizeRecords(State.Records, out _);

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
        var canonical = SkillIdentityMigration.NormalizeRef(id);
        return Task.FromResult(Records.FirstOrDefault(record => record.Id == canonical));
    }

    public async Task<Installation> Write(Installation installation, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(installation);
        RequireSameBrain();
        ct.ThrowIfCancellationRequested();

        var normalizedInstall = NormalizeRecord(installation, out _);
        var current = Records;
        var previous = current.FirstOrDefault(record => record.Id == normalizedInstall.Id);
        if (previous is not null && Same(previous, normalizedInstall))
        {
            return previous;
        }

        var remaining = current.Where(record => record.Id != normalizedInstall.Id).ToList();
        remaining.Add(normalizedInstall);
        Installation[] next = [.. remaining.OrderBy(record => record.Id.Key, StringComparer.Ordinal)];
        await Save(
            State with { Records = next },
            new InstallationChanged(normalizedInstall.Id, normalizedInstall.Kind, normalizedInstall.Enabled, Installed: true, normalizedInstall.CasHash, normalizedInstall.Version)).ConfigureAwait(true);
        return normalizedInstall;
    }

    public async Task<bool> Remove(CapabilityRef id, CancellationToken ct = default)
    {
        RequireSameBrain();
        ct.ThrowIfCancellationRequested();
        var canonical = SkillIdentityMigration.NormalizeRef(id);
        var current = Records;
        var existing = current.FirstOrDefault(record => record.Id == canonical);
        if (existing is null)
        {
            return false;
        }

        var next = current.Where(record => record.Id != canonical).ToArray();
        await Save(
            State with { Records = next },
            new InstallationChanged(existing.Id, existing.Kind, Enabled: false, Installed: false, existing.CasHash, existing.Version)).ConfigureAwait(true);
        return true;
    }

    public Task<string[]> ListMigrated(CancellationToken ct = default)
    {
        RequireSameBrain();
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(State.Migrated ?? []);
    }

    public async Task MarkMigrated(string[] keys, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(keys);
        RequireSameBrain();
        ct.ThrowIfCancellationRequested();
        if (keys.Length == 0)
        {
            return;
        }

        var existing = State.Migrated ?? [];
        var merged = existing
            .Concat(keys.Where(static k => !string.IsNullOrWhiteSpace(k)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(static k => k, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (merged.SequenceEqual(existing, StringComparer.OrdinalIgnoreCase))
        {
            return;
        }

        await Store(State with { Migrated = merged }).ConfigureAwait(true);
    }

    private static Installation NormalizeRecord(Installation record, out bool changed)
    {
        if (SkillIdentityMigration.TryMigrateLegacyId(record.Id.Key, out var canonicalId))
        {
            changed = true;
            return record with
            {
                Id = CapabilityRef.Parse(canonicalId),
                Kind = CapabilityKind.Skill,
            };
        }

        changed = false;
        return record;
    }

    private static Installation[] NormalizeRecords(Installation[]? raw, out bool changed)
    {
        if (raw is not { Length: > 0 })
        {
            changed = false;
            return [];
        }

        var byId = new Dictionary<string, Installation>(StringComparer.Ordinal);
        var anyChanged = false;
        foreach (var item in raw)
        {
            if (item is null)
            {
                anyChanged = true;
                continue;
            }

            var norm = NormalizeRecord(item, out var itemChanged);
            if (itemChanged)
            {
                anyChanged = true;
            }

            if (byId.TryGetValue(norm.Id.Key, out var existing))
            {
                anyChanged = true;
                if ((!existing.Enabled && norm.Enabled) || norm.InstalledAt >= existing.InstalledAt)
                {
                    byId[norm.Id.Key] = norm;
                }
            }
            else
            {
                byId[norm.Id.Key] = norm;
            }
        }

        changed = anyChanged || byId.Count != raw.Length;
        return [.. byId.Values.OrderBy(static r => r.Id.Key, StringComparer.Ordinal)];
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
