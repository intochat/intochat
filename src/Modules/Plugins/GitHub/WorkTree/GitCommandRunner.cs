using System.Text;
using System.Text.RegularExpressions;
using IntoChat.OS.Host.Execution;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Microsoft.GitHub.WorkTree;

internal sealed partial record ProcessOutput(int ExitCode, string StdOut, string StdErr);

internal sealed partial class GitCommandRunner
{
    private readonly WorkTreeOptions _options;
    private readonly ILogger _logger;
    private readonly Func<HostProcessRequest, CancellationToken, Task<ProcessOutput>> _processExecutor;

    public GitCommandRunner(
        WorkTreeOptions options,
        ILogger logger,
        Func<HostProcessRequest, CancellationToken, Task<(int ExitCode, string StdOut, string StdErr)>>? processExecutor = null)
    {
        _options = options;
        _logger = logger;
        _processExecutor = processExecutor is null
            ? ExecuteProcessAsync
            : async (request, ct) =>
            {
                var (exitCode, stdOut, stdErr) = await processExecutor(request, ct).ConfigureAwait(false);
                return new ProcessOutput(exitCode, stdOut, stdErr);
            };
    }

    public Task<ProcessOutput> RunSourceGitAsync(string sourcePath, bool allowLocalFileTransport, CancellationToken ct, params string[] gitSubArgs)
        => RunProcessAsync("git", BuildSourceGitArgs(sourcePath, allowLocalFileTransport, gitSubArgs), workingDirectory: sourcePath, ct: ct);

    public Task<ProcessOutput> RunLockedGitAsync(WorkTreeLease lease, bool allowLocalFileTransport, CancellationToken ct, params string[] gitSubArgs)
    {
        var protocolPolicy = allowLocalFileTransport ? "protocol.file.allow=always" : "protocol.file.allow=never";
        var args = new List<string>(gitSubArgs.Length + 8)
        {
            $"--git-dir={lease.RealGitDirPath}", $"--work-tree={lease.TreePath}",
            "-c", "core.fsmonitor=false", "-c", "core.hooksPath=/dev/null", "-c", protocolPolicy,
        };
        args.AddRange(gitSubArgs);
        return RunProcessAsync("git", args, workingDirectory: lease.TreePath, ct: ct);
    }

    public async Task PushWithEphemeralTokenAsync(
        GitHubRepository repository, string worktreePath, string branchName, string commitSha,
        bool force, string bearerToken, CancellationToken ct)
    {
        ValidateGitPushInputs(branchName, commitSha);
        var validatedWorktreePath = ValidateLocalWorktreePath(worktreePath);
        var basicAuth = Convert.ToBase64String(Encoding.ASCII.GetBytes($"x-access-token:{bearerToken}"));
        var remoteUrl = $"https://github.com/{Uri.EscapeDataString(repository.Owner)}/{Uri.EscapeDataString(repository.Name)}.git";
        var args = BuildPushArgs(validatedWorktreePath, remoteUrl, branchName, commitSha, force);
        var extraEnvironment = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["GIT_CONFIG_GLOBAL"] = "/dev/null",
            ["GIT_CONFIG_COUNT"] = "1",
            ["GIT_CONFIG_KEY_0"] = "http.https://github.com/.extraheader",
            ["GIT_CONFIG_VALUE_0"] = $"AUTHORIZATION: basic {basicAuth}",
        };

        ProcessOutput output;
        try { output = await RunProcessAsync("git", args, validatedWorktreePath, ct, extraEnvironment).ConfigureAwait(false); }
        catch (TimeoutException)
        {
            throw new GitHubUnavailableException($"Native git push timed out after {_options.CommandTimeout.TotalSeconds:0.#}s and the child process was terminated.");
        }

