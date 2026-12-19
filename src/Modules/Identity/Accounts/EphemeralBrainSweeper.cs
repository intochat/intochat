using DigitalBrain.Brains;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Identity.Local.Directory;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.Identity.Accounts;

internal sealed partial class EphemeralBrainRegistry
{
    public void Touch(string brainScopeId)
    {
        if (string.IsNullOrWhiteSpace(brainScopeId)) { return; }
        var now = _clock.GetUtcNow();
        lock (_gate) { if (_records.TryGetValue(brainScopeId, out var rec)) { rec.LastActivityAt = now; } }
    }

    public bool TryConsumeTurn(string brainScopeId, out int remainingTurns)
    {
        if (string.IsNullOrWhiteSpace(brainScopeId)) { remainingTurns = int.MaxValue; return true; }
        var now = _clock.GetUtcNow();
        lock (_gate)
        {
            if (!_records.TryGetValue(brainScopeId, out var rec)) { remainingTurns = int.MaxValue; return true; }
            rec.LastActivityAt = now;
            if (rec.TurnsUsed >= rec.Residency.MaxTrialTurns) { remainingTurns = 0; return false; }
            rec.TurnsUsed++;
            remainingTurns = Math.Max(0, rec.Residency.MaxTrialTurns - rec.TurnsUsed);
            return true;
        }
    }

    public int GetTurnsUsed(string brainScopeId)
    {
        if (string.IsNullOrWhiteSpace(brainScopeId)) { return 0; }
        lock (_gate) { return _records.TryGetValue(brainScopeId, out var rec) ? rec.TurnsUsed : 0; }
    }

    public bool TryBeginClaim(string brainScopeId)
    {
        if (string.IsNullOrWhiteSpace(brainScopeId)) { return false; }
        var now = _clock.GetUtcNow();
        lock (_gate)
        {
            if (!_records.TryGetValue(brainScopeId, out var rec) || rec.Claiming || now - rec.LastActivityAt >= rec.Residency.IdleTtl) { return false; }
            rec.Claiming = true;
            rec.LastActivityAt = now;
            return true;
        }
    }

    public void EndClaim(string brainScopeId)
    {
        if (string.IsNullOrWhiteSpace(brainScopeId)) { return; }
        lock (_gate) { if (_records.TryGetValue(brainScopeId, out var rec)) { rec.Claiming = false; } }
    }

    public void MarkPromoted(string brainScopeId, string ownerPrincipalId)
    {
        if (string.IsNullOrWhiteSpace(brainScopeId)) { return; }
        lock (_gate) { _records.Remove(brainScopeId); }
    }

    public async Task<int> SweepAsync(CancellationToken ct = default)
    {
        var opts = _options.Value;
        var now = _clock.GetUtcNow();
        var backingStorage = Storage;
        List<string> evicted = [];
        lock (_gate)
        {
            List<string>? evictRef = evicted;
            EvictExpiredLocked(now, ref evictRef);
            EvictOverCapLocked(Math.Max(1, opts.MaxActiveBrains), ref evictRef);
            EvictOverMemoryBudgetLocked(backingStorage, opts.TotalMemoryBudgetBytes, evicted);
        }

        foreach (var id in evicted)
        {
            _mirror?.Remove(id);
            if (backingStorage is not null) { await backingStorage.EvictAsync(id, ct).ConfigureAwait(false); }
        }

        return evicted.Count;
    }

    private void EvictOverMemoryBudgetLocked(IBrainResidencyStorage? backingStorage, long totalBudgetBytes, List<string> evicted)
    {
        if (backingStorage is null || totalBudgetBytes <= 0 || _records.Count == 0) { return; }
        var ordered = _records.Values.OrderBy(r => r.LastActivityAt).ToList();
        long total = 0;
        var sizes = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var rec in ordered)
        {
            var bytes = backingStorage.GetMemoryUsedBytes(rec.BrainId);
            sizes[rec.BrainId] = bytes;
            total += bytes;
        }

        foreach (var rec in ordered)
        {
            if (total <= totalBudgetBytes) { break; }
            if (rec.Claiming) { continue; }
            _records.Remove(rec.BrainId);
            evicted.Add(rec.BrainId);
            total -= sizes[rec.BrainId];
        }
    }
}

internal sealed class EphemeralBrainRecord(
    string brainScopeId,
    BrainResidency.Ephemeral residency,
    Account account,
    Member owner,
    DateTimeOffset createdAt,
    List<Grant> grants)
{
    public string BrainId { get; } = brainScopeId;
    public BrainResidency.Ephemeral Residency { get; } = residency;
    public Account Account { get; } = account;
    public Member Owner { get; } = owner;
    public DateTimeOffset CreatedAt { get; } = createdAt;
    public DateTimeOffset LastActivityAt { get; set; } = createdAt;
    public int TurnsUsed { get; set; }
    public bool Claiming { get; set; }
    public List<Grant> Grants { get; } = grants;

    public DirectoryBrainSnapshot ToAuthorityRow() => new()
    {
        BrainId = BrainId,
        AccountId = Account.AccountId,
        Members = [Owner],
        Grants = [.. Grants],
        OwnerProvisioned = true,
        Kind = BrainKind.Personal,
    };
}

internal sealed class EphemeralBrainSweeper(
    EphemeralBrainRegistry registry,
    IOptions<EphemeralBrainOptions> options,
    ILogger<EphemeralBrainSweeper> logger,
    TimeProvider? clock = null) : BackgroundService
{
    private static readonly Action<ILogger, int, Exception?> EvictedBrains =
        LoggerMessage.Define<int>(LogLevel.Information, new EventId(1, nameof(EvictedBrains)), "Evicted {Count} expired or over-budget ephemeral brains from RAM.");

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = options.Value.SweepInterval;
        if (interval <= TimeSpan.Zero) { interval = TimeSpan.FromMinutes(1); }
        using var timer = new PeriodicTimer(interval, clock ?? TimeProvider.System);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (!await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false)) { break; }
                var count = await registry.SweepAsync(stoppingToken).ConfigureAwait(false);
                if (count > 0) { EvictedBrains(logger, count, null); }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception error) { logger.LogWarning(error, "Ephemeral brain sweep encountered an error."); }
        }
    }
}
