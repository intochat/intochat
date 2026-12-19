using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Microsoft.Roslyn;

internal sealed class SolutionFileWatcher(WorkspaceEngine workspace, TimeProvider clock, ILogger<SolutionFileWatcher> logger) : IDisposable
{
    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(200);
    private static readonly string[] IgnoredSegments = ["/bin/", "/obj/", "/.git/", "/artifacts/", "/node_modules/"];
    private readonly ConcurrentDictionary<string, DateTimeOffset> _pending = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock _gate = new();
    private FileSystemWatcher? _watcher;
    private CancellationTokenSource? _loop;
    private string? _directory;
    private bool _disposed;

    public static bool IsIgnored(string path)
    {
        var normalized = path.Replace('\\', '/');
        return IgnoredSegments.Any(segment => normalized.Contains(segment, StringComparison.OrdinalIgnoreCase));
    }

    public void Start(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        lock (_gate)
        {
            if (_disposed || string.Equals(_directory, directory, StringComparison.OrdinalIgnoreCase) || !Directory.Exists(directory))
            {
                return;
            }

            StopCore();
            _directory = directory;
            _watcher = CreateWatcher(directory);
            _loop = new CancellationTokenSource();
            _ = DrainAsync(_loop.Token);
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            StopCore();
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            StopCore();
        }
    }

    private FileSystemWatcher CreateWatcher(string directory)
    {
        var watcher = new FileSystemWatcher(directory)
        {
            IncludeSubdirectories = true,
            InternalBufferSize = 64 * 1024,
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName,
        };
        watcher.Changed += (_, args) => Enqueue(args.FullPath);
        watcher.Created += (_, args) => Enqueue(args.FullPath);
        watcher.Renamed += (_, args) =>
        {
            Enqueue(args.OldFullPath);
            Enqueue(args.FullPath);
        };
        watcher.Error += (_, args) =>
        {
            var error = args.GetException();
            logger.LogWarning(error, "The file watcher for {Directory} reported an error.", directory);
            workspace.MarkReloadNeeded("watcher: " + error.Message);
        };
        watcher.EnableRaisingEvents = true;
        return watcher;
    }

    private void Enqueue(string path)
    {
        if (IsIgnored(path))
        {
            return;
        }

        if (Path.GetExtension(path) is ".cs" or ".csproj" or ".props" or ".targets" or ".slnx" or ".sln")
        {
            _pending[path] = clock.GetUtcNow();
        }
    }

    private async Task DrainAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(Settle, clock);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                await DrainPendingBatchAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException ex)
        {
            logger.LogDebug(ex, "Solution file watcher stopped.");
        }
    }

    private async Task DrainPendingBatchAsync(CancellationToken cancellationToken)
    {
        if (_pending.IsEmpty)
        {
            return;
        }

        foreach (var (path, seen) in _pending.ToArray())
        {
            if (clock.GetUtcNow() - seen < Settle || !_pending.TryRemove(new KeyValuePair<string, DateTimeOffset>(path, seen)))
            {
                continue;
            }

            try
            {
                await ApplyAsync(path, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                logger.LogWarning(error, "Could not process {Path}; the watcher continues.", path);
            }
        }
    }

    private async Task ApplyAsync(string path, CancellationToken cancellationToken)
    {
        if (!string.Equals(Path.GetExtension(path), ".cs", StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
        {
            workspace.MarkReloadNeeded(path);
            return;
        }

        try
        {
            var text = await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
            if (!await workspace.FoldAsync(path.Replace('\\', '/'), text, cancellationToken).ConfigureAwait(false))
            {
                logger.LogDebug("{Path} was not folded into the snapshot.", path);
            }
        }
        catch (Exception error) when (error is IOException or InvalidOperationException)
        {
            logger.LogDebug(error, "Could not read or fold {Path}.", path);
        }
    }

    private void StopCore()
    {
        _loop?.Cancel();
        _loop?.Dispose();
        _loop = null;
        _watcher?.Dispose();
        _watcher = null;
        _directory = null;
        _pending.Clear();
    }
}