        if (output.ExitCode != 0)
        {
            var rawDetail = string.IsNullOrWhiteSpace(output.StdErr) ? output.StdOut.Trim() : output.StdErr.Trim();
            throw new GitHubUnavailableException($"Git push to '{repository.Owner}/{repository.Name}' failed (exit {output.ExitCode}): {RedactToken(rawDetail, bearerToken, basicAuth)}");
        }
    }

    private static List<string> BuildPushArgs(string validatedWorktreePath, string remoteUrl, string branchName, string commitSha, bool force)
    {
        var args = new List<string>(24)
        {
            "-C", validatedWorktreePath, "-c", "core.fsmonitor=false", "-c", "core.hooksPath=/dev/null",
            "-c", "protocol.file.allow=never", "-c", "http.sslVerify=true", "-c", "http.proxy=",
            "-c", "http.https://github.com/.proxy=", "-c", "credential.helper=", "-c", "core.askPass=",
            "push", "--no-verify",
        };
        if (force) { args.Add("--force"); }
        args.Add("--");
        args.Add(remoteUrl);
        args.Add($"{commitSha}:refs/heads/{branchName}");
        return args;
    }

    public async Task<ProcessOutput> RunGhFromEmptyDirAsync(CancellationToken ct, params string[] arguments)
    {
        var emptyDir = Path.Combine(Path.GetTempPath(), "intochat-gh-empty-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(emptyDir);
        try { return await RunProcessAsync("gh", arguments, workingDirectory: emptyDir, ct: ct).ConfigureAwait(false); }
        finally
        {
            try { Directory.Delete(emptyDir, recursive: true); }
            catch (Exception ex) when (ex is not OperationCanceledException) { WarnGhTempDirCleanupFailed(_logger, ex); }
        }
    }

    public async Task VerifyCSharpFormattingAsync(string treeRoot, IReadOnlyList<RepoPath> changedPaths, CancellationToken ct)
    {
        if (!_options.VerifyFormatting) { return; }
        var existingCSharp = changedPaths.Where(static p => p.IsCSharp).Select(static p => p.Value)
            .Where(rel => File.Exists(Path.Combine(treeRoot, rel.Replace('/', Path.DirectorySeparatorChar)))).ToArray();
        if (existingCSharp.Length == 0) { return; }

        var args = new List<string>(existingCSharp.Length + 8) { "format", "whitespace", ".", "--folder", "--verify-no-changes", "--verbosity", "minimal", "--include" };
        args.AddRange(existingCSharp);
        var result = await RunProcessAsync("dotnet", args, workingDirectory: treeRoot, ct: ct).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            var detail = string.IsNullOrWhiteSpace(result.StdErr) ? result.StdOut.Trim() : result.StdErr.Trim();
            throw new InvalidOperationException($"Pre-approval quality gate failed `dotnet format whitespace --verify-no-changes`: {detail}");
        }
    }

    public static void EnsureSuccess(ProcessOutput output, string action)
    {
        if (output.ExitCode != 0)
        {
            var detail = string.IsNullOrWhiteSpace(output.StdErr) ? output.StdOut.Trim() : output.StdErr.Trim();
            throw new InvalidOperationException($"Failed to {action} (exit {output.ExitCode}): {detail}");
        }
    }

    internal static void ValidateGitPushInputs(string branchName, string commitSha)
    {
        if (string.IsNullOrWhiteSpace(commitSha) || !CommitShaPattern().IsMatch(commitSha))
        {
            throw new ArgumentException("CommitSha must be a 40-character SHA-1 or 64-character SHA-256 hex digest.", nameof(commitSha));
        }
        if (!BranchName.TryParse(branchName, out _))
        {
            throw new ArgumentException($"Branch name '{branchName}' is not a valid git ref.", nameof(branchName));
        }
    }

    internal static string ValidateLocalWorktreePath(string rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath) || !Path.IsPathFullyQualified(rawPath))
        {
            throw new ArgumentException("LocalWorktreePath must be a fully qualified path.", nameof(rawPath));
        }
        var fullPath = Path.GetFullPath(rawPath);
        if (!Directory.Exists(fullPath)) { throw new ArgumentException($"LocalWorktreePath '{fullPath}' does not exist.", nameof(rawPath)); }
        var dotGit = Path.Combine(fullPath, ".git");
        if (!File.Exists(dotGit) && !Directory.Exists(dotGit))
        {
            throw new ArgumentException($"LocalWorktreePath '{fullPath}' is not a git repository or worktree (missing .git).", nameof(rawPath));
        }
        return fullPath;
    }

    internal static string RedactToken(string text, string bearer, string basicAuth)
    {
        if (string.IsNullOrEmpty(text)) { return text; }
        var result = string.IsNullOrEmpty(bearer) ? text : text.Replace(bearer, "[REDACTED]", StringComparison.Ordinal);
        return string.IsNullOrEmpty(basicAuth) ? result : result.Replace(basicAuth, "[REDACTED]", StringComparison.Ordinal);
    }

    private static async Task<ProcessOutput> ExecuteProcessAsync(HostProcessRequest request, CancellationToken ct)
    {
        var result = await HostProcess.RunAsync(request, ct).ConfigureAwait(false);
        return new ProcessOutput(result.ExitCode, result.Output, result.Error);
    }

    private Task<ProcessOutput> RunProcessAsync(
        string fileName, IReadOnlyList<string> arguments, string workingDirectory, CancellationToken ct,
        IReadOnlyDictionary<string, string>? extraEnvironment = null)
    {
        var effectivePath = BuildEffectivePath();
        var resolvedExecutable = ResolveToolExecutable(fileName);
        var environment = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["GIT_TERMINAL_PROMPT"] = "0",
            ["GCM_INTERACTIVE"] = "never",
            ["GIT_CONFIG_NOSYSTEM"] = "1",
            ["GH_PROMPT_DISABLED"] = "1",
        };
        if (!string.IsNullOrWhiteSpace(effectivePath)) { environment["PATH"] = effectivePath; }
        if (extraEnvironment is not null) { foreach (var (key, value) in extraEnvironment) { environment[key] = value; } }
        return _processExecutor(new HostProcessRequest(resolvedExecutable, arguments)
        {
            WorkingDirectory = workingDirectory,
            Environment = environment,
            OutputEncoding = Encoding.UTF8,
            Timeout = _options.CommandTimeout,
        }, ct);
    }

    private string ResolveToolExecutable(string fileName)
    {
        if (Path.IsPathRooted(fileName) || string.IsNullOrWhiteSpace(_options.ToolPath)) { return fileName; }
        foreach (var rawDir in _options.ToolPath.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (ExecutableLocator.TryResolve(Path.Combine(rawDir.Trim('"'), fileName), out var resolved)) { return resolved; }
        }
        return ExecutableLocator.Resolve(fileName) ?? fileName;
    }

    private string? BuildEffectivePath()
    {
        var currentPath = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(_options.ToolPath)) { return currentPath; }
        return string.IsNullOrWhiteSpace(currentPath) ? _options.ToolPath : _options.ToolPath + Path.PathSeparator + currentPath;
    }

    private static List<string> BuildSourceGitArgs(string sourcePath, bool allowLocalFileTransport, params string[] gitSubArgs)
    {
        var protocolPolicy = allowLocalFileTransport ? "protocol.file.allow=always" : "protocol.file.allow=never";
        var args = new List<string>(gitSubArgs.Length + 8) { "-C", sourcePath, "-c", "core.fsmonitor=false", "-c", "core.hooksPath=/dev/null", "-c", protocolPolicy };
        args.AddRange(gitSubArgs);
        return args;
    }

    [GeneratedRegex(@"^[0-9a-fA-F]{40}(?:[0-9a-fA-F]{24})?\z", RegexOptions.CultureInvariant)]
    private static partial Regex CommitShaPattern();

    [LoggerMessage(Level = LogLevel.Warning, Message = "Best-effort cleanup of empty gh working directory failed.")]
    private static partial void WarnGhTempDirCleanupFailed(ILogger logger, Exception exception);
}
