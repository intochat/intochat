using Microsoft.CodeAnalysis;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Microsoft.Roslyn;

internal sealed partial class WorkspaceEngine
{
    private async Task OpenCoreAsync(string solutionPath, CancellationToken cancellationToken)
    {
        await Task.Yield();
        var progress = new Progress<string>(detail =>
        {
            lock (_gate)
            {
                if (_status.Phase == WorkspacePhase.Opening)
                {
                    _status = _status with { Detail = detail };
                }
            }
        });

        var (disposeNow, disposeLifetime, opened) = await TryLoadWorkspaceAsync(solutionPath, progress, cancellationToken).ConfigureAwait(false);
        disposeNow?.Dispose();
        if (disposeLifetime)
        {
            _lifetime.Dispose();
        }

        if (opened)
        {
            InvokeOpenedCallback(solutionPath);
        }
    }

    private async Task<(global::Microsoft.CodeAnalysis.Workspace? DisposeNow, bool DisposeLifetime, bool Opened)> TryLoadWorkspaceAsync(
        string solutionPath,
        IProgress<string> progress,
        CancellationToken cancellationToken)
    {
        try
        {
            var loaded = await loader.OpenAsync(solutionPath, progress, cancellationToken).ConfigureAwait(false);
            return CommitLoadedWorkspace(solutionPath, loaded);
        }
        catch (OperationCanceledException)
        {
            return RecordLoadCancelled(solutionPath);
        }
        catch (Exception error) when (error is InvalidOperationException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            logger.LogError(error, "Opening {SolutionPath} failed.", solutionPath);
            lock (_gate)
            {
                _status = new WorkspaceStatus(WorkspacePhase.Failed, solutionPath, 0, 0, error.Message);
            }

            return (null, false, false);
        }
    }

    private (global::Microsoft.CodeAnalysis.Workspace? DisposeNow, bool DisposeLifetime, bool Opened) RecordLoadCancelled(string solutionPath)
    {
        lock (_gate)
        {
            if (!_disposed)
            {
                _status = new WorkspaceStatus(WorkspacePhase.Failed, solutionPath, 0, 0, "the load was cancelled");
            }

            return (null, _disposed, false);
        }
    }

    private (global::Microsoft.CodeAnalysis.Workspace? DisposeNow, bool DisposeLifetime, bool Opened) CommitLoadedWorkspace(
        string solutionPath,
        LoadedSolution loaded)
    {
        var solution = loaded.Workspace.CurrentSolution;
        var documents = solution.Projects.Sum(static project => project.DocumentIds.Count);
        var detail = loaded.Failures.Count == 0 ? null : $"{loaded.Failures.Count} load failures; first: {loaded.Failures[0]}";
        lock (_gate)
        {
            if (_disposed)
            {
                loaded.Workspace.Dispose();
                _status = new WorkspaceStatus(WorkspacePhase.Failed, solutionPath, 0, 0, "the workspace was disposed");
                return (null, true, false);
            }

            var disposeNow = SwapWorkspaceLocked(loaded.Workspace);
            _reloadReasons = 0;
            _status = new WorkspaceStatus(WorkspacePhase.Ready, solutionPath, solution.ProjectIds.Count, documents, detail, ReloadNeeded: false);
            return (disposeNow, false, true);
        }
    }

    private global::Microsoft.CodeAnalysis.Workspace? SwapWorkspaceLocked(global::Microsoft.CodeAnalysis.Workspace next)
    {
        var previous = _workspace;
        _workspace = next;
        if (previous is null)
        {
            return null;
        }

        if (_leases == 0)
        {
            return previous;
        }

        _retired.Add(previous);
        return null;
    }

    private void InvokeOpenedCallback(string solutionPath)
    {
        try
        {
            Opened?.Invoke(solutionPath);
        }
        catch (Exception error) when (error is InvalidOperationException or IOException or ArgumentException)
        {
            logger.LogWarning(error, "The opened callback failed for {SolutionPath}.", solutionPath);
        }
    }
}
