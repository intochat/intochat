using System.Threading.Channels;
using DigitalBrain;
using DigitalBrain.Access;
using IntoChat.OS.Modules.AI.Models;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Devices;

internal sealed partial class DeviceInstaller(EdgeAuthority? edge = null, ILogger<DeviceInstaller>? logger = null) : IHostedService, IDisposable
{
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<DeviceInstaller>.Instance;

    private sealed record Target(NeuronId DeviceId, IDeviceInstallReports Reports);

    private sealed class OrderedProgress(Func<InstallProgress, Task> handler) : IProgress<InstallProgress>
    {
        private readonly Lock _sync = new();
        private Task _tail = Task.CompletedTask;

        public void Report(InstallProgress value)
        {
            lock (_sync) { _tail = ChainAsync(_tail, handler, value); }
        }

        public Task DrainAsync()
        {
            lock (_sync) { return _tail; }
        }

        private static async Task ChainAsync(Task previous, Func<InstallProgress, Task> next, InstallProgress value)
        {
            await previous.ConfigureAwait(false);
            await next(value).ConfigureAwait(false);
        }
    }

    private sealed class Job(ModelId model, ILocalRuntime runtime, Target initialTarget, CancellationToken shutdownToken)
    {
        public ModelId Model { get; } = model;
        public ILocalRuntime Runtime { get; } = runtime;
        public List<Target> Targets { get; } = [initialTarget];
        public CancellationTokenSource Cts { get; } = CancellationTokenSource.CreateLinkedTokenSource(shutdownToken);
        public bool Running { get; set; }
        public bool Completed { get; set; }
        public bool CancelledByUser { get; set; }
        public bool PausedByUser { get; set; }
        public bool CancelledByShutdown { get; set; }
        public DownloadLifecycleState LifecycleState { get; set; } = DownloadLifecycleState.Queued;
        public InstallProgress? LastProgress { get; set; }
    }

    private readonly Lock _gate = new();
    private readonly Channel<Job> _channel = Channel.CreateUnbounded<Job>(new UnboundedChannelOptions { SingleReader = true });
    private readonly Dictionary<ModelId, Job> _active = new();
    private readonly CancellationTokenSource _shutdown = new();
    private Task? _worker;
    private Job? _current;
    private bool _disposed;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        EnsureWorkerStarted();
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        Task? worker;
        lock (_gate)
        {
            foreach (var job in _active.Values) { job.CancelledByShutdown = true; job.Cts.Cancel(); }
            _active.Clear();
            _current = null;
            worker = _worker;
            if (!_disposed) { _shutdown.Cancel(); }
        }

        _channel.Writer.TryComplete();
        if (worker is not null)
        {
            try { await worker.WaitAsync(cancellationToken).ConfigureAwait(false); }
            catch (OperationCanceledException ex) when (cancellationToken.IsCancellationRequested)
            {
                _logger.LogDebug(ex, "DeviceInstaller stop wait cancelled.");
            }
        }
    }

    internal bool Enqueue(NeuronId deviceId, ModelId model, ILocalRuntime runtime, IDeviceInstallReports reports)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        ArgumentNullException.ThrowIfNull(reports);

        InstallProgress? replay = null;
        bool activeNow;
        lock (_gate)
        {
            EnsureWorkerStartedLocked();
            activeNow = EnqueueLocked(deviceId, model, runtime, reports, out replay);
        }

        if (replay is not null) { _ = DeliverAsync([new Target(deviceId, reports)], replay); }
        return activeNow;
    }

    private bool EnqueueLocked(NeuronId deviceId, ModelId model, ILocalRuntime runtime, IDeviceInstallReports reports, out InstallProgress? replay)
    {
        replay = null;
        if (_active.TryGetValue(model, out var existing) && !existing.Completed && !existing.CancelledByUser && !existing.PausedByUser)
        {
            if (!existing.Targets.Any(t => t.DeviceId == deviceId))
            {
                existing.Targets.Add(new Target(deviceId, reports));
                replay = existing.LastProgress;
            }

            return existing.Running || ReferenceEquals(_current, existing);
        }

        var job = new Job(model, runtime, new Target(deviceId, reports), _shutdown.Token);
        _active[model] = job;
        var activeNow = _current is null && _active.Count == 1;
        if (activeNow) { job.Running = true; job.LifecycleState = DownloadLifecycleState.Downloading; _current = job; }
        _channel.Writer.TryWrite(job);
        return activeNow;
    }

    internal bool IsRunning(ModelId model)
    {
        lock (_gate)
        {
            return _active.TryGetValue(model, out var job) && (job.Running || ReferenceEquals(_current, job));
        }
    }

    internal bool Cancel(NeuronId deviceId, ModelId model)
    {
        CancellationTokenSource? toCancel = null;
        Target? detachedTarget = null;
        bool wasRunning;

        lock (_gate)
        {
            if (!_active.TryGetValue(model, out var job) || job.Completed) { return false; }
            wasRunning = job.Running || ReferenceEquals(_current, job);
            if (job.Targets.Count <= 1)
            {
                job.CancelledByUser = true;
                toCancel = job.Cts;
            }
            else if (job.Targets.FindIndex(t => t.DeviceId == deviceId) is >= 0 and var index)
            {
                detachedTarget = job.Targets[index];
                job.Targets.RemoveAt(index);
            }
        }

        if (toCancel is not null) { toCancel.Cancel(); }
        else if (detachedTarget is not null) { _ = DeliverAsync([detachedTarget], new InstallProgress(model, InstallState.Cancelled, 0, 0, 0)); }
        return wasRunning;
    }

    internal bool Pause(NeuronId deviceId, ModelId model)
    {
        CancellationTokenSource? toCancel = null;
        Target? detachedTarget = null;
        InstallProgress? pausedProgress = null;
        bool wasRunning;

        lock (_gate)
        {
            if (!_active.TryGetValue(model, out var job) || job.Completed) { return false; }
            wasRunning = job.Running || ReferenceEquals(_current, job);
            if (job.Targets.Count <= 1)
            {
                job.PausedByUser = true;
                job.LifecycleState = DownloadLifecycleState.Paused;
                toCancel = job.Cts;
            }
            else if (job.Targets.FindIndex(t => t.DeviceId == deviceId) is >= 0 and var index)
            {
                detachedTarget = job.Targets[index];
                pausedProgress = TerminalFromLast(job, InstallState.Paused, error: null);
                job.Targets.RemoveAt(index);
            }
        }

        if (toCancel is not null) { toCancel.Cancel(); }
        else if (detachedTarget is not null && pausedProgress is not null) { _ = DeliverAsync([detachedTarget], pausedProgress); }
        return wasRunning;
    }

    internal void DetachOnShutdown(NeuronId deviceId)
    {
        List<CancellationTokenSource>? toCancel = null;
        lock (_gate)
        {
            foreach (var (model, job) in _active.ToArray())
            {
                job.Targets.RemoveAll(t => t.DeviceId == deviceId);
                if (job.Targets.Count > 0) { continue; }
                job.CancelledByShutdown = true;
                _active.Remove(model);
                if (ReferenceEquals(_current, job)) { _current = null; }
                (toCancel ??= []).Add(job.Cts);
            }
        }

        if (toCancel is not null) { foreach (var cts in toCancel) { cts.Cancel(); } }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) { return; }
            _disposed = true;
            _shutdown.Cancel();
            _shutdown.Dispose();
        }
    }
}
