using System.Diagnostics;
using System.Security;
using DigitalBrain.Capabilities.Storage.Confinement;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Workspace.DevBox;

internal delegate Task<HostProcessResult> DevBoxProcessRunner(
    string executable, string[] args, string workingDirectory, IReadOnlyDictionary<string, string>? environment, TimeSpan timeout, CancellationToken ct);

internal sealed record DevBoxAspireHooks(
    Func<string, string, string?, string[]?, CancellationToken, Task<DevBoxAspireStatus>> StartAsync,
    Func<string, Task<DevBoxAspireStatus>> StopAsync,
    Func<string, DevBoxAspireResource[]> GetResources,
    Func<string, int, bool, DevBoxAspireSpan[]> GetTraces,
    Func<string, string?, int, DevBoxAspireLogLine[]> GetLogs);

internal sealed class DevBoxWorkspaceCore(
    bool allowExplicitLocalOwnerRoot,
    DevBoxProcessRunner runProcess,
    Func<IDevBoxRoslynEngine> getRoslynEngine,
    DevBoxAspireHooks aspire,
    TimeProvider clock,
    ILogger logger)
{
    private readonly DevBoxGitOperations _git = new(runProcess, clock, logger);
    private readonly DevBoxRoslynAndAspireOps _roslynAspire = new(getRoslynEngine, aspire, clock);

    public async Task<DevBoxAgentResponse> ExecuteAsync(DevBoxAgentRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();
        try
        {
            var repoRoot = DevBoxPathResolver.ResolveRepoRoot(request, allowExplicitLocalOwnerRoot);
            var targetRoot = DevBoxPathResolver.ResolveTargetRoot(repoRoot, request.WorktreeId);
            return await DispatchOpAsync(request, repoRoot, targetRoot, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is ConfinementDenied or SecurityException or UnauthorizedAccessException or IOException or ArgumentException or InvalidOperationException or TimeoutException)
        {
            logger.LogWarning(ex, "DevBox operation '{Operation}' failed for '{Key}'.", request.Operation, request.DevBoxKey);
            return new DevBoxAgentResponse(Ok: false, Error: ex.Message);
        }
    }

    private Task<DevBoxAgentResponse> DispatchOpAsync(DevBoxAgentRequest request, string repoRoot, string targetRoot, CancellationToken ct)
        => (request.Operation ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "ensure-ready" or "status" => _git.StatusAsync(repoRoot, targetRoot, ct),
            "hibernate" => Task.FromResult(new DevBoxAgentResponse(Ok: true, WorkspaceRoot: repoRoot)),
            "git-init" => _git.GitInitAsync(repoRoot, request.DefaultBranch ?? "main", ct),
            "git-clone" => _git.GitCloneAsync(repoRoot, request.RepoSlugOrUrl, request.Branch, request.GitToken, ct),
            "fork-worktree" => _git.ForkWorktreeAsync(repoRoot, request.Branch, request.BaseRef ?? "main", ct),
            "git-diff" => _git.GitDiffAsync(targetRoot, ct),
            "git-commit" => _git.GitCommitAsync(targetRoot, request.CommitMessage, ct),
            "git-push" => _git.GitPushAsync(targetRoot, request.Branch, request.ExpectedCommitSha, request.GitToken, ct),
            "list-files" => Task.FromResult(DevBoxPathResolver.ListFiles(targetRoot, request.RelativeDir)),
            "read-file" => DevBoxPathResolver.ReadFileAsync(targetRoot, request.RelativePath, ct),
            "write-file" => DevBoxPathResolver.WriteFileAsync(targetRoot, request.RelativePath, request.Content ?? string.Empty, ct),
            "exec" => ExecAsync(request.DevBoxKey, targetRoot, request.Executable, request.Args ?? [], request.WorkingSubdir, request.TimeoutSeconds, ct),
            "roslyn.state" => _roslynAspire.RoslynStateAsync(request.DevBoxKey, request.WorktreeId, targetRoot, ct),
            "roslyn.search" => _roslynAspire.RoslynSearchAsync(targetRoot, request.SymbolQuery ?? string.Empty, request.Limit, ct),
            "roslyn.outline" => _roslynAspire.RoslynOutlineAsync(targetRoot, request.RelativePath ?? string.Empty, ct),
            "roslyn.callers" => _roslynAspire.RoslynCallersAsync(targetRoot, request.SymbolId ?? string.Empty, request.Limit, ct),
            "roslyn.diagnostics" => _roslynAspire.RoslynDiagnosticsAsync(targetRoot, request.RelativePath, request.ProjectName, request.Limit, ct),
            "roslyn.apply-edits" => _roslynAspire.RoslynApplyEditsAsync(targetRoot, request.Edits ?? [], ct),
            "aspire.start" => _roslynAspire.AspireStartAsync(request, targetRoot, ct),
            "aspire.stop" => _roslynAspire.AspireStopAsync(request),
            "aspire.resources" => Task.FromResult(_roslynAspire.AspireResources(request)),
            "aspire.traces" => Task.FromResult(_roslynAspire.AspireTraces(request)),
            "aspire.logs" => Task.FromResult(_roslynAspire.AspireLogs(request)),
            _ => Task.FromResult(new DevBoxAgentResponse(Ok: false, Error: $"Unsupported DevBox operation '{request.Operation}'.")),
        };

    internal static string ResolveRepoRoot(DevBoxAgentRequest request, bool allowExplicitLocalOwnerRoot)
        => DevBoxPathResolver.ResolveRepoRoot(request, allowExplicitLocalOwnerRoot);

    private async Task<DevBoxAgentResponse> ExecAsync(
        string devBoxKey, string targetRoot, string? executable, string[] args, string? workingSubdir, int timeoutSeconds, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(executable)) { throw new ArgumentException("Executable is required.", nameof(executable)); }
        var workDir = DevBoxPathResolver.ResolveConfinedTarget(targetRoot, workingSubdir, allowRoot: true);
        if (!Directory.Exists(workDir)) { return new DevBoxAgentResponse(Ok: false, Error: "Working subdirectory does not exist."); }
        var env = PrepareBuildOverlayEnv(devBoxKey, executable, targetRoot);
        var sw = Stopwatch.StartNew();
        try
        {
            var result = await runProcess(executable.Trim(), args, workDir, env, TimeSpan.FromSeconds(Math.Clamp(timeoutSeconds, 1, 1800)), ct).ConfigureAwait(false);
            sw.Stop();
            return new DevBoxAgentResponse(Ok: true, CommandResult: new DevBoxCommandResult(result.ExitCode, DevBoxPathResolver.Clip(result.Output), DevBoxPathResolver.Clip(result.Error), sw.ElapsedMilliseconds, TimedOut: false));
        }
        catch (TimeoutException ex)
        {
            sw.Stop();
            return new DevBoxAgentResponse(Ok: false, Error: ex.Message, CommandResult: new DevBoxCommandResult(-1, string.Empty, ex.Message, sw.ElapsedMilliseconds, TimedOut: true));
        }
    }

    private static Dictionary<string, string>? PrepareBuildOverlayEnv(string devBoxKey, string executable, string targetRoot)
    {
        if (!OperatingSystem.IsLinux() || !string.Equals(Path.GetFileName(executable.Trim()), "dotnet", StringComparison.OrdinalIgnoreCase)
            || (!targetRoot.StartsWith("/workspaces", StringComparison.Ordinal) && !Directory.Exists("/tmp/intochat-build")))
        {
            return null;
        }
        var overlayRoot = Environment.GetEnvironmentVariable("INTOCHAT_BUILD_OVERLAY_ROOT");
        if (string.IsNullOrWhiteSpace(overlayRoot)) { overlayRoot = "/tmp/intochat-build"; }
        var projectOverlay = Path.Combine(overlayRoot, DevBoxPathResolver.SanitizeSegment(devBoxKey), "obj") + "/";
        Directory.CreateDirectory(projectOverlay);
        return new Dictionary<string, string>(StringComparer.Ordinal) { ["MSBuildProjectExtensionsPath"] = projectOverlay, ["BaseIntermediateOutputPath"] = projectOverlay };
    }
}
