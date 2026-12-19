using System.Collections.Concurrent;
using IntoChat.OS.Modules.Apps.DevBox;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Workspace.DevBox;

internal sealed record TrackedCompartmentSlot(
    string Holder,
    string ScopeKey,
    string ProjectSlugOrPath,
    string SlotId,
    string WorkspacePath,
    CompartmentSlotState State,
    DateTimeOffset LastUsedAt);

internal sealed class OrchestratedSlotIdleTracker
{
    public static readonly TimeSpan DefaultIdleParkTimeout = TimeSpan.FromMinutes(3);

    private readonly ICompartmentSlotPool _slotPool;
    private readonly TimeProvider _clock;
    private readonly TimeSpan _idleParkTimeout;
    private readonly ILogger? _logger;
    private readonly SlotProxyAuthBridge? _proxyBridge;
    private readonly ConcurrentDictionary<(string Holder, string ScopeKey), TrackedCompartmentSlot> _slots = new();

    public OrchestratedSlotIdleTracker(
        ICompartmentSlotPool slotPool,
        IConfiguration? configuration = null,
        TimeProvider? clock = null,
        ILogger<OrchestratedSlotIdleTracker>? logger = null,
        SlotProxyAuthBridge? proxyBridge = null)
    {
        _slotPool = slotPool ?? throw new ArgumentNullException(nameof(slotPool));
        _clock = clock ?? TimeProvider.System;
        _logger = logger;
        _proxyBridge = proxyBridge;
        var configuredSec = configuration?["IntoChatOS:DevContainers:IdleParkSeconds"];
        _idleParkTimeout = int.TryParse(configuredSec, out var sec) && sec > 0 ? TimeSpan.FromSeconds(sec) : DefaultIdleParkTimeout;
    }

    public TimeSpan IdleParkTimeout => _idleParkTimeout;

    public bool TryGetTracked(string holder, string scopeKey, out TrackedCompartmentSlot? slot)
        => _slots.TryGetValue((DevContainerSlotPoolClient.NormalizeBrainHolder(holder), scopeKey), out slot);

    public async Task<TrackedCompartmentSlot> EnsureActiveSlotAsync(
        string holder, string scopeKey, string projectSlugOrPath, string? branchName = null, string? explicitSlotId = null, CancellationToken ct = default)
    {
        var normalizedHolder = DevContainerSlotPoolClient.NormalizeBrainHolder(holder);
        var normalizedScope = string.IsNullOrWhiteSpace(scopeKey) ? "main" : scopeKey.Trim();
        var normalizedProject = string.IsNullOrWhiteSpace(projectSlugOrPath) ? "intochat" : projectSlugOrPath.Trim();
        var key = (normalizedHolder, normalizedScope);
        var now = _clock.GetUtcNow();
        if (!string.IsNullOrWhiteSpace(explicitSlotId))
        {
            return await ResumeExplicitSlotAsync(key, normalizedHolder, normalizedScope, normalizedProject, explicitSlotId.Trim(), now, ct).ConfigureAwait(false);
        }
        if (_slots.TryGetValue(key, out var existing))
        {
            if (existing.State == CompartmentSlotState.Parked)
            {
                var resumed = await _slotPool.ResumeAsync(normalizedHolder, existing.SlotId, ct).ConfigureAwait(false);
                return _slots[key] = existing with { State = resumed.State, WorkspacePath = resumed.WorkspacePath, LastUsedAt = now };
            }
            if (existing.State == CompartmentSlotState.Active) { return _slots[key] = existing with { LastUsedAt = now }; }
        }
        return await AcquireFreshSlotAsync(key, normalizedHolder, normalizedScope, normalizedProject, branchName, now, ct).ConfigureAwait(false);
    }

    private async Task<TrackedCompartmentSlot> ResumeExplicitSlotAsync(
        (string Holder, string ScopeKey) key, string holder, string scope, string project, string slotId, DateTimeOffset now, CancellationToken ct)
    {
        var resumed = await _slotPool.ResumeAsync(holder, slotId, ct).ConfigureAwait(false);
        var tracked = new TrackedCompartmentSlot(holder, scope, project, resumed.SlotId, resumed.WorkspacePath, resumed.State, now);
        _slots[key] = tracked;
        return tracked;
    }

