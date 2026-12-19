using DigitalBrain.Access;
using DigitalBrain.Invocation;
using DigitalBrain.Runtime.Http.Surface;
using DigitalBrain.UI;
using IntoChat.OS.Modules.Apps.Installations;

namespace IntoChat.OS.Modules.Apps;

[Neuron("apps.installations")]
[OwnerSurface]
[Publishes(typeof(InstallationChanged))]
internal sealed class InstallationLedgerNeuron : Neuron<InstallationState>, IInstallationStore
{
    static InstallationLedgerNeuron() => RuntimeProtocol.Register(InstallationJsonContext.Default);

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken).ConfigureAwait(true);
        var normalized = NormalizeRecords(State.Records, out var changed);
        if (changed) { await Store(State with { Records = normalized }).ConfigureAwait(true); }
    }

    public Task<Installation[]> List(CancellationToken ct = default)
    {
        RequireSameBrain();
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(NormalizeRecords(State.Records, out _));
    }

    public Task<Installation?> Read(CapabilityRef id, CancellationToken ct = default)
    {
        RequireSameBrain();
        ct.ThrowIfCancellationRequested();
        var canonical = SkillIdentityMigration.NormalizeRef(id);
        return Task.FromResult(NormalizeRecords(State.Records, out _).FirstOrDefault(r => r.Id == canonical));
    }

    public async Task<Installation> Write(Installation installation, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(installation);
        RequireSameBrain();
        ct.ThrowIfCancellationRequested();
        var normalizedInstall = NormalizeRecord(installation, out _);
        var current = NormalizeRecords(State.Records, out _);
        var previous = current.FirstOrDefault(r => r.Id == normalizedInstall.Id);
        if (previous is not null && Same(previous, normalizedInstall)) { return previous; }
        var next = current.Where(r => r.Id != normalizedInstall.Id).Append(normalizedInstall).OrderBy(static r => r.Id.Key, StringComparer.Ordinal).ToArray();
        await Save(State with { Records = next },
            new InstallationChanged(normalizedInstall.Id, normalizedInstall.Kind, normalizedInstall.Enabled, true, normalizedInstall.CasHash, normalizedInstall.Version)).ConfigureAwait(true);
        return normalizedInstall;
    }

    public async Task<bool> Remove(CapabilityRef id, CancellationToken ct = default)
    {
        RequireSameBrain();
        ct.ThrowIfCancellationRequested();
        var canonical = SkillIdentityMigration.NormalizeRef(id);
        var current = NormalizeRecords(State.Records, out _);
        var existing = current.FirstOrDefault(r => r.Id == canonical);
        if (existing is null) { return false; }
        await Save(State with { Records = [.. current.Where(r => r.Id != canonical)] },
            new InstallationChanged(existing.Id, existing.Kind, false, false, existing.CasHash, existing.Version)).ConfigureAwait(true);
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
        if (keys.Length == 0) { return; }
        var existing = State.Migrated ?? [];
        var merged = existing.Concat(keys.Where(static k => !string.IsNullOrWhiteSpace(k)))
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(static k => k, StringComparer.OrdinalIgnoreCase).ToArray();
        if (!merged.SequenceEqual(existing, StringComparer.OrdinalIgnoreCase)) { await Store(State with { Migrated = merged }).ConfigureAwait(true); }
    }

    private static Installation NormalizeRecord(Installation record, out bool changed)
    {
        if (SkillIdentityMigration.TryMigrateLegacyId(record.Id.Key, out var canonicalId))
        {
            changed = true;
            return record with { Id = CapabilityRef.Parse(canonicalId), Kind = CapabilityKind.Skill };
        }
        changed = false;
        return record;
    }

    private static Installation[] NormalizeRecords(Installation[]? raw, out bool changed)
    {
        if (raw is not { Length: > 0 }) { changed = false; return []; }
        var byId = new Dictionary<string, Installation>(StringComparer.Ordinal);
        var anyChanged = false;
        foreach (var item in raw)
        {
            if (item is null) { anyChanged = true; continue; }
            var norm = NormalizeRecord(item, out var itemChanged);
            if (itemChanged) { anyChanged = true; }
            if (byId.TryGetValue(norm.Id.Key, out var existing))
            {
                anyChanged = true;
                if ((!existing.Enabled && norm.Enabled) || norm.InstalledAt >= existing.InstalledAt) { byId[norm.Id.Key] = norm; }
            }
            else { byId[norm.Id.Key] = norm; }
        }
        changed = anyChanged || byId.Count != raw.Length;
        return [.. byId.Values.OrderBy(static r => r.Id.Key, StringComparer.Ordinal)];
    }

    private static bool Same(Installation l, Installation r)
        => l.Kind == r.Kind && l.Version == r.Version && l.Digest == r.Digest && l.CasHash == r.CasHash
           && l.Enabled == r.Enabled && l.Consent == r.Consent && l.Name == r.Name && l.Source == r.Source;
}
