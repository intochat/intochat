using System.Collections.Concurrent;
using IntoChat.OS.Modules.Apps.DevBox;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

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
    private readonly ILogger _logger;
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
        _logger = (ILogger?)logger ?? NullLogger<OrchestratedSlotIdleTracker>.Instance;
        _proxyBridge = proxyBridge;

        var configuredSec = configuration?["IntoChatOS:DevContainers:IdleParkSeconds"];
        _idleParkTimeout = int.TryParse(configuredSec, out var sec) && sec > 0
            ? TimeSpan.FromSeconds(sec)
            : DefaultIdleParkTimeout;
    }

    public TimeSpan IdleParkTimeout => _idleParkTimeout;

    public bool TryGetTracked(string holder, string scopeKey, out TrackedCompartmentSlot? slot)
        => _slots.TryGetValue((DevContainerSlotPoolClient.NormalizeBrainHolder(holder), scopeKey), out slot);

    public async Task<TrackedCompartmentSlot> EnsureActiveSlotAsync(
        string holder,
        string scopeKey,
        string projectSlugOrPath,
        string? branchName = null,
        string? explicitSlotId = null,
        CancellationToken ct = default)
    {
        var normalizedHolder = DevContainerSlotPoolClient.NormalizeBrainHolder(holder);
        var normalizedScope = string.IsNullOrWhiteSpace(scopeKey) ? "main" : scopeKey.Trim();
        var normalizedProject = string.IsNullOrWhiteSpace(projectSlugOrPath)
            ? DevContainerSlotPoolClient.DefaultWorkspacePath
            : projectSlugOrPath.Trim();

        var key = (normalizedHolder, normalizedScope);
        var now = _clock.GetUtcNow();

        if (!string.IsNullOrWhiteSpace(explicitSlotId))
        {
            var slotId = explicitSlotId.Trim();
            if (_slots.TryGetValue(key, out var existingForSlot)
                && string.Equals(existingForSlot.SlotId, slotId, StringComparison.Ordinal))
            {
                if (existingForSlot.State == CompartmentSlotState.Parked)
                {
                    var resumed = await _slotPool.ResumeAsync(normalizedHolder, slotId, ct).ConfigureAwait(false);
                    var active = existingForSlot with
                    {
                        State = resumed.State,
                        WorkspacePath = resumed.WorkspacePath,
                        LastUsedAt = now,
                    };
                    _slots[key] = active;
                    return active;
                }

                var touched = existingForSlot with { LastUsedAt = now };
                _slots[key] = touched;
                return touched;
            }

            // Explicit slot ID exists (for instance after kernel rolling restart): resume it.
            var resumedExplicit = await _slotPool.ResumeAsync(normalizedHolder, slotId, ct).ConfigureAwait(false);
            if (_proxyBridge is not null)
            {
                _ = await _proxyBridge.PrepareSlotOnAcquireAsync(resumedExplicit.SlotId, normalizedProject, ct).ConfigureAwait(false);
            }
            var trackedExplicit = new TrackedCompartmentSlot(
                normalizedHolder,
                normalizedScope,
                normalizedProject,
                resumedExplicit.SlotId,
                resumedExplicit.WorkspacePath,
                resumedExplicit.State,
                now);
            _slots[key] = trackedExplicit;
            return trackedExplicit;
        }

        if (_slots.TryGetValue(key, out var existing))
        {
            if (existing.State == CompartmentSlotState.Parked)
            {
                var resumed = await _slotPool.ResumeAsync(normalizedHolder, existing.SlotId, ct).ConfigureAwait(false);
                var active = existing with
                {
                    State = resumed.State,
                    WorkspacePath = resumed.WorkspacePath,
                    LastUsedAt = now,
                };
                _slots[key] = active;
                return active;
            }

            if (existing.State == CompartmentSlotState.Active)
            {
                var touched = existing with { LastUsedAt = now };
                _slots[key] = touched;
                return touched;
            }
        }

        var acquired = await _slotPool.AcquireAsync(
            normalizedHolder,
            normalizedProject,
            branchName,
            extraAllowedHosts: null,
            ct).ConfigureAwait(false);
        if (_proxyBridge is not null)
        {
            _ = await _proxyBridge.PrepareSlotOnAcquireAsync(acquired.SlotId, normalizedProject, ct).ConfigureAwait(false);
        }

        var tracked = new TrackedCompartmentSlot(
            normalizedHolder,
            normalizedScope,
            normalizedProject,
            acquired.SlotId,
            acquired.WorkspacePath,
            acquired.State,
            now);
        _slots[key] = tracked;
        return tracked;
    }

    public void Touch(string holder, string scopeKey)
    {
        var normalizedHolder = DevContainerSlotPoolClient.NormalizeBrainHolder(holder);
        var normalizedScope = string.IsNullOrWhiteSpace(scopeKey) ? "main" : scopeKey.Trim();
        var key = (normalizedHolder, normalizedScope);
        if (_slots.TryGetValue(key, out var existing))
        {
            _slots[key] = existing with { LastUsedAt = _clock.GetUtcNow() };
        }
    }

    public async Task<CompartmentSlotLease?> ParkSlotAsync(string holder, string scopeKey, string? slotId = null, CancellationToken ct = default)
    {
        var normalizedHolder = DevContainerSlotPoolClient.NormalizeBrainHolder(holder);
        var normalizedScope = string.IsNullOrWhiteSpace(scopeKey) ? "main" : scopeKey.Trim();
        var key = (normalizedHolder, normalizedScope);

        var targetSlotId = slotId;
        if (string.IsNullOrWhiteSpace(targetSlotId) && _slots.TryGetValue(key, out var tracked))
        {
            targetSlotId = tracked.SlotId;
        }

        if (string.IsNullOrWhiteSpace(targetSlotId))
        {
            return null;
        }

        var parked = await _slotPool.ParkAsync(normalizedHolder, targetSlotId, ct).ConfigureAwait(false);
        if (_slots.TryGetValue(key, out var existing))
        {
            _slots[key] = existing with { State = parked.State, LastUsedAt = _clock.GetUtcNow() };
        }

        return parked;
    }

    public async Task<bool> ReleaseSlotAsync(string holder, string scopeKey, string? slotId = null, CancellationToken ct = default)
    {
        var normalizedHolder = DevContainerSlotPoolClient.NormalizeBrainHolder(holder);
        var normalizedScope = string.IsNullOrWhiteSpace(scopeKey) ? "main" : scopeKey.Trim();
        var key = (normalizedHolder, normalizedScope);

        var targetSlotId = slotId;
        if (_slots.TryRemove(key, out var removed) && string.IsNullOrWhiteSpace(targetSlotId))
        {
            targetSlotId = removed.SlotId;
        }

        if (string.IsNullOrWhiteSpace(targetSlotId))
        {
            return false;
        }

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
            if (entry.State != CompartmentSlotState.Active)
            {
                continue;
            }

            if (now - entry.LastUsedAt < _idleParkTimeout)
            {
                continue;
            }

            try
            {
                var parked = await _slotPool.ParkAsync(entry.Holder, entry.SlotId, ct).ConfigureAwait(false);
                _slots[kvp.Key] = entry with { State = parked.State };
                parkedCount++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Failed auto-parking idle compartment slot {SlotId} for holder {Holder}.", entry.SlotId, entry.Holder);
            }
        }

        return parkedCount;
    }
}
