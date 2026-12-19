using System.Security.Cryptography;
using DigitalBrain.Brains;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Identity.Local.Directory;
using IntoChat.OS.Modules.Identity.Authority;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.Identity.Accounts;

internal sealed partial class EphemeralBrainRegistry : IBrainResidencyRegistry
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, EphemeralBrainRecord> _records = new(StringComparer.Ordinal);
    private readonly TimeProvider _clock;
    private readonly IOptions<EphemeralBrainOptions> _options;
    private readonly Func<IBrainResidencyStorage?> _storageAccessor;
    private readonly AuthorityMirror? _mirror;

    private IBrainResidencyStorage? Storage => _storageAccessor();

    public EphemeralBrainRegistry(
        TimeProvider clock,
        IOptions<EphemeralBrainOptions> options,
        IBrainResidencyStorage? storage = null,
        AuthorityMirror? mirror = null)
        : this(clock, options, () => storage, mirror)
    {
    }

    internal EphemeralBrainRegistry(
        TimeProvider clock,
        IOptions<EphemeralBrainOptions> options,
        Func<IBrainResidencyStorage?> storageAccessor,
        AuthorityMirror? mirror = null)
    {
        _clock = clock;
        _options = options;
        _storageAccessor = storageAccessor;
        _mirror = mirror;
    }

    public int ActiveCount { get { lock (_gate) { return _records.Count; } } }

    public EphemeralBrainRecord Mint(string? brainScopeId = null, BrainResidency.Ephemeral? residency = null)
    {
        var opts = _options.Value;
        var effectiveResidency = residency ?? opts.ToResidency();
        var now = _clock.GetUtcNow();
        var (created, toEvict) = MintUnderLock(brainScopeId, effectiveResidency, opts, now);
        EvictRemovedBrains(toEvict);
        return created;
    }

    private (EphemeralBrainRecord Record, List<string>? ToEvict) MintUnderLock(
        string? brainScopeId, BrainResidency.Ephemeral effectiveResidency, EphemeralBrainOptions opts, DateTimeOffset now)
    {
        List<string>? toEvict = null;
        lock (_gate)
        {
            if (TryTouchExistingLocked(brainScopeId, now, ref toEvict) is { } existing) { return (existing, toEvict); }

            EvictExpiredLocked(now, ref toEvict);
            EvictOverCapLocked(Math.Max(1, opts.MaxActiveBrains), ref toEvict);

            var idToUse = string.IsNullOrWhiteSpace(brainScopeId)
                ? GuestSurface.BrainPrefix + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16))
                : brainScopeId;
            if (!GuestSurface.IsGuestPrincipal(idToUse))
            {
                throw new ArgumentException($"Ephemeral brain ids must start with '{GuestSurface.BrainPrefix}'.", nameof(brainScopeId));
            }

            var created = CreateRecord(idToUse, effectiveResidency, now);
            _records[idToUse] = created;
            _mirror?.Publish(idToUse, created.ToAuthorityRow());
            return (created, toEvict);
        }
    }

    private EphemeralBrainRecord? TryTouchExistingLocked(string? brainScopeId, DateTimeOffset now, ref List<string>? toEvict)
    {
        if (string.IsNullOrWhiteSpace(brainScopeId) || !_records.TryGetValue(brainScopeId, out var existing)) { return null; }
        if (existing.Claiming || now - existing.LastActivityAt < existing.Residency.IdleTtl)
        {
            existing.LastActivityAt = now;
            return existing;
        }

        _records.Remove(brainScopeId);
        (toEvict ??= []).Add(brainScopeId);
        return null;
    }

    private void EvictExpiredLocked(DateTimeOffset now, ref List<string>? toEvict)
    {
        foreach (var (id, rec) in _records.ToArray())
        {
            if (!rec.Claiming && now - rec.LastActivityAt >= rec.Residency.IdleTtl)
            {
                _records.Remove(id);
                (toEvict ??= []).Add(id);
            }
        }
    }

    private void EvictOverCapLocked(int maxActive, ref List<string>? toEvict)
    {
        while (_records.Count >= maxActive)
        {
            var lru = _records.Values.Where(r => !r.Claiming).OrderBy(r => r.LastActivityAt).FirstOrDefault();
            if (lru is null) { break; }
            _records.Remove(lru.BrainId);
            (toEvict ??= []).Add(lru.BrainId);
        }
    }

    private static EphemeralBrainRecord CreateRecord(string idToUse, BrainResidency.Ephemeral effectiveResidency, DateTimeOffset now)
    {
        var member = new Member { PrincipalId = idToUse, AccountId = idToUse, BrainId = idToUse, DisplayName = "Guest", Role = MemberRole.Owner, JoinedAt = now };
        var account = new Account { AccountId = idToUse, OwnerPrincipalId = idToUse, Name = "Guest", CreatedAt = now };
        List<Grant> initialGrants =
        [
            Grant.Tuple($"brain:{idToUse}", $"app:{GuestSurface.AppId}", "*", GrantRelations.Run),
            Grant.Tuple($"brain:{idToUse}", $"app:{GuestSurface.AppId}", "*", GrantRelations.View),
        ];
        return new EphemeralBrainRecord(idToUse, effectiveResidency, account, member, now, initialGrants);
    }

    private void EvictRemovedBrains(List<string>? toEvict)
    {
        if (toEvict is null) { return; }
        var backingStorage = Storage;
        foreach (var evictedId in toEvict)
        {
            _mirror?.Remove(evictedId);
            if (backingStorage is not null) { _ = backingStorage.EvictAsync(evictedId, CancellationToken.None); }
        }
    }

    public bool Contains(string brainScopeId)
    {
        if (string.IsNullOrWhiteSpace(brainScopeId)) { return false; }
        var now = _clock.GetUtcNow();
        lock (_gate)
        {
            return _records.TryGetValue(brainScopeId, out var rec) && (rec.Claiming || now - rec.LastActivityAt < rec.Residency.IdleTtl);
        }
    }

    public bool TryGet(string brainScopeId, out EphemeralBrainRecord record)
    {
        if (string.IsNullOrWhiteSpace(brainScopeId)) { record = null!; return false; }
        var now = _clock.GetUtcNow();
        lock (_gate)
        {
            if (_records.TryGetValue(brainScopeId, out var rec) && (rec.Claiming || now - rec.LastActivityAt < rec.Residency.IdleTtl))
            {
                record = rec;
                return true;
            }
        }

        record = null!;
        return false;
    }

    public bool TryGetAuthorityRow(string brainScopeId, out DirectoryBrainSnapshot row)
    {
        if (string.IsNullOrWhiteSpace(brainScopeId)) { row = null!; return false; }
        var now = _clock.GetUtcNow();
        lock (_gate)
        {
            if (_records.TryGetValue(brainScopeId, out var rec) && (rec.Claiming || now - rec.LastActivityAt < rec.Residency.IdleTtl))
            {
                rec.LastActivityAt = now;
                row = rec.ToAuthorityRow();
                return true;
            }
        }

        row = null!;
        return false;
    }

    public Grant[] SnapshotCarriedGrants(string brainScopeId)
    {
        lock (_gate)
        {
            return _records.TryGetValue(brainScopeId, out var rec)
                ? [.. rec.Grants.Where(g => !string.Equals(Grant.Normalize(g).Grantee, $"app:{GuestSurface.AppId}", StringComparison.Ordinal))]
                : [];
        }
    }

    public bool TryGetResidency(string brainScopeId, out BrainResidency residency)
    {
        if (TryGetEphemeral(brainScopeId, out var ephemeral)) { residency = ephemeral; return true; }
        residency = null!;
        return false;
    }

    public bool TryGetEphemeral(string brainScopeId, out BrainResidency.Ephemeral residency)
    {
        if (TryGet(brainScopeId, out var rec)) { residency = rec.Residency; return true; }
        residency = null!;
        return false;
    }

    public BrainResidencySnapshot GetSnapshot(string brainScopeId)
    {
        if (string.IsNullOrWhiteSpace(brainScopeId)) { return BrainResidencySnapshot.Persistent(); }
        var now = _clock.GetUtcNow();
        var backingStorage = Storage;
        lock (_gate)
        {
            if (_records.TryGetValue(brainScopeId, out var rec))
            {
                var remainingTtl = rec.Residency.IdleTtl - (now - rec.LastActivityAt);
                var ttlSeconds = Math.Max(0L, (long)Math.Ceiling(remainingTtl.TotalSeconds));
                var remainingTurns = Math.Max(0, rec.Residency.MaxTrialTurns - rec.TurnsUsed);
                return new BrainResidencySnapshot(true, ttlSeconds, remainingTurns, backingStorage?.GetMemoryUsedBytes(brainScopeId) ?? 0, rec.Residency.MaxMemoryBytes);
            }
        }

        return BrainResidencySnapshot.Persistent(memoryUsedBytes: backingStorage?.GetMemoryUsedBytes(brainScopeId) ?? 0);
    }
}