    private async Task<TrackedCompartmentSlot> AcquireFreshSlotAsync(
        (string Holder, string ScopeKey) key, string holder, string scope, string project, string? branchName, DateTimeOffset now, CancellationToken ct)
    {
        var acquired = await _slotPool.AcquireAsync(holder, project, branchName, extraAllowedHosts: null, ct).ConfigureAwait(false);
        if (_proxyBridge is not null)
        {
            _ = await _proxyBridge.PrepareSlotOnAcquireAsync(acquired.SlotId, project, ct).ConfigureAwait(false);
        }
        var tracked = new TrackedCompartmentSlot(holder, scope, project, acquired.SlotId, acquired.WorkspacePath, acquired.State, now);
        _slots[key] = tracked;
        return tracked;
    }

    public void Touch(string holder, string scopeKey)
    {
        var key = (DevContainerSlotPoolClient.NormalizeBrainHolder(holder), string.IsNullOrWhiteSpace(scopeKey) ? "main" : scopeKey.Trim());
        if (_slots.TryGetValue(key, out var existing)) { _slots[key] = existing with { LastUsedAt = _clock.GetUtcNow() }; }
    }

    public async Task<CompartmentSlotLease?> ParkSlotAsync(string holder, string scopeKey, string? slotId = null, CancellationToken ct = default)
    {
        var normalizedHolder = DevContainerSlotPoolClient.NormalizeBrainHolder(holder);
        var key = (normalizedHolder, string.IsNullOrWhiteSpace(scopeKey) ? "main" : scopeKey.Trim());
        var targetSlotId = !string.IsNullOrWhiteSpace(slotId) ? slotId : _slots.TryGetValue(key, out var tracked) ? tracked.SlotId : null;
        if (string.IsNullOrWhiteSpace(targetSlotId)) { return null; }
        var parked = await _slotPool.ParkAsync(normalizedHolder, targetSlotId, ct).ConfigureAwait(false);
        if (_slots.TryGetValue(key, out var existing)) { _slots[key] = existing with { State = parked.State, LastUsedAt = _clock.GetUtcNow() }; }
        return parked;
    }

    public async Task<bool> ReleaseSlotAsync(string holder, string scopeKey, string? slotId = null, CancellationToken ct = default)
    {
        var normalizedHolder = DevContainerSlotPoolClient.NormalizeBrainHolder(holder);
        var key = (normalizedHolder, string.IsNullOrWhiteSpace(scopeKey) ? "main" : scopeKey.Trim());
        var targetSlotId = _slots.TryRemove(key, out var removed) && string.IsNullOrWhiteSpace(slotId) ? removed.SlotId : slotId;
        if (string.IsNullOrWhiteSpace(targetSlotId)) { return false; }
        await _slotPool.ReleaseAsync(normalizedHolder, targetSlotId, ct).ConfigureAwait(false);
        _proxyBridge?.RevokeSlotProxyToken(targetSlotId);
        return true;
    }

    public async Task<int> SweepIdleSlotsAsync(CancellationToken ct = default)
    {
        var now = _clock.GetUtcNow();
        var parkedCount = 0;
        foreach (var kvp in _slots.ToArray())
        {
            ct.ThrowIfCancellationRequested();
            var entry = kvp.Value;
            if (entry.State != CompartmentSlotState.Active || now - entry.LastUsedAt < _idleParkTimeout) { continue; }
            try
            {
                var parked = await _slotPool.ParkAsync(entry.Holder, entry.SlotId, ct).ConfigureAwait(false);
                _slots[kvp.Key] = entry with { State = parked.State };
                parkedCount++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger?.LogWarning(ex, "Failed auto-parking idle compartment slot {SlotId} for holder {Holder}.", entry.SlotId, entry.Holder);
            }
        }
        return parkedCount;
    }
}
