using Microsoft.CodeAnalysis;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Microsoft.Roslyn;

internal sealed partial class WorkspaceEngine(MSBuildSolutionLoader loader, ILogger<WorkspaceEngine> logger) : IDisposable
{
    private readonly Lock _gate = new();
    private readonly CancellationTokenSource _lifetime = new();
    private readonly SemaphoreSlim _queryGate = new(2, 2);
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private readonly List<global::Microsoft.CodeAnalysis.Workspace> _retired = [];
    private global::Microsoft.CodeAnalysis.Workspace? _workspace;
    private Task _pending = Task.CompletedTask;
    private WorkspaceStatus _status = WorkspaceStatus.NotOpened;
    private string? _solutionPath;
    private int _leases;
    private int _reloadReasons;
    private bool _disposed;
    private long _snapshotVersion;

    public WorkspaceStatus Status
    {
        get { lock (_gate) { return _status; } }
    }

    public long SnapshotVersion => Interlocked.Read(ref _snapshotVersion);
    internal Action<string>? Opened { get; set; }

    public Task<bool> BeginOpenAsync(string solutionPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(solutionPath);
        lock (_gate)
        {
            if (_status.Phase is WorkspacePhase.Opening or WorkspacePhase.Ready
                && string.Equals(_solutionPath, solutionPath, StringComparison.OrdinalIgnoreCase))
            {
                return WhenLoadedAsync(_pending, started: false);
            }

            _solutionPath = solutionPath;
            _reloadReasons = 0;
            _status = new WorkspaceStatus(WorkspacePhase.Opening, solutionPath, 0, 0, "starting");
            _pending = OpenCoreAsync(solutionPath, _lifetime.Token);
            return WhenLoadedAsync(_pending, started: true);
        }

        static async Task<bool> WhenLoadedAsync(Task load, bool started)
        {
            await load.ConfigureAwait(false);
            return started;
        }
    }

    public Task BeginReloadAsync()
    {
        lock (_gate)
        {
            var path = _solutionPath ?? throw new WorkspaceNotReadyException(_status);
            _reloadReasons = 0;
            _status = new WorkspaceStatus(WorkspacePhase.Opening, path, 0, 0, "reloading");
            _pending = OpenCoreAsync(path, _lifetime.Token);
            return _pending;
        }
    }

    public async Task WhenReadyAsync(CancellationToken cancellationToken)
    {
        Task pending;
        lock (_gate)
        {
            pending = _pending;
        }

        await pending.WaitAsync(cancellationToken).ConfigureAwait(false);
        if (Status.Phase != WorkspacePhase.Ready)
        {
            throw new WorkspaceNotReadyException(Status);
        }
    }

    public async Task<T> QueryAsync<T>(Func<Solution, CancellationToken, Task<T>> query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        using var lease = await AcquireAsync(cancellationToken).ConfigureAwait(false);
        return await query(lease.Solution, cancellationToken).ConfigureAwait(false);
    }

    public async Task<T> QueryAsync<T>(Func<Solution, string, CancellationToken, Task<T>> query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        using var lease = await AcquireAsync(cancellationToken).ConfigureAwait(false);
        return await query(lease.Solution, lease.SolutionPath ?? string.Empty, cancellationToken).ConfigureAwait(false);
    }

    public void MarkReloadNeeded(string path)
    {
        lock (_gate)
        {
            if (_status.Phase != WorkspacePhase.Ready)
            {
                return;
            }

            _reloadReasons++;
            var message = $"reload needed: {path}";
            _status = _status with { ReloadNeeded = true, Detail = _reloadReasons == 1 ? message : $"{message} (+{_reloadReasons - 1} more)" };
        }
    }

    public Task<SymbolSearchResult> FindSymbolsAsync(SymbolSearch query, CancellationToken ct)
        => QueryAsync((solution, token) => SymbolQueryService.FindSymbolsAsync(solution, query, token), ct);

    public Task<ReferenceSearchResult> ReferencesAsync(ReferenceSearch query, CancellationToken ct)
        => QueryAsync((solution, token) => SymbolQueryService.ReferencesAsync(solution, query, token), ct);

