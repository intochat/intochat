using System.Collections.Concurrent;
using IntoChat.Sdk;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Microsoft.Windows;

internal sealed partial class FolderChangeDebouncer
{
    private const int MaxPendingEntries = 4096;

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
        if (_pending.Count >= MaxPendingEntries && !_pending.ContainsKey(pendingKey))
        {
            if (_pending.Keys.FirstOrDefault() is { } oldest) { _pending.TryRemove(oldest, out _); }
        }
        _pending.AddOrUpdate(
            pendingKey,
            _ => new PendingChange(brainId, slot, fullPath, relativePath, kind, now),
            (_, existing) =>
            {
                var mergedKind = (existing.Kind, kind) is ("Created", "Changed") ? "Created" : kind;
                return existing with { FullPath = fullPath, Kind = mergedKind, LastSeenUtc = now };
            });
    }

    public async Task FlushDueAsync(CancellationToken cancellationToken)
    {
        var now = _clock.GetUtcNow();
        foreach (var (key, item) in _pending.ToArray())
        {
            if (now - item.LastSeenUtc < _debounce || !_pending.TryRemove(new KeyValuePair<string, PendingChange>(key, item)))
            {
                continue;
            }
            var signal = new FileChanged(item.Slot, item.Kind, item.RelativePath, ReadSizeSafely(item), now);
            await PublishSafelyAsync(item, signal, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task PublishSafelyAsync(PendingChange item, FileChanged signal, CancellationToken ct)
    {
        try
        {
            await _publish(item.BrainId, signal, ct).ConfigureAwait(false);
        }
        catch (Exception error) when (error is InvalidOperationException or TimeoutException or IOException or UnauthorizedAccessException or DigitalBrain.Errors.ServiceUnavailableException)
        {
            WarnPublishFailed(_logger, item.BrainId, item.Slot, item.RelativePath, error);
        }
    }

    public void Clear() => _pending.Clear();

    private long ReadSizeSafely(PendingChange item)
    {
        if (string.Equals(item.Kind, "Deleted", StringComparison.Ordinal)) { return 0L; }
        try
        {
            var info = new FileInfo(item.FullPath);
            return info.Exists ? info.Length : 0L;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            DebugFileSizeFailed(_logger, item.FullPath, error);
            return 0L;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to publish FileChanged for brain '{BrainId}', slot '{Slot}', path '{Path}'.")]
    private static partial void WarnPublishFailed(ILogger logger, string brainId, string slot, string path, Exception exception);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Could not read file size for '{Path}'.")]
    private static partial void DebugFileSizeFailed(ILogger logger, string path, Exception exception);

    private sealed record PendingChange(string BrainId, string Slot, string FullPath, string RelativePath, string Kind, DateTimeOffset LastSeenUtc);
}
