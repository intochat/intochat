using DigitalBrain;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Mcp;
using IntoChat.OS.Modules.Microsoft.GitHub;
using IntoChat.OS.Modules.Workspace.DevBox;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Workspace.Entities;

[Neuron("workspace.entity.vcs"), StatelessNeuron]
internal sealed partial class SourceControlEntityRouterNeuron(
    ICompartmentSlotPool? slotPool = null,
    ILogger<SourceControlEntityRouterNeuron>? logger = null) : Neuron, ISourceControlEntity
{
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<SourceControlEntityRouterNeuron>.Instance;

    public async Task<string> ReadDiffAsync(string target, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(target);
        var clean = target.Trim();
        var prDiff = await TryReadPrDiffAsync(clean, ct).ConfigureAwait(true);
        if (prDiff is not null) { return prDiff; }
        var mcpDiff = await TryCallGitHubMcpAsync(["get_pull_request_diff", "get_diff"], new() { ["target"] = clean }, ct).ConfigureAwait(true);
        if (!string.IsNullOrWhiteSpace(mcpDiff)) { return mcpDiff; }
        var slotDiff = await GitCliCommandRunner.TrySlotExecAsync(
            slotPool, Id.Brain.Value,
            clean.Contains('#', StringComparison.Ordinal) ? ["gh", "pr", "diff", clean] : ["git", "diff", clean],
            _logger, ct).ConfigureAwait(true);
        if (slotDiff is not null) { return slotDiff; }
        return Directory.Exists(clean) ? await GitCliCommandRunner.RunLocalGitAsync(clean, ["diff", "HEAD"], ct).ConfigureAwait(true) ?? string.Empty : string.Empty;
    }

    public async Task<string[]> ListChangedFilesAsync(string target, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(target);
        var clean = target.Trim();
        string[] cmd = clean.Contains('#', StringComparison.Ordinal)
            ? ["gh", "pr", "view", clean, "--json", "files", "--jq", ".files[].path"]
            : ["git", "diff", "--name-only", "HEAD"];
        var slotOut = await GitCliCommandRunner.TrySlotExecAsync(slotPool, Id.Brain.Value, cmd, _logger, ct).ConfigureAwait(true);
        if (!string.IsNullOrWhiteSpace(slotOut))
        {
            return [.. slotOut.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
        }
        if (Directory.Exists(clean))
        {
            var status = await GitCliCommandRunner.RunLocalGitAsync(clean, ["status", "--porcelain"], ct).ConfigureAwait(true);
            if (!string.IsNullOrWhiteSpace(status)) { return GitCliCommandRunner.ParsePorcelainFiles(status); }
        }
        var diff = await ReadDiffAsync(clean, ct).ConfigureAwait(true);
        return GitCliCommandRunner.ExtractDiffFilePaths(diff);
    }

    public async Task<string> CreateBranchAsync(string repository, string branchName, string? fromRef = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repository);
        ArgumentException.ThrowIfNullOrWhiteSpace(branchName);
        var branch = branchName.Trim();
        var mcpRes = await TryCallGitHubMcpAsync(["create_branch"], new(StringComparer.Ordinal)
        {
            ["repository"] = repository.Trim(),
            ["branch"] = branch,
            ["from_branch"] = fromRef?.Trim() ?? "main",
        }, ct).ConfigureAwait(true);
        if (!string.IsNullOrWhiteSpace(mcpRes)) { return branch; }
        string[] cmd = string.IsNullOrWhiteSpace(fromRef) ? ["git", "checkout", "-b", branch] : ["git", "checkout", "-b", branch, fromRef.Trim()];
        _ = await GitCliCommandRunner.TrySlotExecAsync(slotPool, Id.Brain.Value, cmd, _logger, ct).ConfigureAwait(true);
        return branch;
    }

    public async Task<SourceControlPullRequestResult> OpenPullRequestAsync(
        string repository, string title, string headBranch, string baseBranch, string body = "", CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repository);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentException.ThrowIfNullOrWhiteSpace(headBranch);
        ArgumentException.ThrowIfNullOrWhiteSpace(baseBranch);
        var repo = repository.Trim();
        var pr = await TryCreateGitHubPrAsync(repo, title, headBranch, baseBranch, body, ct).ConfigureAwait(true);
        if (pr is not null) { return pr; }
        var slotUrl = await GitCliCommandRunner.TrySlotExecAsync(slotPool, Id.Brain.Value,
            ["gh", "pr", "create", "--repo", repo, "--title", title, "--head", headBranch, "--base", baseBranch, "--body", body], _logger, ct).ConfigureAwait(true);
        if (slotUrl is not null) { return new(repo, 0, slotUrl.Trim(), title, headBranch, baseBranch); }
        throw new InvalidOperationException($"No connected GitHub MCP, IGitHubRepo, or active compartment slot is available to open a PR on '{repository}'.");
    }

    private async Task<string?> TryReadPrDiffAsync(string clean, CancellationToken ct)
    {
        if (!clean.Contains('#', StringComparison.Ordinal) || Context.ClassOf("github.pr") is null) { return null; }
        try { return await Brain.Get<IGitHubPullRequest>(clean).Diff(ct).ConfigureAwait(true); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogFallback(_logger, ex, clean);
            return null;
        }
    }

    private async Task<SourceControlPullRequestResult?> TryCreateGitHubPrAsync(
        string repo, string title, string headBranch, string baseBranch, string body, CancellationToken ct)
    {
        if (Context.ClassOf("github.repo") is null) { return null; }
        try
        {
            var pr = await Brain.Get<IGitHubRepo>(repo).CreatePullRequest(title, headBranch, baseBranch, body, draft: false, ct).ConfigureAwait(true);
            return new(repo, pr.Number, pr.Url, pr.Title, pr.HeadBranch, pr.BaseBranch);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogPrFallback(_logger, ex, repo);
            return null;
        }
    }

    private async Task<string?> TryCallGitHubMcpAsync(string[] toolCandidates, Dictionary<string, string> args, CancellationToken ct)
    {
        if (Context.ClassOf(IMcpToolConnection.TypeName) is null) { return null; }
        try
        {
            var mcp = Brain.Get<IMcpToolConnection>(IMcpToolConnection.KeyOf("github"));
            var state = await mcp.ReadState(ct).ConfigureAwait(true);
            if (!state.Connected) { return null; }
            var tool = state.Tools.FirstOrDefault(t => toolCandidates.Any(c => string.Equals(t.Name, c, StringComparison.OrdinalIgnoreCase)));
            if (tool is null) { return null; }
            var json = System.Text.Json.JsonSerializer.Serialize(args, IntoChat.OS.Modules.Apps.WorkspaceJsonContext.Default.DictionaryStringString);
            using var argsDoc = System.Text.Json.JsonDocument.Parse(json);
            var res = await mcp.Run(tool.Name, argsDoc.RootElement, ct).ConfigureAwait(true);
            return GitCliCommandRunner.ExtractMcpText(res);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogMcpFailed(_logger, ex);
            return null;
        }
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "IGitHubPullRequest.Diff fallback for '{Target}'.")]
    private static partial void LogFallback(ILogger logger, Exception error, string target);

    [LoggerMessage(Level = LogLevel.Debug, Message = "IGitHubRepo.CreatePullRequest fallback for '{Repo}'.")]
    private static partial void LogPrFallback(ILogger logger, Exception error, string repo);

    [LoggerMessage(Level = LogLevel.Debug, Message = "GitHub MCP dispatch failed.")]
    private static partial void LogMcpFailed(ILogger logger, Exception error);
}
