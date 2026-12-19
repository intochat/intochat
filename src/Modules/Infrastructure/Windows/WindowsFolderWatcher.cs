using System.Collections.Concurrent;
using System.Threading.Channels;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Storage.Confinement;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.OS.Host.Primitives;
using IntoChat.Sdk;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Microsoft.Windows;

internal sealed partial class WindowsFolderWatcher : IHostedService, IDisposable
{
    private static readonly TimeSpan DefaultDebounce = TimeSpan.FromMilliseconds(250);
    private const int EventQueueCapacity = 2048;

    private readonly IServiceProvider? _services;
    private readonly Func<string, FileChanged, CancellationToken, Task>? _publisher;
    private readonly TimeProvider _clock;
    private readonly TimeSpan _debounce;
    private readonly ILogger _logger;
    private readonly ConcurrentDictionary<string, WatchEntry> _watches = new(StringComparer.Ordinal);
    private readonly Channel<WatchEvent> _events = Channel.CreateBounded<WatchEvent>(
        new BoundedChannelOptions(EventQueueCapacity) { FullMode = BoundedChannelFullMode.DropOldest });
    private readonly FolderChangeDebouncer _debouncer;
    private readonly Lock _lifecycleLock = new();

    private CancellationTokenSource? _cts;
    private Task? _flushTask;
    private bool _disposed;

    [ActivatorUtilitiesConstructor]
    public WindowsFolderWatcher(IServiceProvider? services = null, TimeProvider? clock = null, ILogger<WindowsFolderWatcher>? logger = null)
        : this(services, publisher: null, clock, debounce: null, logger) { }

    internal WindowsFolderWatcher(
        IServiceProvider? services, Func<string, FileChanged, CancellationToken, Task>? publisher, TimeProvider? clock = null, TimeSpan? debounce = null, ILogger<WindowsFolderWatcher>? logger = null)
    {
        _services = services;
        _publisher = publisher;
        _clock = clock ?? TimeProvider.System;
        _debounce = debounce ?? DefaultDebounce;
        _logger = (ILogger?)logger ?? NullLogger<WindowsFolderWatcher>.Instance;
        _debouncer = new FolderChangeDebouncer(_clock, _debounce, PublishAsync, _logger);
    }

