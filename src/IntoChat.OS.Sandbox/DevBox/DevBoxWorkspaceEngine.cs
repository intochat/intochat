using System.Diagnostics;
using System.Security;
using System.Text;
using DigitalBrain.Capabilities.Storage.Confinement;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Microsoft.Roslyn;

namespace IntoChat.OS.Sandbox.DevBox;

internal sealed class DevBoxWorkspaceEngine(
    IDevBoxRoslynEngine roslynEngine,
    DevBoxAspireSupervisor aspireSupervisor,
    TimeProvider clock,
    ILogger<DevBoxWorkspaceEngine> logger)
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private readonly DevBoxGitOperations _git = new(clock, logger);

    public async Task<DevBoxAgentResponse> ExecuteAsync(DevBoxAgentRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();
        try
        {
            var repoRoot = DevBoxWorkspacePaths.ResolveRepoRoot(request);
            var targetRoot = DevBoxWorkspacePaths.ResolveTargetRoot(repoRoot, request.WorktreeId);
            return await DispatchOperationAsync(request, repoRoot, targetRoot, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is ConfinementDenied or SecurityException or UnauthorizedAccessException or IOException or ArgumentException or InvalidOperationException or TimeoutException)
        {
            logger.LogWarning(ex, "DevBox operation '{Operation}' failed for '{Key}'.", request.Operation, request.DevBoxKey);
            return new DevBoxAgentResponse(Ok: false, Error: ex.Message);
        }
    }

    private Task<DevBoxAgentResponse> DispatchOperationAsync(DevBoxAgentRequest request, string repoRoot, string targetRoot, CancellationToken ct)
    {
        var op = (request.Operation ?? string.Empty).Trim().ToLowerInvariant();
        if (op.StartsWith("roslyn.", StringComparison.Ordinal))
        {
            return DispatchRoslynAsync(op, request, targetRoot, ct);
        }

        if (op.StartsWith("aspire.", StringComparison.Ordinal))
        {
            return DispatchAspireAsync(op, request, targetRoot, ct);
        }

        return op switch
        {
            "ensure-ready" or "status" => _git.StatusAsync(repoRoot, targetRoot, ct),
            "hibernate" => Task.FromResult(new DevBoxAgentResponse(Ok: true, WorkspaceRoot: repoRoot)),
            "git-init" => _git.GitInitAsync(repoRoot, request.DefaultBranch ?? "main", ct),
            "git-clone" => _git.GitCloneAsync(repoRoot, request.RepoSlugOrUrl, request.Branch, request.GitToken, ct),
            "fork-worktree" => _git.ForkWorktreeAsync(repoRoot, request.Branch, request.BaseRef ?? "main", ct),
            "git-diff" => _git.GitDiffAsync(targetRoot, ct),
            "git-commit" => _git.GitCommitAsync(targetRoot, request.CommitMessage, ct),
            "git-push" => _git.GitPushAsync(targetRoot, request.Branch, request.ExpectedCommitSha, request.GitToken, ct),
            "list-files" => Task.FromResult(ListFiles(targetRoot, request.RelativeDir)),
            "read-file" => ReadFileAsync(targetRoot, request.RelativePath, ct),
            "write-file" => WriteFileAsync(targetRoot, request.RelativePath, request.Content ?? string.Empty, ct),
            "exec" => ExecAsync(request.DevBoxKey, targetRoot, request.Executable, request.Args ?? [], request.WorkingSubdir, request.TimeoutSeconds, ct),
            _ => Task.FromResult(new DevBoxAgentResponse(Ok: false, Error: $"Unsupported DevBox operation '{request.Operation}'.")),
        };
    }

    private Task<DevBoxAgentResponse> DispatchRoslynAsync(string op, DevBoxAgentRequest request, string targetRoot, CancellationToken ct) => op switch
    {
        "roslyn.state" => RoslynStateAsync(request.DevBoxKey, request.WorktreeId, targetRoot, ct),
        "roslyn.search" => RoslynSearchAsync(targetRoot, request.SymbolQuery ?? string.Empty, request.Limit, ct),
        "roslyn.outline" => RoslynOutlineAsync(targetRoot, request.RelativePath ?? string.Empty, ct),
        "roslyn.callers" => RoslynCallersAsync(targetRoot, request.SymbolId ?? string.Empty, request.Limit, ct),
        "roslyn.diagnostics" => RoslynDiagnosticsAsync(targetRoot, request.RelativePath, request.ProjectName, request.Limit, ct),
        "roslyn.apply-edits" => RoslynApplyEditsAsync(targetRoot, request.Edits ?? [], ct),
        _ => Task.FromResult(new DevBoxAgentResponse(Ok: false, Error: $"Unsupported DevBox operation '{request.Operation}'.")),
    };

    private Task<DevBoxAgentResponse> DispatchAspireAsync(string op, DevBoxAgentRequest request, string targetRoot, CancellationToken ct)
    {
        var sessionKey = DevBoxKeyCodec.SubTwinKey(request.DevBoxKey, request.WorktreeId);
        return op switch
        {
            "aspire.start" => AspireStartAsync(sessionKey, targetRoot, request.AppHostPath, request.ExtraArgs, ct),
            "aspire.stop" => AspireStopAsync(sessionKey),
            "aspire.resources" => Task.FromResult(new DevBoxAgentResponse(Ok: true, AspireResources: aspireSupervisor.GetResources(sessionKey))),
            "aspire.traces" => Task.FromResult(new DevBoxAgentResponse(Ok: true, AspireSpans: aspireSupervisor.GetTraces(sessionKey, request.Limit, request.ErrorsOnly))),
            "aspire.logs" => Task.FromResult(new DevBoxAgentResponse(Ok: true, AspireLogs: aspireSupervisor.GetLogs(sessionKey, request.ResourceName, request.Limit))),
            _ => Task.FromResult(new DevBoxAgentResponse(Ok: false, Error: $"Unsupported DevBox operation '{request.Operation}'.")),
        };
    }

    private static DevBoxAgentResponse ListFiles(string targetRoot, string? relativeDir)
    {
        var dir = DevBoxWorkspacePaths.ResolveConfinedTarget(targetRoot, relativeDir, allowRoot: true);
        if (!Directory.Exists(dir))
        {
            return new DevBoxAgentResponse(Ok: false, Error: "Directory does not exist inside workspace.");
        }

        var entries = new DirectoryInfo(dir).EnumerateFileSystemInfos()
            .Where(static item => !item.Attributes.HasFlag(FileAttributes.ReparsePoint))
            .Select(item => Path.GetRelativePath(targetRoot, item.FullName).Replace('\\', '/') + (item is DirectoryInfo ? "/" : string.Empty))
            .OrderBy(static e => e, StringComparer.Ordinal)
            .ToArray();
        return new DevBoxAgentResponse(Ok: true, Files: entries);
    }

    private static async Task<DevBoxAgentResponse> ReadFileAsync(string targetRoot, string? relativePath, CancellationToken ct)
    {
        var full = DevBoxWorkspacePaths.ResolveConfinedTarget(targetRoot, relativePath, allowRoot: false);
        return File.Exists(full)
            ? new DevBoxAgentResponse(Ok: true, Content: await File.ReadAllTextAsync(full, Utf8NoBom, ct).ConfigureAwait(false))
            : new DevBoxAgentResponse(Ok: false, Error: $"File '{relativePath}' does not exist.");
    }

    private static async Task<DevBoxAgentResponse> WriteFileAsync(string targetRoot, string? relativePath, string content, CancellationToken ct)
    {
        var full = DevBoxWorkspacePaths.ResolveConfinedTarget(targetRoot, relativePath, allowRoot: false);
        var parent = Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(parent))
        {
            Directory.CreateDirectory(parent);
            PathConfinement.RequireNoLinksBelow(targetRoot, parent);
        }

        await File.WriteAllTextAsync(full, content, Utf8NoBom, ct).ConfigureAwait(false);
        return new DevBoxAgentResponse(Ok: true);
    }

    private static async Task<DevBoxAgentResponse> ExecAsync(
        string devBoxKey,
        string targetRoot,
        string? executable,
        string[] args,
        string? workingSubdir,
        int timeoutSeconds,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(executable))
        {
            throw new ArgumentException("Executable is required.", nameof(executable));
        }

        var workDir = DevBoxWorkspacePaths.ResolveConfinedTarget(targetRoot, workingSubdir, allowRoot: true);
        if (!Directory.Exists(workDir))
        {
            return new DevBoxAgentResponse(Ok: false, Error: "Working subdirectory does not exist.");
        }

        return await RunExecProcessAsync(devBoxKey, targetRoot, executable.Trim(), args, workDir, timeoutSeconds, ct).ConfigureAwait(false);
    }

    private static async Task<DevBoxAgentResponse> RunExecProcessAsync(
        string devBoxKey,
        string targetRoot,
        string exe,
        string[] args,
        string workDir,
        int timeoutSeconds,
        CancellationToken ct)
    {
        var env = BuildOverlayEnvironment(devBoxKey, targetRoot, exe);
        var sw = Stopwatch.StartNew();
        try
        {
            var req = new SandboxProcessRequest(exe, args, workDir, env.Count > 0 ? env : null, TimeSpan.FromSeconds(Math.Clamp(timeoutSeconds, 1, 1800)));
            var res = await SandboxProcessRunner.RunAsync(req, ct).ConfigureAwait(false);
            return new DevBoxAgentResponse(Ok: true, CommandResult: new DevBoxCommandResult(res.ExitCode, DevBoxWorkspacePaths.Clip(res.Output), DevBoxWorkspacePaths.Clip(res.Error), sw.ElapsedMilliseconds, false));
        }
        catch (TimeoutException ex)
        {
            return new DevBoxAgentResponse(Ok: false, Error: ex.Message, CommandResult: new DevBoxCommandResult(-1, string.Empty, ex.Message, sw.ElapsedMilliseconds, true));
        }
    }

    private static Dictionary<string, string> BuildOverlayEnvironment(string devBoxKey, string targetRoot, string executable)
    {
        var env = new Dictionary<string, string>(StringComparer.Ordinal);
        var exeName = Path.GetFileName(executable.Trim());
        if (OperatingSystem.IsLinux() && string.Equals(exeName, "dotnet", StringComparison.OrdinalIgnoreCase) && (targetRoot.StartsWith("/workspaces", StringComparison.Ordinal) || Directory.Exists("/tmp/intochat-build")))
        {
            var overlayRoot = Environment.GetEnvironmentVariable("INTOCHAT_BUILD_OVERLAY_ROOT");
            overlayRoot = string.IsNullOrWhiteSpace(overlayRoot) ? "/tmp/intochat-build" : overlayRoot;
            var projectOverlay = Path.Combine(overlayRoot, DevBoxWorkspacePaths.SanitizeSegment(devBoxKey), "obj") + "/";
            Directory.CreateDirectory(projectOverlay);
            env["MSBuildProjectExtensionsPath"] = projectOverlay;
            env["BaseIntermediateOutputPath"] = projectOverlay;
        }

        return env;
    }

    private async Task<DevBoxAgentResponse> RoslynStateAsync(string devBoxKey, string? worktreeId, string targetRoot, CancellationToken ct)
    {
        var snap = await roslynEngine.GetStateAsync(targetRoot, ct).ConfigureAwait(false);
        return new DevBoxAgentResponse(Ok: true, RoslynState: new DevBoxRoslynState(devBoxKey, worktreeId, snap.SolutionOrProjectPath, snap.Ready, snap.ProjectCount, snap.DocumentCount, snap.LoadedReferencesCount, snap.ErrorCount, snap.WarningCount, 1, snap.Detail, clock.GetUtcNow()));
    }

    private async Task<DevBoxAgentResponse> RoslynSearchAsync(string targetRoot, string query, int limit, CancellationToken ct)
    {
        var hits = await roslynEngine.SearchSymbolsAsync(targetRoot, query, limit, ct).ConfigureAwait(false);
        return new DevBoxAgentResponse(Ok: true, Symbols: [.. hits.Select(static h => new DevBoxSymbolHit(h.SymbolId, h.Kind, h.Name, h.DisplayName, h.ProjectName, h.RelativePath, h.Line))]);
    }

    private async Task<DevBoxAgentResponse> RoslynOutlineAsync(string targetRoot, string relativePath, CancellationToken ct)
    {
        var outline = await roslynEngine.OutlineAsync(targetRoot, relativePath, ct).ConfigureAwait(false);
        return new DevBoxAgentResponse(Ok: true, Outline: [.. outline.Select(static o => new DevBoxOutlineItem(o.SymbolId, o.Kind, o.Signature, o.Line, o.Depth))]);
    }

    private async Task<DevBoxAgentResponse> RoslynCallersAsync(string targetRoot, string symbolId, int limit, CancellationToken ct)
    {
        var callers = await roslynEngine.CallersOfAsync(targetRoot, symbolId, limit, ct).ConfigureAwait(false);
        return new DevBoxAgentResponse(Ok: true, Callers: [.. callers.Select(static c => new DevBoxCallerHit(c.CallerSymbolId, c.CallerDisplayName, c.RelativePath, c.Line, c.ProjectName))]);
    }

    private async Task<DevBoxAgentResponse> RoslynDiagnosticsAsync(string targetRoot, string? relativePath, string? projectName, int limit, CancellationToken ct)
    {
        var diags = await roslynEngine.DiagnosticsAsync(targetRoot, relativePath, projectName, limit, ct).ConfigureAwait(false);
        return new DevBoxAgentResponse(Ok: true, Diagnostics: [.. diags.Select(static d => new DevBoxDiagnosticHit(d.Id, d.Severity, d.Message, d.RelativePath, d.Line, d.Column, d.IsSemantic))]);
    }

    private async Task<DevBoxAgentResponse> RoslynApplyEditsAsync(string targetRoot, DevBoxRoslynEdit[] edits, CancellationToken ct)
    {
        var mapped = edits.Select(static e => new RoslynWorktreeEdit((RoslynWorktreeEditKind)e.Kind, e.RelativePath, e.TypeName, e.MemberName, e.NamespaceName, e.Source, e.TypeKind, e.BaseTypes, e.StartLine, e.EndLine)).ToArray();
        var result = await roslynEngine.ApplyEditsAsync(targetRoot, mapped, ct).ConfigureAwait(false);
        return new DevBoxAgentResponse(Ok: result.Succeeded, Error: result.Succeeded ? null : result.Detail, EditResult: new DevBoxRoslynEditResult(result.Succeeded, result.TouchedFiles, [.. result.Diagnostics.Select(static d => new DevBoxDiagnosticHit(d.Id, d.Severity, d.Message, d.RelativePath, d.Line, d.Column, d.IsSemantic))], result.Diff, result.Detail));
    }

    private async Task<DevBoxAgentResponse> AspireStartAsync(string sessionKey, string targetRoot, string? appHostPath, string[]? extraArgs, CancellationToken ct)
        => new(Ok: true, AspireStatus: await aspireSupervisor.StartAsync(sessionKey, targetRoot, appHostPath, extraArgs, ct).ConfigureAwait(false));

    private async Task<DevBoxAgentResponse> AspireStopAsync(string sessionKey)
        => new(Ok: true, AspireStatus: await aspireSupervisor.StopAsync(sessionKey).ConfigureAwait(false));
}
