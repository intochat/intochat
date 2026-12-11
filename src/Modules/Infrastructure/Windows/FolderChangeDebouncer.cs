using System.Collections.Concurrent;
using IntoChat.Sdk;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Microsoft.Windows;

/// <summary>
/// Pure time-driven debouncer that collapses rapid filesystem events per <c>(brain, slot, relativePath)</c>
/// into a single <see cref="FileChanged"/> signal once the debounce window elapses.
/// </summary>
internal sealed class FolderChangeDebouncer
{
    private readonly ConcurrentDictionary<string, PendingChange> _pending = new(StringComparer.Ordinal);
    private readonly TimeProvider _clock;
    private readonly TimeSpan _debounce;
    private readonly Func<string, FileChanged, CancellationToken, Task> _publish;
    private readonly ILogger _logger;

    public FolderChangeDebouncer(
        TimeProvider clock,
        TimeSpan debounce,
        Func<string, FileChanged, CancellationToken, Task> publish,
        ILogger? logger = null)
    {
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _debounce = debounce;
        _publish = publish ?? throw new ArgumentNullException(nameof(publish));
        _logger = logger ?? NullLogger<FolderChangeDebouncer>.Instance;
    }

    public void Record(string brainId, string slot, string fullPath, string relativePath, string kind)
    {
        var now = _clock.GetUtcNow();
        var pendingKey = $"{brainId}\0{slot}\0{relativePath}";
        _pending.AddOrUpdate(
            pendingKey,
            _ => new PendingChange(brainId, slot, fullPath, relativePath, kind, now),
            (_, existing) =>
            {
                var mergedKind = (existing.Kind, kind) switch
                {
                    ("Created", "Changed") => "Created",
                    _ => kind,
                };
                return existing with { FullPath = fullPath, Kind = mergedKind, LastSeenUtc = now };
            });
    }

    public async Task FlushDueAsync(CancellationToken cancellationToken)
    {
        var now = _clock.GetUtcNow();
        foreach (var (key, item) in _pending.ToArray())
        {
            if (now - item.LastSeenUtc < _debounce ||
                !_pending.TryRemove(new KeyValuePair<string, PendingChange>(key, item)))
            {
                continue;
            }

            var signal = new FileChanged(
                item.Slot,
                item.Kind,
                item.RelativePath,
                ReadSizeSafely(item),
                now);

            try
            {
                await _publish(item.BrainId, signal, cancellationToken).ConfigureAwait(false);
            }
#pragma warning disable CA1031 // Watcher background loop must survive a transient brain publish failure
            catch (Exception error) when (error is not OperationCanceledException)
#pragma warning restore CA1031
            {
                _logger.LogWarning(error, "Failed to publish FileChanged for brain '{BrainId}', slot '{Slot}', path '{Path}'.", item.BrainId, item.Slot, item.RelativePath);
            }
        }
    }

    public void Clear() => _pending.Clear();

    private long ReadSizeSafely(PendingChange item)
    {
        if (string.Equals(item.Kind, "Deleted", StringComparison.Ordinal))
        {
            return 0L;
        }

        try
        {
            var info = new FileInfo(item.FullPath);
            return info.Exists ? info.Length : 0L;
        }
        catch (IOException error)
        {
            _logger.LogDebug(error, "Could not read file size for '{Path}'.", item.FullPath);
            return 0L;
        }
        catch (UnauthorizedAccessException error)
        {
            _logger.LogDebug(error, "Could not access file size for '{Path}'.", item.FullPath);
            return 0L;
        }
    }

    private sealed record PendingChange(
        string BrainId,
        string Slot,
        string FullPath,
        string RelativePath,
        string Kind,
        DateTimeOffset LastSeenUtc);
}
