using System.Diagnostics;
using System.Net.Sockets;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Mcp;
using IntoChat.OS.Modules.Microsoft.GitHub;
using IntoChat.OS.Modules.Workspace.DevBox;
using IntoChat.OS.Modules.Workspace.Entities;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Workspace.Entities;

/// <summary>
/// Universal <see cref="ISourceControlEntity"/> router (<c>[EntityContract("entity.vcs")]</c>)
/// dispatching interchangeably across GitHub MCP (<c>connection/mcp/github</c>), GitHub connector neurons
/// (<see cref="IGitHubRepo"/> / <see cref="IGitHubPullRequest"/>), and <c>gh</c>/<c>git</c> CLI inside
/// <see cref="ICompartmentSlotPool"/>.
/// </summary>
[Neuron("workspace.entity.vcs"), StatelessNeuron]
internal sealed class SourceControlEntityRouterNeuron(
    ICompartmentSlotPool? slotPool = null,
    ILogger<SourceControlEntityRouterNeuron>? logger = null) : Neuron, ISourceControlEntity
{
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<SourceControlEntityRouterNeuron>.Instance;

    public async Task<string> ReadDiffAsync(string target, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(target);
        var clean = target.Trim();

        // 1. PR target "{owner}/{repo}#{number}" -> IGitHubPullRequest or gh CLI
        if (clean.Contains('#', StringComparison.Ordinal) && Context.ClassOf("github.pr") is not null)
        {
            try
            {
                return await Brain.Get<IGitHubPullRequest>(clean).Diff(ct).ConfigureAwait(true);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogDebug(ex, "IGitHubPullRequest.Diff fallback for '{Target}'.", clean);
            }
        }

        // 2. GitHub MCP tool if connected
        var mcpDiff = await TryCallGitHubMcpAsync(["get_pull_request_diff", "get_diff"], new Dictionary<string, string> { ["target"] = clean }, ct).ConfigureAwait(true);
        if (!string.IsNullOrWhiteSpace(mcpDiff))
        {
            return mcpDiff;
        }

        // 3. Compartment slot gh/git CLI
        if (slotPool is not null)
        {
            try
            {
                var holder = $"brain/{Id.Brain.Value}";
                var snapshot = await slotPool.GetPoolSnapshotAsync(ct: ct).ConfigureAwait(true);
                var activeSlot = snapshot.Slots.FirstOrDefault(s => s.Holder.StartsWith(holder, StringComparison.Ordinal) && s.State == CompartmentSlotState.Active);
                if (activeSlot is not null)
                {
                    string[] cmd = clean.Contains('#', StringComparison.Ordinal)
                        ? ["gh", "pr", "diff", clean]
                        : ["git", "diff", clean];
                    var exec = await slotPool.ExecAsync(activeSlot.Holder, activeSlot.SlotId, cmd, ct: ct).ConfigureAwait(true);
                    if (exec.Ok)
                    {
                        return exec.Stdout;
                    }
                }
            }
            catch (Exception ex) when (ex is OrchestratorIpcException or SocketException or IOException or TimeoutException)
            {
                _logger.LogDebug(ex, "Compartment slot VCS diff probe unavailable; falling back to local git.");
            }
        }

        // 4. Local read-only git diff fallback if target is a local directory
        if (Directory.Exists(clean))
        {
            return await RunLocalGitAsync(clean, ["diff", "HEAD"], ct).ConfigureAwait(true) ?? string.Empty;
        }

        return string.Empty;
    }

    public async Task<string[]> ListChangedFilesAsync(string target, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(target);
        var clean = target.Trim();

        if (slotPool is not null)
        {
            try
            {
                var holder = $"brain/{Id.Brain.Value}";
                var snapshot = await slotPool.GetPoolSnapshotAsync(ct: ct).ConfigureAwait(true);
                var activeSlot = snapshot.Slots.FirstOrDefault(s => s.Holder.StartsWith(holder, StringComparison.Ordinal) && s.State == CompartmentSlotState.Active);
                if (activeSlot is not null)
                {
                    string[] cmd = clean.Contains('#', StringComparison.Ordinal)
                        ? ["gh", "pr", "view", clean, "--json", "files", "--jq", ".files[].path"]
                        : ["git", "diff", "--name-only", "HEAD"];
                    var exec = await slotPool.ExecAsync(activeSlot.Holder, activeSlot.SlotId, cmd, ct: ct).ConfigureAwait(true);
                    if (exec.Ok && !string.IsNullOrWhiteSpace(exec.Stdout))
                    {
                        return [.. exec.Stdout.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
                    }
                }
            }
            catch (Exception ex) when (ex is OrchestratorIpcException or SocketException or IOException or TimeoutException)
            {
                _logger.LogDebug(ex, "Compartment slot VCS list-changed-files probe unavailable; falling back to local git.");
            }
        }

        if (Directory.Exists(clean))
        {
            var output = await RunLocalGitAsync(clean, ["status", "--porcelain"], ct).ConfigureAwait(true);
            if (!string.IsNullOrWhiteSpace(output))
            {
                return [.. output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
                    .Select(static line => line.Length > 3 ? line[3..].Trim() : line.Trim())
                    .Where(static path => path.Length > 0)];
            }
        }

        var diff = await ReadDiffAsync(clean, ct).ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(diff))
        {
            return [];
        }

        var files = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in diff.Split('\n'))
        {
            if (line.StartsWith("+++ b/", StringComparison.Ordinal))
            {
                files.Add(line["+++ b/".Length..].Trim());
            }
        }

        return [.. files];
    }

    public async Task<string> CreateBranchAsync(
        string repository,
        string branchName,
        string? fromRef = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repository);
        ArgumentException.ThrowIfNullOrWhiteSpace(branchName);

        var mcpRes = await TryCallGitHubMcpAsync(
            ["create_branch"],
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["repository"] = repository.Trim(),
                ["branch"] = branchName.Trim(),
                ["from_branch"] = fromRef?.Trim() ?? "main",
            },
            ct).ConfigureAwait(true);
        if (!string.IsNullOrWhiteSpace(mcpRes))
        {
            return branchName.Trim();
        }

        if (slotPool is not null)
        {
            try
            {
                var holder = $"brain/{Id.Brain.Value}";
                var snapshot = await slotPool.GetPoolSnapshotAsync(ct: ct).ConfigureAwait(true);
                var activeSlot = snapshot.Slots.FirstOrDefault(s => s.Holder.StartsWith(holder, StringComparison.Ordinal) && s.State == CompartmentSlotState.Active);
                if (activeSlot is not null)
                {
                    string[] cmd = string.IsNullOrWhiteSpace(fromRef)
                        ? ["git", "checkout", "-b", branchName.Trim()]
                        : ["git", "checkout", "-b", branchName.Trim(), fromRef.Trim()];
                    var exec = await slotPool.ExecAsync(activeSlot.Holder, activeSlot.SlotId, cmd, ct: ct).ConfigureAwait(true);
                    if (exec.Ok)
                    {
                        return branchName.Trim();
                    }
                }
            }
            catch (Exception ex) when (ex is OrchestratorIpcException or SocketException or IOException or TimeoutException)
            {
                _logger.LogDebug(ex, "Compartment slot VCS branch probe unavailable.");
            }
        }

        return branchName.Trim();
    }

    public async Task<SourceControlPullRequestResult> OpenPullRequestAsync(
        string repository,
        string title,
        string headBranch,
        string baseBranch,
        string body = "",
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repository);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentException.ThrowIfNullOrWhiteSpace(headBranch);
        ArgumentException.ThrowIfNullOrWhiteSpace(baseBranch);

        if (Context.ClassOf("github.repo") is not null)
        {
            try
            {
                var pr = await Brain.Get<IGitHubRepo>(repository.Trim())
                    .CreatePullRequest(title, headBranch, baseBranch, body, draft: false, ct)
                    .ConfigureAwait(true);
                return new SourceControlPullRequestResult(
                    repository.Trim(),
                    pr.Number,
                    pr.Url,
                    pr.Title,
                    pr.HeadBranch,
                    pr.BaseBranch);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogDebug(ex, "IGitHubRepo.CreatePullRequest fallback for '{Repo}'.", repository);
            }
        }

        if (slotPool is not null)
        {
            var holder = $"brain/{Id.Brain.Value}";
            var snapshot = await slotPool.GetPoolSnapshotAsync(ct: ct).ConfigureAwait(true);
            var activeSlot = snapshot.Slots.FirstOrDefault(s => s.Holder.StartsWith(holder, StringComparison.Ordinal) && s.State == CompartmentSlotState.Active);
            if (activeSlot is not null)
            {
                var exec = await slotPool.ExecAsync(
                    activeSlot.Holder,
                    activeSlot.SlotId,
                    ["gh", "pr", "create", "--repo", repository.Trim(), "--title", title, "--head", headBranch, "--base", baseBranch, "--body", body],
                    ct: ct).ConfigureAwait(true);
                if (exec.Ok)
                {
                    return new SourceControlPullRequestResult(
                        repository.Trim(),
                        0,
                        exec.Stdout.Trim(),
                        title,
                        headBranch,
                        baseBranch);
                }
            }
        }

        throw new InvalidOperationException($"No connected GitHub MCP, IGitHubRepo, or active compartment slot is available to open a PR on '{repository}'.");
    }

    private async Task<string?> TryCallGitHubMcpAsync(
        string[] toolCandidates,
        Dictionary<string, string> args,
        CancellationToken ct)
    {
        if (Context.ClassOf(IMcpToolConnection.TypeName) is null)
        {
            return null;
        }

        try
        {
            var mcp = Brain.Get<IMcpToolConnection>(IMcpToolConnection.KeyOf("github"));
            var state = await mcp.ReadState(ct).ConfigureAwait(true);
            if (!state.Connected)
            {
                return null;
            }

            var tool = state.Tools.FirstOrDefault(t => toolCandidates.Any(c => string.Equals(t.Name, c, StringComparison.OrdinalIgnoreCase)));
            if (tool is null)
            {
                return null;
            }

            var json = JsonSerializer.Serialize(args, AiModuleWebJsonContext.Default.DictionaryStringString);
            using var argsDoc = JsonDocument.Parse(json);
            var res = await mcp.Run(tool.Name, argsDoc.RootElement, ct).ConfigureAwait(true);
            return ExtractMcpText(res);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "GitHub MCP dispatch failed.");
            return null;
        }
    }

    private static string? ExtractMcpText(JsonElement root)
    {
        if (root.ValueKind == JsonValueKind.Object
            && root.TryGetProperty("isError", out var errProp)
            && errProp.ValueKind == JsonValueKind.True)
        {
            return null;
        }

        if (root.ValueKind == JsonValueKind.String)
        {
            return root.GetString();
        }

        if (root.ValueKind == JsonValueKind.Object
            && root.TryGetProperty("content", out var content)
            && content.ValueKind == JsonValueKind.Array)
        {
            var sb = new System.Text.StringBuilder();
            foreach (var item in content.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Object
                    && item.TryGetProperty("text", out var textProp)
                    && textProp.ValueKind == JsonValueKind.String)
                {
                    if (sb.Length > 0)
                    {
                        sb.Append('\n');
                    }

                    sb.Append(textProp.GetString());
                }
            }

            if (sb.Length > 0)
            {
                return sb.ToString();
            }
        }

        var raw = root.GetRawText();
        return string.IsNullOrWhiteSpace(raw) ? null : raw;
    }

    private static async Task<string?> RunLocalGitAsync(string workingDirectory, string[] args, CancellationToken ct)
    {
        try
        {
            var psi = new ProcessStartInfo("git")
            {
                WorkingDirectory = workingDirectory,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            foreach (var arg in args)
            {
                psi.ArgumentList.Add(arg);
            }

            using var proc = Process.Start(psi);
            if (proc is null)
            {
                return null;
            }

            var stdout = await proc.StandardOutput.ReadToEndAsync(ct);
            await proc.WaitForExitAsync(ct);
            return proc.ExitCode == 0 ? stdout : null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }
}
