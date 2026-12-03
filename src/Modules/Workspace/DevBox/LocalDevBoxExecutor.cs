using System.Diagnostics;
using System.Globalization;
using System.Security;
using System.Text;
using DigitalBrain.Capabilities.Storage.Confinement;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Workspace.DevBox;

internal sealed class LocalDevBoxExecutor(
    IProcessRunner processes,
    IServiceProvider services,
    DevBoxAspireLocalSupervisor aspireSupervisor,
    TimeProvider clock,
    ILogger<LocalDevBoxExecutor> logger) : ILocalDevBoxExecutor
{
    private const int MaxOutputChars = 64_000;
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public async Task<DevBoxAgentResponse> ExecuteAsync(DevBoxAgentRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();

        try
        {
            var repoRoot = ResolveRepoRoot(request);
            var targetRoot = ResolveTargetRoot(repoRoot, request.WorktreeId);
            var op = (request.Operation ?? string.Empty).Trim().ToLowerInvariant();

            return op switch
            {
                "ensure-ready" or "status" => await StatusAsync(repoRoot, targetRoot, ct).ConfigureAwait(false),
                "hibernate" => new DevBoxAgentResponse(Ok: true, WorkspaceRoot: repoRoot),
                "git-init" => await GitInitAsync(repoRoot, request.DefaultBranch ?? "main", ct).ConfigureAwait(false),
                "git-clone" => await GitCloneAsync(repoRoot, request.RepoSlugOrUrl, request.Branch, request.GitToken, ct).ConfigureAwait(false),
                "fork-worktree" => await ForkWorktreeAsync(repoRoot, request.Branch, request.BaseRef ?? "main", ct).ConfigureAwait(false),
                "git-diff" => await GitDiffAsync(targetRoot, ct).ConfigureAwait(false),
                "git-commit" => await GitCommitAsync(targetRoot, request.CommitMessage, ct).ConfigureAwait(false),
                "git-push" => await GitPushAsync(targetRoot, request.Branch, request.ExpectedCommitSha, request.GitToken, ct).ConfigureAwait(false),
                "list-files" => ListFiles(targetRoot, request.RelativeDir),
                "read-file" => await ReadFileAsync(targetRoot, request.RelativePath, ct).ConfigureAwait(false),
                "write-file" => await WriteFileAsync(targetRoot, request.RelativePath, request.Content ?? string.Empty, ct).ConfigureAwait(false),
                "exec" => await ExecAsync(request.DevBoxKey, targetRoot, request.Executable, request.Args ?? [], request.WorkingSubdir, request.TimeoutSeconds, ct).ConfigureAwait(false),
                "roslyn.state" => await RoslynStateAsync(request.DevBoxKey, request.WorktreeId, targetRoot, ct).ConfigureAwait(false),
                "roslyn.search" => await RoslynSearchAsync(targetRoot, request.SymbolQuery ?? "", request.Limit, ct).ConfigureAwait(false),
                "roslyn.outline" => await RoslynOutlineAsync(targetRoot, request.RelativePath ?? "", ct).ConfigureAwait(false),
                "roslyn.callers" => await RoslynCallersAsync(targetRoot, request.SymbolId ?? "", request.Limit, ct).ConfigureAwait(false),
                "roslyn.diagnostics" => await RoslynDiagnosticsAsync(targetRoot, request.RelativePath, request.ProjectName, request.Limit, ct).ConfigureAwait(false),
                "roslyn.apply-edits" => await RoslynApplyEditsAsync(targetRoot, request.Edits ?? [], ct).ConfigureAwait(false),
                "aspire.start" => await AspireStartAsync(request, targetRoot, ct).ConfigureAwait(false),
                "aspire.stop" => await AspireStopAsync(request).ConfigureAwait(false),
                "aspire.resources" => new DevBoxAgentResponse(Ok: true, AspireResources: aspireSupervisor.GetResources(SessionKey(request))),
                "aspire.traces" => new DevBoxAgentResponse(Ok: true, AspireSpans: aspireSupervisor.GetTraces(SessionKey(request), request.Limit, request.ErrorsOnly)),
                "aspire.logs" => new DevBoxAgentResponse(Ok: true, AspireLogs: aspireSupervisor.GetLogs(SessionKey(request), request.ResourceName, request.Limit)),
                _ => new DevBoxAgentResponse(Ok: false, Error: $"Unsupported DevBox operation '{request.Operation}'."),
            };
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is ConfinementDenied or SecurityException or UnauthorizedAccessException or IOException or ArgumentException or InvalidOperationException or TimeoutException)
        {
            logger.LogWarning(ex, "Local DevBox operation '{Operation}' failed for '{Key}'.", request.Operation, request.DevBoxKey);
            return new DevBoxAgentResponse(Ok: false, Error: ex.Message);
        }
    }

    private IDevBoxRoslynEngine RequireRoslynEngine()
        => services.GetService<IDevBoxRoslynEngine>()
            ?? throw new InvalidOperationException("Roslyn engine (IDevBoxRoslynEngine) is not registered in this host.");

    private static string ResolveRepoRoot(DevBoxAgentRequest request)
    {
        if (!string.IsNullOrWhiteSpace(request.WorkspaceRoot))
        {
            var custom = PathConfinement.Normalize(request.WorkspaceRoot);
            Directory.CreateDirectory(custom);
            return custom;
        }

        var baseRoot = Environment.GetEnvironmentVariable("INTOCHAT_DEVBOX_WORKSPACES_ROOT");
        if (string.IsNullOrWhiteSpace(baseRoot))
        {
            baseRoot = Directory.Exists("/workspaces")
                ? "/workspaces"
                : Path.Combine(Path.GetTempPath(), "intochat-devbox-workspaces");
        }

        var normalizedBase = PathConfinement.Normalize(baseRoot);
        Directory.CreateDirectory(normalizedBase);

        var brainSeg = SanitizeSegment(string.IsNullOrWhiteSpace(request.BrainId) ? "default" : request.BrainId);
        var keySeg = SanitizeSegment(string.IsNullOrWhiteSpace(request.DevBoxKey) ? "main" : request.DevBoxKey);
        var combined = PathConfinement.ResolveUnder(normalizedBase, Path.Combine(brainSeg, keySeg), refuseLinks: true);
        Directory.CreateDirectory(combined);
        return combined;
    }

    private static string ResolveTargetRoot(string repoRoot, string? worktreeId)
    {
        if (string.IsNullOrWhiteSpace(worktreeId))
        {
            return repoRoot;
        }

        var wtSeg = SanitizeSegment(worktreeId);
        var wtPath = PathConfinement.ResolveUnder(repoRoot, Path.Combine(".worktrees", wtSeg), refuseLinks: true);
        if (!Directory.Exists(wtPath))
        {
            throw new DirectoryNotFoundException($"Worktree '{worktreeId}' does not exist under workspace.");
        }

        return wtPath;
    }

    private static string ResolveConfinedTarget(string root, string? rawRelative, bool allowRoot)
    {
        var trimmed = (rawRelative ?? string.Empty).Trim();
        if (trimmed.Length == 0 || string.Equals(trimmed, ".", StringComparison.Ordinal))
        {
            if (!allowRoot)
            {
                throw new SecurityException("A non-root relative path is required.");
            }

            PathConfinement.RequireNoLinks(root);
            return root;
        }

        if (!PathConfinement.TryNormalizeRelative(trimmed, out var safeRel))
        {
            throw new SecurityException($"Path gate rejected invalid or escaping path '{rawRelative}'.");
        }

        return PathConfinement.ResolveUnder(root, safeRel, refuseLinks: true);
    }

    private async Task<DevBoxAgentResponse> StatusAsync(string repoRoot, string targetRoot, CancellationToken ct)
    {
        string? branch = null;
        string? headSha = null;
        if (Directory.Exists(Path.Combine(targetRoot, ".git")) || File.Exists(Path.Combine(targetRoot, ".git")))
        {
            var branchRes = await RunGitAsync(targetRoot, ["rev-parse", "--abbrev-ref", "HEAD"], ct: ct).ConfigureAwait(false);
            if (branchRes.ExitCode == 0)
            {
                branch = branchRes.Output.Trim();
            }

            var shaRes = await RunGitAsync(targetRoot, ["rev-parse", "HEAD"], ct: ct).ConfigureAwait(false);
            if (shaRes.ExitCode == 0)
            {
                headSha = shaRes.Output.Trim();
            }
        }

        return new DevBoxAgentResponse(Ok: true, WorkspaceRoot: repoRoot, ActiveBranch: branch, HeadSha: headSha);
    }

    private async Task<DevBoxAgentResponse> GitInitAsync(string repoRoot, string defaultBranch, CancellationToken ct)
    {
        var branch = ValidateGitRef(defaultBranch);
        var init = await RunGitAsync(repoRoot, ["init", "-b", branch], ct: ct).ConfigureAwait(false);
        if (init.ExitCode != 0)
        {
            init = await RunGitAsync(repoRoot, ["init"], ct: ct).ConfigureAwait(false);
            if (init.ExitCode != 0)
            {
                return new DevBoxAgentResponse(Ok: false, Error: init.Detail);
            }

            var checkout = await RunGitAsync(repoRoot, ["checkout", "-B", branch], ct: ct).ConfigureAwait(false);
            if (checkout.ExitCode != 0)
            {
                return new DevBoxAgentResponse(Ok: false, Error: checkout.Detail);
            }
        }

        await EnsureGitAuthorAsync(repoRoot, ct).ConfigureAwait(false);
        EnsureGitBuildExcludes(repoRoot);
        var headCheck = await RunGitAsync(repoRoot, ["rev-parse", "--verify", "HEAD"], ct: ct).ConfigureAwait(false);
        if (headCheck.ExitCode != 0)
        {
            _ = await RunGitAsync(repoRoot, ["commit", "--allow-empty", "-m", "chore: initialize repository"], ct: ct).ConfigureAwait(false);
            headCheck = await RunGitAsync(repoRoot, ["rev-parse", "HEAD"], ct: ct).ConfigureAwait(false);
        }

        var headSha = headCheck.ExitCode == 0 ? headCheck.Output.Trim() : null;
        return new DevBoxAgentResponse(Ok: true, WorkspaceRoot: repoRoot, ActiveBranch: branch, HeadSha: headSha);
    }

    private void EnsureGitBuildExcludes(string repoRoot)
    {
        try
        {
            var excludePath = Path.Combine(repoRoot, ".git", "info", "exclude");
            var infoDir = Path.GetDirectoryName(excludePath);
            if (string.IsNullOrEmpty(infoDir) || !Directory.Exists(Path.Combine(repoRoot, ".git")))
            {
                return;
            }

            Directory.CreateDirectory(infoDir);
            var existing = File.Exists(excludePath) ? File.ReadAllText(excludePath) : string.Empty;
            if (!existing.Contains("[Bb]in/", StringComparison.Ordinal))
            {
                var additions = "\n[Bb]in/\n[Oo]bj/\n.worktrees/\nTestResults/\n.vs/\n";
                File.AppendAllText(excludePath, additions);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogDebug(ex, "Skipped .git/info/exclude update for {RepoRoot}.", repoRoot);
        }
    }

    private async Task<DevBoxAgentResponse> GitCloneAsync(string repoRoot, string? repoSlugOrUrl, string? branch, string? gitToken, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(repoSlugOrUrl))
        {
            throw new ArgumentException("Repository slug or URL is required.", nameof(repoSlugOrUrl));
        }

        var cloneUrl = NormalizeRepoUrl(repoSlugOrUrl.Trim());
        var args = new List<string> { "clone" };
        if (!string.IsNullOrWhiteSpace(branch))
        {
            args.Add("--branch");
            args.Add(ValidateGitRef(branch));
        }

        args.Add(cloneUrl);
        args.Add(".");

        var res = await RunGitWithAskPassAsync(repoRoot, args, gitToken, timeoutSeconds: 600, ct).ConfigureAwait(false);
        if (res.ExitCode != 0)
        {
            return new DevBoxAgentResponse(Ok: false, Error: res.Detail);
        }

        await EnsureGitAuthorAsync(repoRoot, ct).ConfigureAwait(false);
        return await StatusAsync(repoRoot, repoRoot, ct).ConfigureAwait(false);
    }

    private async Task<DevBoxAgentResponse> ForkWorktreeAsync(string repoRoot, string? branchName, string baseRef, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(branchName))
        {
            throw new ArgumentException("Branch name is required.", nameof(branchName));
        }

        var safeBranch = ValidateGitRef(branchName);
        var safeBase = ValidateGitRef(baseRef);
        var wtId = $"wt-{SanitizeSegment(safeBranch)}-{Guid.NewGuid().ToString("N")[..6]}";
        var worktreesDir = PathConfinement.ResolveUnder(repoRoot, ".worktrees", refuseLinks: true);
        Directory.CreateDirectory(worktreesDir);
        var wtPath = PathConfinement.ResolveUnder(worktreesDir, wtId, refuseLinks: true);

        var add = await RunGitAsync(repoRoot, ["worktree", "add", "-b", safeBranch, wtPath, safeBase], ct: ct).ConfigureAwait(false);
        if (add.ExitCode != 0)
        {
            add = await RunGitAsync(repoRoot, ["worktree", "add", wtPath, safeBranch], ct: ct).ConfigureAwait(false);
            if (add.ExitCode != 0)
            {
                await ReleaseExistingBranchWorktreeAsync(repoRoot, worktreesDir, safeBranch, ct).ConfigureAwait(false);
                add = await RunGitAsync(repoRoot, ["worktree", "add", "-f", "-B", safeBranch, wtPath, safeBase], ct: ct).ConfigureAwait(false);
                if (add.ExitCode != 0)
                {
                    return new DevBoxAgentResponse(Ok: false, Error: add.Detail);
                }
            }
        }

        var shaRes = await RunGitAsync(wtPath, ["rev-parse", "HEAD"], ct: ct).ConfigureAwait(false);
        var baseSha = shaRes.ExitCode == 0 ? shaRes.Output.Trim() : string.Empty;

        var lease = new WorktreeLease(
            WorktreeId: wtId,
            BranchName: safeBranch,
            BaseRef: safeBase,
            BaseSha: baseSha,
            RelativePath: $".worktrees/{wtId}",
            CreatedAt: clock.GetUtcNow());

        return new DevBoxAgentResponse(
            Ok: true,
            WorkspaceRoot: repoRoot,
            CreatedWorktree: lease,
            ActiveBranch: safeBranch,
            HeadSha: baseSha);
    }

    private async Task ReleaseExistingBranchWorktreeAsync(string repoRoot, string worktreesDir, string safeBranch, CancellationToken ct)
    {
        var list = await RunGitAsync(repoRoot, ["worktree", "list", "--porcelain"], ct: ct).ConfigureAwait(false);
        if (list.ExitCode != 0 || string.IsNullOrWhiteSpace(list.Output))
        {
            return;
        }

        var targetRef = $"refs/heads/{safeBranch}";
        string? currentPath = null;
        foreach (var rawLine in list.Output.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.StartsWith("worktree ", StringComparison.Ordinal))
            {
                currentPath = line["worktree ".Length..].Trim();
            }
            else if (line.StartsWith("branch ", StringComparison.Ordinal) && currentPath is not null)
            {
                var branchRef = line["branch ".Length..].Trim();
                if (string.Equals(branchRef, targetRef, StringComparison.OrdinalIgnoreCase))
                {
                    var normalizedCurrent = PathConfinement.Normalize(currentPath);
                    if (PathConfinement.IsInside(normalizedCurrent, worktreesDir)
                        && !string.Equals(normalizedCurrent, PathConfinement.Normalize(worktreesDir), StringComparison.OrdinalIgnoreCase))
                    {
                        _ = await RunGitAsync(repoRoot, ["worktree", "remove", "--force", normalizedCurrent], ct: ct).ConfigureAwait(false);
                    }
                }
            }
            else if (line.Length == 0)
            {
                currentPath = null;
            }
        }

        _ = await RunGitAsync(repoRoot, ["worktree", "prune"], ct: ct).ConfigureAwait(false);
    }

    private async Task<DevBoxAgentResponse> GitDiffAsync(string targetRoot, CancellationToken ct)
    {
        var diff = await RunGitAsync(targetRoot, ["diff", "HEAD"], ct: ct).ConfigureAwait(false);
        if (diff.ExitCode != 0)
        {
            diff = await RunGitAsync(targetRoot, ["diff"], ct: ct).ConfigureAwait(false);
        }

        return diff.ExitCode == 0
            ? new DevBoxAgentResponse(Ok: true, Diff: Clip(diff.Output))
            : new DevBoxAgentResponse(Ok: false, Error: diff.Detail);
    }

    private async Task<DevBoxAgentResponse> GitCommitAsync(string targetRoot, string? message, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            throw new ArgumentException("Commit message is required.", nameof(message));
        }

        await EnsureGitAuthorAsync(targetRoot, ct).ConfigureAwait(false);
        var add = await RunGitAsync(targetRoot, ["add", "-A"], ct: ct).ConfigureAwait(false);
        if (add.ExitCode != 0)
        {
            return new DevBoxAgentResponse(Ok: false, Error: add.Detail);
        }

        var commit = await RunGitAsync(targetRoot, ["commit", "-m", message.Trim()], ct: ct).ConfigureAwait(false);
        if (commit.ExitCode != 0
            && !commit.Detail.Contains("nothing to commit", StringComparison.OrdinalIgnoreCase))
        {
            return new DevBoxAgentResponse(Ok: false, Error: commit.Detail);
        }

        var sha = await RunGitAsync(targetRoot, ["rev-parse", "HEAD"], ct: ct).ConfigureAwait(false);
        return sha.ExitCode == 0
            ? new DevBoxAgentResponse(Ok: true, CommitSha: sha.Output.Trim(), HeadSha: sha.Output.Trim())
            : new DevBoxAgentResponse(Ok: false, Error: sha.Detail);
    }

    private async Task<DevBoxAgentResponse> GitPushAsync(string targetRoot, string? branch, string? expectedCommitSha, string? gitToken, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(branch) || string.IsNullOrWhiteSpace(expectedCommitSha))
        {
            throw new ArgumentException("Branch and expectedCommitSha are required for GitPush.");
        }

        var safeBranch = ValidateGitRef(branch);
        var head = await RunGitAsync(targetRoot, ["rev-parse", "HEAD"], ct: ct).ConfigureAwait(false);
        if (head.ExitCode != 0)
        {
            return new DevBoxAgentResponse(Ok: false, Error: head.Detail);
        }

        var actualSha = head.Output.Trim();
        if (!string.Equals(actualSha, expectedCommitSha.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return new DevBoxAgentResponse(Ok: false, Error: $"SHA mismatch before push: expected '{expectedCommitSha}', actual HEAD is '{actualSha}'.");
        }

        var push = await RunGitWithAskPassAsync(
            targetRoot,
            ["push", "origin", $"HEAD:refs/heads/{safeBranch}"],
            gitToken,
            timeoutSeconds: 300,
            ct).ConfigureAwait(false);

        return push.ExitCode == 0
            ? new DevBoxAgentResponse(Ok: true, CommitSha: actualSha, ActiveBranch: safeBranch)
            : new DevBoxAgentResponse(Ok: false, Error: push.Detail);
    }

    private static DevBoxAgentResponse ListFiles(string targetRoot, string? relativeDir)
    {
        var dir = ResolveConfinedTarget(targetRoot, relativeDir, allowRoot: true);
        if (!Directory.Exists(dir))
        {
            return new DevBoxAgentResponse(Ok: false, Error: "Directory does not exist inside workspace.");
        }

        var entries = new List<string>();
        foreach (var item in new DirectoryInfo(dir).EnumerateFileSystemInfos())
        {
            if (item.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                continue;
            }

            var rel = Path.GetRelativePath(targetRoot, item.FullName).Replace('\\', '/');
            entries.Add(item is DirectoryInfo ? rel + "/" : rel);
        }

        entries.Sort(StringComparer.Ordinal);
        return new DevBoxAgentResponse(Ok: true, Files: [.. entries]);
    }

    private static async Task<DevBoxAgentResponse> ReadFileAsync(string targetRoot, string? relativePath, CancellationToken ct)
    {
        var full = ResolveConfinedTarget(targetRoot, relativePath, allowRoot: false);
        if (!File.Exists(full))
        {
            return new DevBoxAgentResponse(Ok: false, Error: $"File '{relativePath}' does not exist.");
        }

        var text = await File.ReadAllTextAsync(full, Utf8NoBom, ct).ConfigureAwait(false);
        return new DevBoxAgentResponse(Ok: true, Content: text);
    }

    private static async Task<DevBoxAgentResponse> WriteFileAsync(string targetRoot, string? relativePath, string content, CancellationToken ct)
    {
        var full = ResolveConfinedTarget(targetRoot, relativePath, allowRoot: false);
        var parent = Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(parent))
        {
            Directory.CreateDirectory(parent);
            PathConfinement.RequireNoLinksBelow(targetRoot, parent);
        }

        await File.WriteAllTextAsync(full, content, Utf8NoBom, ct).ConfigureAwait(false);
        return new DevBoxAgentResponse(Ok: true);
    }

    private async Task<DevBoxAgentResponse> ExecAsync(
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

        var workDir = ResolveConfinedTarget(targetRoot, workingSubdir, allowRoot: true);
        if (!Directory.Exists(workDir))
        {
            return new DevBoxAgentResponse(Ok: false, Error: "Working subdirectory does not exist.");
        }

        var clampedTimeout = Math.Clamp(timeoutSeconds, 1, 1800);
        var env = new Dictionary<string, string>(StringComparer.Ordinal);
        var exeName = Path.GetFileName(executable.Trim());

        if (OperatingSystem.IsLinux()
            && string.Equals(exeName, "dotnet", StringComparison.OrdinalIgnoreCase)
            && (targetRoot.StartsWith("/workspaces", StringComparison.Ordinal) || Directory.Exists("/tmp/intochat-build")))
        {
            var overlayRoot = Environment.GetEnvironmentVariable("INTOCHAT_BUILD_OVERLAY_ROOT");
            if (string.IsNullOrWhiteSpace(overlayRoot))
            {
                overlayRoot = "/tmp/intochat-build";
            }

            var projectOverlay = Path.Combine(overlayRoot, SanitizeSegment(devBoxKey), "obj") + "/";
            Directory.CreateDirectory(projectOverlay);
            env["MSBuildProjectExtensionsPath"] = projectOverlay;
            env["BaseIntermediateOutputPath"] = projectOverlay;
        }

        using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(clampedTimeout), clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);
        var sw = Stopwatch.StartNew();
        try
        {
            var result = await processes.RunAsync(executable.Trim(), args, workDir, env.Count > 0 ? env : null, linked.Token).ConfigureAwait(false);
            sw.Stop();
            return new DevBoxAgentResponse(
                Ok: true,
                CommandResult: new DevBoxCommandResult(result.ExitCode, Clip(result.Output), Clip(result.Error), sw.ElapsedMilliseconds, TimedOut: false));
        }
        catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            sw.Stop();
            var message = $"Command '{executable}' exceeded {clampedTimeout}s timeout.";
            return new DevBoxAgentResponse(
                Ok: false,
                Error: message,
                CommandResult: new DevBoxCommandResult(-1, string.Empty, message, sw.ElapsedMilliseconds, TimedOut: true));
        }
        catch (TimeoutException ex)
        {
            sw.Stop();
            return new DevBoxAgentResponse(
                Ok: false,
                Error: ex.Message,
                CommandResult: new DevBoxCommandResult(-1, string.Empty, ex.Message, sw.ElapsedMilliseconds, TimedOut: true));
        }
    }

    private async Task<DevBoxAgentResponse> RoslynStateAsync(string devBoxKey, string? worktreeId, string targetRoot, CancellationToken ct)
    {
        var snap = await RequireRoslynEngine().GetStateAsync(targetRoot, ct).ConfigureAwait(false);
        return new DevBoxAgentResponse(
            Ok: true,
            RoslynState: new DevBoxRoslynState(
                devBoxKey,
                worktreeId,
                snap.SolutionOrProjectPath,
                snap.Ready,
                snap.ProjectCount,
                snap.DocumentCount,
                snap.LoadedReferencesCount,
                snap.ErrorCount,
                snap.WarningCount,
                1,
                snap.Detail,
                clock.GetUtcNow()));
    }

    private async Task<DevBoxAgentResponse> RoslynSearchAsync(string targetRoot, string query, int limit, CancellationToken ct)
    {
        var hits = await RequireRoslynEngine().SearchSymbolsAsync(targetRoot, query, limit, ct).ConfigureAwait(false);
        return new DevBoxAgentResponse(
            Ok: true,
            Symbols: [.. hits.Select(static h => new DevBoxSymbolHit(h.SymbolId, h.Kind, h.Name, h.DisplayName, h.ProjectName, h.RelativePath, h.Line))]);
    }

    private async Task<DevBoxAgentResponse> RoslynOutlineAsync(string targetRoot, string relativePath, CancellationToken ct)
    {
        var outline = await RequireRoslynEngine().OutlineAsync(targetRoot, relativePath, ct).ConfigureAwait(false);
        return new DevBoxAgentResponse(
            Ok: true,
            Outline: [.. outline.Select(static o => new DevBoxOutlineItem(o.SymbolId, o.Kind, o.Signature, o.Line, o.Depth))]);
    }

    private async Task<DevBoxAgentResponse> RoslynCallersAsync(string targetRoot, string symbolId, int limit, CancellationToken ct)
    {
        var callers = await RequireRoslynEngine().CallersOfAsync(targetRoot, symbolId, limit, ct).ConfigureAwait(false);
        return new DevBoxAgentResponse(
            Ok: true,
            Callers: [.. callers.Select(static c => new DevBoxCallerHit(c.CallerSymbolId, c.CallerDisplayName, c.RelativePath, c.Line, c.ProjectName))]);
    }

    private async Task<DevBoxAgentResponse> RoslynDiagnosticsAsync(
        string targetRoot,
        string? relativePath,
        string? projectName,
        int limit,
        CancellationToken ct)
    {
        var diags = await RequireRoslynEngine().DiagnosticsAsync(targetRoot, relativePath, projectName, limit, ct).ConfigureAwait(false);
        return new DevBoxAgentResponse(
            Ok: true,
            Diagnostics: [.. diags.Select(static d => new DevBoxDiagnosticHit(d.Id, d.Severity, d.Message, d.RelativePath, d.Line, d.Column, d.IsSemantic))]);
    }

    private async Task<DevBoxAgentResponse> RoslynApplyEditsAsync(string targetRoot, DevBoxRoslynEdit[] edits, CancellationToken ct)
    {
        var mapped = edits.Select(static e => new RoslynWorktreeEdit(
            (RoslynWorktreeEditKind)e.Kind,
            e.RelativePath,
            e.TypeName,
            e.MemberName,
            e.NamespaceName,
            e.Source,
            e.TypeKind,
            e.BaseTypes,
            e.StartLine,
            e.EndLine)).ToArray();

        var result = await RequireRoslynEngine().ApplyEditsAsync(targetRoot, mapped, ct).ConfigureAwait(false);
        return new DevBoxAgentResponse(
            Ok: result.Succeeded,
            Error: result.Succeeded ? null : result.Detail,
            EditResult: new DevBoxRoslynEditResult(
                result.Succeeded,
                result.TouchedFiles,
                [.. result.Diagnostics.Select(static d => new DevBoxDiagnosticHit(d.Id, d.Severity, d.Message, d.RelativePath, d.Line, d.Column, d.IsSemantic))],
                result.Diff,
                result.Detail));
    }

    private async Task<DevBoxAgentResponse> AspireStartAsync(DevBoxAgentRequest request, string targetRoot, CancellationToken ct)
    {
        var status = await aspireSupervisor.StartAsync(SessionKey(request), targetRoot, request.AppHostPath, request.ExtraArgs, ct).ConfigureAwait(false);
        return new DevBoxAgentResponse(Ok: true, AspireStatus: status);
    }

    private async Task<DevBoxAgentResponse> AspireStopAsync(DevBoxAgentRequest request)
    {
        var status = await aspireSupervisor.StopAsync(SessionKey(request)).ConfigureAwait(false);
        return new DevBoxAgentResponse(Ok: true, AspireStatus: status);
    }

    private static string SessionKey(DevBoxAgentRequest request)
        => DevBoxKeyCodec.SubTwinKey(request.DevBoxKey, request.WorktreeId);

    private async Task<HostProcessResult> RunGitAsync(string workDir, string[] args, int timeoutSeconds = 120, CancellationToken ct = default)
    {
        using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds), clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);
        return await processes.RunAsync("git", args, workDir, null, linked.Token).ConfigureAwait(false);
    }

    private async Task<HostProcessResult> RunGitWithAskPassAsync(
        string workDir,
        IReadOnlyList<string> args,
        string? token,
        int timeoutSeconds,
        CancellationToken ct)
    {
        using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds), clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);

        if (string.IsNullOrWhiteSpace(token))
        {
            return await processes.RunAsync(
                "git",
                [.. args],
                workDir,
                new Dictionary<string, string>(StringComparer.Ordinal) { ["GIT_TERMINAL_PROMPT"] = "0" },
                linked.Token).ConfigureAwait(false);
        }

        var tempDir = Directory.CreateTempSubdirectory("intochat-git-askpass-").FullName;
        try
        {
            string scriptPath;
            if (OperatingSystem.IsWindows())
            {
                scriptPath = Path.Combine(tempDir, "askpass.cmd");
                await File.WriteAllTextAsync(scriptPath, "@echo off\r\necho %INTOCHAT_EPHEMERAL_GIT_PASS%\r\n", Encoding.ASCII, ct).ConfigureAwait(false);
            }
            else
            {
                scriptPath = Path.Combine(tempDir, "askpass.sh");
                await File.WriteAllTextAsync(scriptPath, "#!/bin/sh\nprintf '%s\\n' \"$INTOCHAT_EPHEMERAL_GIT_PASS\"\n", Encoding.ASCII, ct).ConfigureAwait(false);
                File.SetUnixFileMode(scriptPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }

            var env = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["GIT_TERMINAL_PROMPT"] = "0",
                ["GIT_ASKPASS"] = scriptPath,
                ["INTOCHAT_EPHEMERAL_GIT_PASS"] = token,
            };

            return await processes.RunAsync("git", [.. args], workDir, env, linked.Token).ConfigureAwait(false);
        }
        finally
        {
            try
            {
                if (Directory.Exists(tempDir))
                {
                    Directory.Delete(tempDir, recursive: true);
                }
            }
            catch (IOException ex)
            {
                logger.LogDebug(ex, "Could not clean up temporary askpass directory '{TempDir}'.", tempDir);
            }
            catch (UnauthorizedAccessException ex)
            {
                logger.LogDebug(ex, "Could not clean up temporary askpass directory '{TempDir}'.", tempDir);
            }
        }
    }

    private async Task EnsureGitAuthorAsync(string repoRoot, CancellationToken ct)
    {
        var name = await RunGitAsync(repoRoot, ["config", "--get", "user.name"], ct: ct).ConfigureAwait(false);
        if (name.ExitCode != 0 || string.IsNullOrWhiteSpace(name.Output))
        {
            _ = await RunGitAsync(repoRoot, ["config", "user.name", "IntoChat DevBox"], ct: ct).ConfigureAwait(false);
        }

        var email = await RunGitAsync(repoRoot, ["config", "--get", "user.email"], ct: ct).ConfigureAwait(false);
        if (email.ExitCode != 0 || string.IsNullOrWhiteSpace(email.Output))
        {
            _ = await RunGitAsync(repoRoot, ["config", "user.email", "devbox@intochat.local"], ct: ct).ConfigureAwait(false);
        }
    }

    private static string NormalizeRepoUrl(string raw)
    {
        if (raw.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            || raw.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || raw.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
        {
            if (Uri.TryCreate(raw, UriKind.Absolute, out var uri) && !string.IsNullOrEmpty(uri.UserInfo))
            {
                throw new ArgumentException("Repository URL must not embed credentials.");
            }

            return raw;
        }

        if (!raw.Contains("://", StringComparison.Ordinal) && raw.Count(static c => c == '/') == 1 && !raw.Contains(' '))
        {
            return string.Create(CultureInfo.InvariantCulture, $"https://github.com/{raw}.git");
        }

        throw new ArgumentException($"Unsupported repository specification '{raw}'.");
    }

    private static string ValidateGitRef(string raw)
    {
        var trimmed = raw.Trim();
        if (string.IsNullOrWhiteSpace(trimmed)
            || trimmed.StartsWith('-')
            || trimmed.Contains("..", StringComparison.Ordinal)
            || trimmed.Any(static c => char.IsWhiteSpace(c) || char.IsControl(c)))
        {
            throw new ArgumentException($"Invalid git ref '{raw}'.");
        }

        return trimmed;
    }

    private static string SanitizeSegment(string raw)
    {
        var sb = new StringBuilder(raw.Length);
        foreach (var ch in raw)
        {
            if (char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_')
            {
                sb.Append(char.ToLowerInvariant(ch));
            }
            else
            {
                sb.Append('-');
            }
        }

        var cleaned = sb.ToString().Trim('-');
        return cleaned.Length == 0 ? "default" : (cleaned.Length <= 64 ? cleaned : cleaned[..64]);
    }

    private static string Clip(string text)
        => text.Length <= MaxOutputChars ? text : text[..MaxOutputChars];
}