    public Task StartAsync(CancellationToken cancellationToken) { cancellationToken.ThrowIfCancellationRequested(); EnsureLoopStarted(); return Task.CompletedTask; }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        Task? flushTask;
        CancellationTokenSource? cts;
        lock (_lifecycleLock) { cts = _cts; flushTask = _flushTask; _cts = null; _flushTask = null; }
        if (cts is not null) { await cts.CancelAsync().ConfigureAwait(false); cts.Dispose(); }
        if (flushTask is not null) { try { await flushTask.WaitAsync(cancellationToken).ConfigureAwait(false); } catch (OperationCanceledException) { return; } }
        DisposeAllWatches();
        _debouncer.Clear();
    }

    public void SyncBrain(string brainId, IReadOnlyList<WindowsFolderGrant> grants)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        ArgumentNullException.ThrowIfNull(grants);
        if (_disposed) { return; }
        var desired = BuildDesiredWatches(brainId, grants);
        RemoveStaleWatches(brainId, desired);
        AddMissingWatches(brainId, desired);
        if (desired.Count > 0) { EnsureLoopStarted(); }
    }

    private Dictionary<string, (WindowsFolderGrant Grant, string NormalizedRoot)> BuildDesiredWatches(string brainId, IReadOnlyList<WindowsFolderGrant> grants)
    {
        var desired = new Dictionary<string, (WindowsFolderGrant, string)>(StringComparer.Ordinal);
        foreach (var grant in grants)
        {
            if (!grant.Enabled || string.IsNullOrWhiteSpace(grant.HostPath) || string.IsNullOrWhiteSpace(grant.Slot)) { continue; }
            string normalizedRoot;
            try { normalizedRoot = PathConfinement.Normalize(grant.HostPath); }
            catch (ArgumentException error) { WarnInvalidHostPath(_logger, grant.HostPath, grant.Slot, error); continue; }
            if (!Directory.Exists(normalizedRoot)) { DebugMissingHostFolder(_logger, normalizedRoot, grant.Slot); continue; }
            desired[WatchKey(brainId, grant.AppKey, grant.Slot)] = (grant, normalizedRoot);
        }
        return desired;
    }

    private void RemoveStaleWatches(string brainId, Dictionary<string, (WindowsFolderGrant Grant, string NormalizedRoot)> desired)
    {
        foreach (var (key, existing) in _watches.ToArray())
        {
            if (!string.Equals(existing.BrainId, brainId, StringComparison.Ordinal)) { continue; }
            if (!desired.TryGetValue(key, out var target) || !string.Equals(existing.NormalizedRoot, target.NormalizedRoot, StringComparison.OrdinalIgnoreCase))
            {
                if (_watches.TryRemove(key, out var removed)) { removed.Watcher.Dispose(); }
            }
        }
    }

    private void AddMissingWatches(string brainId, Dictionary<string, (WindowsFolderGrant Grant, string NormalizedRoot)> desired)
    {
        foreach (var (key, (grant, normalizedRoot)) in desired)
        {
            if (_watches.TryGetValue(key, out var existing) && string.Equals(existing.NormalizedRoot, normalizedRoot, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            var entry = CreateWatchEntry(brainId, grant.AppKey, grant.Slot, normalizedRoot);
            if (!_watches.TryAdd(key, entry)) { entry.Watcher.Dispose(); }
        }
    }

    public void Dispose()
    {
        if (_disposed) { return; }
        _disposed = true;
        _events.Writer.TryComplete();
        CancellationTokenSource? cts;
        lock (_lifecycleLock) { cts = _cts; _cts = null; _flushTask = null; }
        if (cts is not null) { cts.Cancel(); cts.Dispose(); }
        DisposeAllWatches();
        _debouncer.Clear();
    }

    private WatchEntry CreateWatchEntry(string brainId, string appKey, string slot, string normalizedRoot)
    {
        var watcher = new FileSystemWatcher(normalizedRoot)
        {
            IncludeSubdirectories = true,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.CreationTime,
        };
        var entry = new WatchEntry(brainId, appKey, slot, normalizedRoot, watcher);
        watcher.Created += (_, args) => Enqueue(entry, args.FullPath, "Created");
        watcher.Changed += (_, args) => Enqueue(entry, args.FullPath, "Changed");
        watcher.Deleted += (_, args) => Enqueue(entry, args.FullPath, "Deleted");
        watcher.Renamed += (_, args) => Enqueue(entry, args.FullPath, "Renamed");
        watcher.Error += (_, args) => WarnWatcherError(_logger, normalizedRoot, slot, args.GetException());
        watcher.EnableRaisingEvents = true;
        return entry;
    }

    private void Enqueue(WatchEntry entry, string fullPath, string kind)
    {
        if (_disposed || string.IsNullOrWhiteSpace(fullPath)) { return; }
        if (!string.Equals(kind, "Deleted", StringComparison.Ordinal) && Directory.Exists(fullPath))
        {
            if (kind is "Created" or "Renamed") { EnqueueDirectoryFiles(entry, fullPath); }
            return;
        }
        EnqueueFile(entry, fullPath, kind);
    }

    private void EnqueueDirectoryFiles(WatchEntry entry, string fullPath)
    {
        try
        {
            foreach (var nestedFile in Directory.EnumerateFiles(fullPath, "*", SearchOption.AllDirectories)) { EnqueueFile(entry, nestedFile, "Created"); }
        }
        catch (Exception error) when (error is UnauthorizedAccessException or IOException or ObjectDisposedException)
        {
            DebugDirectoryEnumSkipped(_logger, fullPath, error);
        }
    }

    private void EnqueueFile(WatchEntry entry, string fullPath, string kind)
    {
        if (_disposed || string.IsNullOrWhiteSpace(fullPath)) { return; }
        string confinedPath;
        try { confinedPath = PathConfinement.Resolve([entry.NormalizedRoot], fullPath); }
        catch (Exception error) when (error is UnauthorizedAccessException or IOException or ObjectDisposedException)
        {
            DebugConfinedEventSkipped(_logger, fullPath, entry.NormalizedRoot, error);
            return;
        }
        var relativePath = Path.GetRelativePath(entry.NormalizedRoot, confinedPath).Replace('\\', '/');
        if (Path.IsPathRooted(relativePath) || !SafeRelativePath.TryParse(relativePath, out var safeRelative)) { return; }
        _events.Writer.TryWrite(new WatchEvent(entry.BrainId, entry.Slot, confinedPath, safeRelative.Value, kind));
    }

    private void EnsureLoopStarted()
    {
        lock (_lifecycleLock)
        {
            if (_disposed || _flushTask is not null) { return; }
            _cts = new CancellationTokenSource();
            var token = _cts.Token;
            _flushTask = Task.Run(() => RunFlushLoopAsync(token), token);
        }
    }

    private async Task RunFlushLoopAsync(CancellationToken cancellationToken)
    {
        var tickMs = Math.Clamp((long)(_debounce.TotalMilliseconds / 4), 10, 50);
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(tickMs), _clock);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                while (_events.Reader.TryRead(out var ev)) { _debouncer.Record(ev.BrainId, ev.Slot, ev.ConfinedPath, ev.RelativePath, ev.Kind); }
                await _debouncer.FlushDueAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { return; }
    }

    private async Task PublishAsync(string brainId, FileChanged signal, CancellationToken cancellationToken)
    {
        if (_publisher is not null) { await _publisher(brainId, signal, cancellationToken).ConfigureAwait(false); return; }
        if (_services is null) { return; }
        var edge = _services.GetService<EdgeAuthority>();
        using var edgeScope = edge?.Enter(edge.Module(WindowsModule.ManifestName, new BrainId(brainId)));
        var gateway = SiloNeurons.Get<IWindowsFolderSignals>(_services, IWindowsFolderGateway.Key(brainId));
        await gateway.PublishFileChangedAsync(signal, cancellationToken).ConfigureAwait(false);
    }

    private void DisposeAllWatches()
    {
        foreach (var (key, _) in _watches.ToArray())
        {
            if (_watches.TryRemove(key, out var removed)) { removed.Watcher.Dispose(); }
        }
    }

    private static string WatchKey(string brainId, string appKey, string slot) => $"{brainId}\0{appKey}\0{slot}";

    [LoggerMessage(Level = LogLevel.Warning, Message = "Skipping watch for invalid host path '{HostPath}' on slot '{Slot}'.")]
    private static partial void WarnInvalidHostPath(ILogger logger, string hostPath, string slot, Exception exception);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Skipping watch for missing host folder '{HostPath}' on slot '{Slot}'.")]
    private static partial void DebugMissingHostFolder(ILogger logger, string hostPath, string slot);

    [LoggerMessage(Level = LogLevel.Warning, Message = "FileSystemWatcher error on '{Root}' (slot '{Slot}').")]
    private static partial void WarnWatcherError(ILogger logger, string root, string slot, Exception exception);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Ignoring transient directory enumeration on '{FullPath}'.")]
    private static partial void DebugDirectoryEnumSkipped(ILogger logger, string fullPath, Exception exception);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Ignoring confined or transient path event '{FullPath}' on '{Root}'.")]
    private static partial void DebugConfinedEventSkipped(ILogger logger, string fullPath, string root, Exception exception);

    private sealed record WatchEntry(string BrainId, string AppKey, string Slot, string NormalizedRoot, FileSystemWatcher Watcher);
    private sealed record WatchEvent(string BrainId, string Slot, string ConfinedPath, string RelativePath, string Kind);
}
