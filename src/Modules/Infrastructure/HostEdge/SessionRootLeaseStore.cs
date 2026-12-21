using DigitalBrain.Access;
using DigitalBrain.Capabilities.Storage.Confinement;
using IntoChat.OS.Modules.Infrastructure.Workspace;
using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.Modules.Infrastructure.HostEdge;

public sealed class SessionRootLeaseStore(
    EdgeAuthority? edge = null,
    TimeProvider? timeProvider = null,
    IConfiguration? configuration = null) : ISessionRootLease
{
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    private readonly Lock _lock = new();
    private readonly Dictionary<SessionKey, List<SessionRootLeaseEntry>> _leases = [];

    public Task GrantOnceAsync(string brainId, string conversationId, string path, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        EnsureAuthorizedCaller();
        AddLease(brainId, conversationId, path, readOnly: true, singleUse: true);
        return Task.CompletedTask;
    }

    public Task GrantSessionAsync(string brainId, string conversationId, string path, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        EnsureAuthorizedCaller();
        AddLease(brainId, conversationId, path, readOnly: false, singleUse: false);
        return Task.CompletedTask;
    }

    public bool HasActiveLease(string brainId, string conversationId, string path, bool writeAccess = false)
    {
        if (string.IsNullOrWhiteSpace(brainId)
            || string.IsNullOrWhiteSpace(conversationId)
            || !TryNormalizeTarget(path, out var normalizedTarget))
        {
            return false;
        }

        var key = new SessionKey(brainId.Trim(), conversationId.Trim());
        lock (_lock)
        {
            return _leases.TryGetValue(key, out var entries)
                && entries.Any(entry =>
                    (!writeAccess || !entry.ReadOnly)
                    && PathConfinement.IsInside(normalizedTarget, entry.RootPath, PathConfinement.Current));
        }
    }

    public IReadOnlyList<string> GetActiveRoots(string brainId, string conversationId)
        => GetFilteredRoots(brainId, conversationId, writableOnly: false);

    public IReadOnlyList<string> GetWritableRoots(string brainId, string conversationId)
        => GetFilteredRoots(brainId, conversationId, writableOnly: true);

    public bool TryConsumeOnceLease(string brainId, string conversationId, string path)
    {
        if (string.IsNullOrWhiteSpace(brainId)
            || string.IsNullOrWhiteSpace(conversationId)
            || !TryNormalizeTarget(path, out var normalizedTarget))
        {
            return false;
        }

        var key = new SessionKey(brainId.Trim(), conversationId.Trim());
        lock (_lock)
        {
            if (!_leases.TryGetValue(key, out var entries)) { return false; }
            var index = entries.FindIndex(entry =>
                entry.SingleUse && PathConfinement.IsInside(normalizedTarget, entry.RootPath, PathConfinement.Current));
            if (index < 0) { return false; }
            entries.RemoveAt(index);
            if (entries.Count == 0) { _ = _leases.Remove(key); }
            return true;
        }
    }

    public Task RevokeSessionLeasesAsync(string brainId, string conversationId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        EnsureAuthorizedCaller();
        if (string.IsNullOrWhiteSpace(brainId) || string.IsNullOrWhiteSpace(conversationId))
        {
            return Task.CompletedTask;
        }

        var key = new SessionKey(brainId.Trim(), conversationId.Trim());
        lock (_lock)
        {
            _ = _leases.Remove(key);
        }

        return Task.CompletedTask;
    }

    private IReadOnlyList<string> GetFilteredRoots(string brainId, string conversationId, bool writableOnly)
    {
        if (string.IsNullOrWhiteSpace(brainId) || string.IsNullOrWhiteSpace(conversationId))
        {
            return [];
        }

        var key = new SessionKey(brainId.Trim(), conversationId.Trim());
        lock (_lock)
        {
            if (!_leases.TryGetValue(key, out var entries) || entries.Count == 0)
            {
                return [];
            }

            var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
            return [.. entries.Where(e => !writableOnly || !e.ReadOnly).Select(static e => e.RootPath).Distinct(comparer)];
        }
    }

    private void AddLease(string brainId, string conversationId, string path, bool readOnly, bool singleUse)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        ArgumentException.ThrowIfNullOrWhiteSpace(conversationId);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var normalized = HostEdgeStatePaths.ResolveConfined([PathConfinement.Normalize(path)], path, configuration);
        var rootPath = File.Exists(normalized) ? Path.GetDirectoryName(normalized) ?? normalized : normalized;
        var entry = new SessionRootLeaseEntry(
            brainId.Trim(),
            conversationId.Trim(),
            rootPath,
            readOnly,
            singleUse,
            _timeProvider.GetUtcNow());

        var key = new SessionKey(entry.BrainId, entry.ConversationId);
        lock (_lock)
        {
            if (!_leases.TryGetValue(key, out var entries))
            {
                entries = [];
                _leases[key] = entries;
            }

            ReplaceMatchingEntry(entries, entry);
        }
    }

    private static void ReplaceMatchingEntry(List<SessionRootLeaseEntry> entries, SessionRootLeaseEntry incoming)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        _ = entries.RemoveAll(existing =>
            string.Equals(existing.RootPath, incoming.RootPath, comparison)
            && existing.SingleUse == incoming.SingleUse);
        entries.Add(incoming);
    }

    private static bool TryNormalizeTarget(string path, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        try
        {
            normalized = PathConfinement.Normalize(path);
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or PathTooLongException or NotSupportedException)
        {
            return false;
        }
    }

    private void EnsureAuthorizedCaller()
    {
        if (edge is null)
        {
            return;
        }

        if (edge.Current is not { } caller)
        {
            throw new UnauthorizedAccessException("A kernel, module, or in-person owner caller is required to manage session root leases.");
        }

        if (caller.Actor is Actor.Agent)
        {
            throw new UnauthorizedAccessException("Agent callers cannot grant or revoke session root leases.");
        }

        var allowed = caller.Actor switch
        {
            Actor.Kernel or Actor.Module => true,
            Actor.Person => caller.IsOwnerPresent,
            _ => false,
        };
        if (!allowed)
        {
            throw new UnauthorizedAccessException("Only an in-person owner, module, or kernel caller may manage session root leases.");
        }
    }

    private readonly record struct SessionKey(string BrainId, string ConversationId);
}