    public Task<DiagnosticsResult> DiagnosticsAsync(DiagnosticsQuery query, CancellationToken ct)
        => QueryAsync((solution, token) => SymbolQueryService.DiagnosticsAsync(solution, query, token), ct);

    public Task<SolutionMap> MapAsync(MapQuery query, CancellationToken ct)
        => QueryAsync((solution, solutionPath, token) => SymbolQueryService.MapAsync(solution, solutionPath, query, token), ct);

    public Task<Skeleton> SkeletonAsync(SkeletonQuery query, CancellationToken ct)
        => QueryAsync((solution, token) => SymbolQueryService.SkeletonAsync(solution, query, token), ct);

    public Task<MemberSource> MemberAsync(MemberQuery query, CancellationToken ct)
        => QueryAsync((solution, token) => SymbolQueryService.MemberAsync(solution, query, token), ct);

    public Task<CallersResult> CallersAsync(CallersQuery query, CancellationToken ct)
        => QueryAsync((solution, token) => SymbolQueryService.CallersAsync(solution, query, token), ct);

    public Task<SymbolSearchResult> ImplementationsAsync(ImplementationsQuery query, CancellationToken ct)
        => QueryAsync((solution, token) => SymbolQueryService.ImplementationsAsync(solution, query, token), ct);

    public Task<SymbolSearchResult> DerivedAsync(DerivedQuery query, CancellationToken ct)
        => QueryAsync((solution, token) => SymbolQueryService.DerivedAsync(solution, query, token), ct);

    public void Dispose()
    {
        var (disposeNow, retiredNow, pendingCompleted, disposeQueryGate) = DetachOnDispose();
        _lifetime.Cancel();
        disposeNow?.Dispose();
        foreach (var workspace in retiredNow)
        {
            workspace.Dispose();
        }

        if (pendingCompleted)
        {
            _lifetime.Dispose();
        }
        if (disposeQueryGate)
        {
            _queryGate.Dispose();
        }
        if (_writeGate.Wait(0))
        {
            _writeGate.Dispose();
        }
    }

    private (global::Microsoft.CodeAnalysis.Workspace? Current, List<global::Microsoft.CodeAnalysis.Workspace> Retired, bool PendingDone, bool DisposeQueryGate) DetachOnDispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return (null, [], false, false);
            }

            _disposed = true;
            var current = _workspace;
            _workspace = null;
            List<global::Microsoft.CodeAnalysis.Workspace> retiredNow = [];
            global::Microsoft.CodeAnalysis.Workspace? disposeNow = null;
            if (_leases == 0)
            {
                disposeNow = current;
                retiredNow = [.. _retired];
                _retired.Clear();
            }
            else if (current is not null)
            {
                _retired.Add(current);
            }

            _status = new WorkspaceStatus(WorkspacePhase.Failed, _solutionPath, 0, 0, "the workspace was disposed");
            return (disposeNow, retiredNow, _pending.IsCompleted, _leases == 0);
        }
    }

    private async Task<Lease> AcquireAsync(CancellationToken cancellationToken)
    {
        await _queryGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            lock (_gate)
            {
                if (_status.Phase != WorkspacePhase.Ready || _workspace is not { } workspace)
                {
                    throw new WorkspaceNotReadyException(_status);
                }

                _leases++;
                return new Lease(this, workspace, workspace.CurrentSolution, _solutionPath);
            }
        }
        catch
        {
            _queryGate.Release();
            throw;
        }
    }

    private void Release()
    {
        bool disposeQueryGate;
        lock (_gate)
        {
            _leases--;
            if (_leases == 0)
            {
                foreach (var workspace in _retired)
                {
                    workspace.Dispose();
                }

                _retired.Clear();
            }

            disposeQueryGate = _disposed && _leases == 0;
        }

        _queryGate.Release();
        if (disposeQueryGate)
        {
            _queryGate.Dispose();
        }
    }

    private readonly struct Lease(WorkspaceEngine owner, global::Microsoft.CodeAnalysis.Workspace workspace, Solution solution, string? solutionPath) : IDisposable
    {
        public global::Microsoft.CodeAnalysis.Workspace Workspace { get; } = workspace;
        public Solution Solution { get; } = solution;
        public string? SolutionPath { get; } = solutionPath;
        public void Dispose() => owner.Release();
    }
}
