using System.Globalization;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Caching;
using DigitalBrain.Capabilities.Storage.Confinement;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;
using DigitalBrain.State;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Behaviors;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Workspace.DevBox;

[GenerateSerializer, Alias("ino.workbench.state")]
[ExportableState]
internal sealed record InoWorkbenchState
{
    [Id(0)] public InoWorktreeSession[] Worktrees { get; init; } = [];
    [Id(1)] public string? DefaultRepositoryPath { get; init; }
}

[Neuron("ino.workbench")]
internal sealed partial class InoWorkbenchNeuron(
    ILocalDevBoxExecutor localExecutor,
    IProcessRunner processes,
    EdgeAuthority? edge = null,
    IConfiguration? configuration = null,
    TimeProvider? clock = null,
    ILogger<InoWorkbenchNeuron>? logger = null,
    ICompartmentSlotPool? slotPool = null,
    OrchestratedSlotIdleTracker? idleTracker = null,
    IOrchestratorSlotOperations? slotOps = null,
    SlotProxyAuthBridge? proxyBridge = null,
    IServiceProvider? services = null) : Neuron<InoWorkbenchState>, IInoWorkbench
{
    private const int MaxGrainSubprocessSeconds = 100;
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<InoWorkbenchNeuron>.Instance;
    private readonly BoundedCache<string, DevBoxCommandResult> _commandWorkResults = new(64);

    [GeneratedRegex(@"^(?<indent>\s*)(?:abstract\s+|sealed\s+|base\s+|final\s+|interface\s+|mixin\s+)*(?<kind>class|mixin|enum|extension|typedef)\s+(?<name>[A-Za-z_][A-Za-z0-9_]*)", RegexOptions.Compiled | RegexOptions.CultureInvariant)]
    private static partial Regex DartTypeRegex();

    [GeneratedRegex(@"^\s*(?:@override\s+)?(?:static\s+)?(?:Future<[^>]+>|Stream<[^>]+>|Widget|[A-Za-z_][A-Za-z0-9_<>,?]*)\s+(?<name>[a-z_][A-Za-z0-9_]*)\s*\(", RegexOptions.Compiled | RegexOptions.CultureInvariant)]
    private static partial Regex DartMethodRegex();

    public async Task<InoWorktreeSession> PrepareWorktree(
        string goal,
        string? repositoryPath = null,
        string? baseRef = null,
        CancellationToken ct = default)
    {
        RequireOwnerOrTrustedInoCaller();
        ArgumentException.ThrowIfNullOrWhiteSpace(goal);

        if (await ShouldUseOrchestratedSlotAsync(ct).ConfigureAwait(true))
        {
            return await PrepareOrchestratedSlotWorktreeAsync(goal, repositoryPath, baseRef, ct).ConfigureAwait(true);
        }

        var repoRoot = ResolveRepositoryRoot(repositoryPath);
        var slug = SanitizeGoalSlug(goal);
        var shortId = Guid.NewGuid().ToString("N")[..6];
        var branchName = $"ino/{slug}-{shortId}";
        var worktreeId = $"wt-{slug}-{shortId}";

        var resolvedBaseRef = string.IsNullOrWhiteSpace(baseRef)
            ? await ReadCurrentBranchOrHeadAsync(repoRoot, ct).ConfigureAwait(true)
            : ValidateGitRef(baseRef);

        var baseShaRes = await RunGitAsync(repoRoot, ["rev-parse", "--verify", $"{resolvedBaseRef}^{{commit}}"], ct).ConfigureAwait(true);
        if (baseShaRes.ExitCode != 0)
        {
            throw new InvalidOperationException($"Could not resolve base ref '{resolvedBaseRef}' in '{repoRoot}': {baseShaRes.Error}");
        }
        var baseSha = baseShaRes.Output.Trim();

        var worktreesDir = ResolveWorktreesContainerDirectory(repoRoot);
        Directory.CreateDirectory(worktreesDir);
        var wtPath = PathConfinement.ResolveUnder(worktreesDir, worktreeId, refuseLinks: true);
        if (Directory.Exists(wtPath))
        {
            _ = await RunGitAsync(repoRoot, ["worktree", "remove", "--force", wtPath], ct).ConfigureAwait(true);
        }

        _ = await RunGitAsync(repoRoot, ["worktree", "prune"], ct).ConfigureAwait(true);
        var addRes = await RunGitAsync(repoRoot, ["worktree", "add", "--no-track", "-B", branchName, wtPath, baseSha], ct).ConfigureAwait(true);
        if (addRes.ExitCode != 0)
        {
            throw new InvalidOperationException($"Failed creating isolated worktree '{branchName}' at '{wtPath}': {addRes.Error}");
        }

        var originRes = await RunGitAsync(repoRoot, ["remote", "get-url", "origin"], ct).ConfigureAwait(true);
        var originUrl = originRes.ExitCode == 0 && !string.IsNullOrWhiteSpace(originRes.Output)
            ? StripUrlCredentials(originRes.Output.Trim())
            : null;

        var session = new InoWorktreeSession(
            WorktreeId: worktreeId,
            BranchName: branchName,
            BaseRef: resolvedBaseRef,
            BaseSha: baseSha,
            RepositoryPath: repoRoot,
            WorktreePath: wtPath,
            OriginUrl: originUrl);

        var updated = State.Worktrees
            .Where(w => !string.Equals(w.WorktreeId, worktreeId, StringComparison.OrdinalIgnoreCase))
            .Append(session)
            .ToArray();
        await Store(State with { Worktrees = updated, DefaultRepositoryPath = State.DefaultRepositoryPath ?? repoRoot }).ConfigureAwait(true);
        await Publish(new DevBoxGitChanged(
            Id.Key,
            "prepare-worktree",
            branchName,
            baseSha,
            worktreeId,
            _clock.GetUtcNow())).ConfigureAwait(true);
        return session;
    }

    [ReadOnlyCall]
    public Task<InoWorktreeSession[]> ListWorktrees(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RequireOwnerOrTrustedInoCaller();
        var alive = State.Worktrees.Where(static w => IsSlotSession(w) || Directory.Exists(w.WorktreePath)).ToArray();
        return Task.FromResult(alive);
    }

    public async Task<bool> CleanupWorktree(string worktreeId, CancellationToken ct = default)
    {
        RequireOwnerOrTrustedInoCaller();
        ArgumentException.ThrowIfNullOrWhiteSpace(worktreeId);

        var match = State.Worktrees.FirstOrDefault(w => string.Equals(w.WorktreeId, worktreeId.Trim(), StringComparison.OrdinalIgnoreCase));
        if (match is null)
        {
            return false;
        }

        if (IsSlotSession(match))
        {
            var holder = FormatBrainHolder();
            if (idleTracker is not null)
            {
                _ = await idleTracker.ReleaseSlotAsync(holder, match.WorktreeId, match.WorktreeId, ct).ConfigureAwait(true);
            }
            else if (slotPool is not null)
            {
                await slotPool.ReleaseAsync(holder, match.WorktreeId, ct).ConfigureAwait(true);
            }

            proxyBridge?.RevokeSlotProxyToken(match.WorktreeId);

            var remainingSlots = State.Worktrees
                .Where(w => !string.Equals(w.WorktreeId, match.WorktreeId, StringComparison.OrdinalIgnoreCase))
                .ToArray();
            await Store(State with { Worktrees = remainingSlots }).ConfigureAwait(true);
            return true;
        }

        if (Directory.Exists(match.RepositoryPath))
        {
            _ = await RunGitAsync(match.RepositoryPath, ["worktree", "remove", "--force", match.WorktreePath], ct).ConfigureAwait(true);
            _ = await RunGitAsync(match.RepositoryPath, ["worktree", "prune"], ct).ConfigureAwait(true);
        }

        if (Directory.Exists(match.WorktreePath))
        {
            try
            {
                Directory.Delete(match.WorktreePath, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogDebug(ex, "Best-effort worktree directory delete skipped for {Path}.", match.WorktreePath);
            }
        }

        var remaining = State.Worktrees
            .Where(w => !string.Equals(w.WorktreeId, match.WorktreeId, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        await Store(State with { Worktrees = remaining }).ConfigureAwait(true);
        return true;
    }

    [ReadOnlyCall]
    public async Task<string> ReadFile(string relativePath, string? worktreeId = null, CancellationToken ct = default)
    {
        RequireOwnerOrTrustedInoCaller();
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
        var rel = NormalizeRelative(relativePath);

        if (string.IsNullOrWhiteSpace(worktreeId) && await ShouldUseOrchestratedSlotAsync(ct).ConfigureAwait(true))
        {
            var project = ResolveOrchestratedProject(null);
            return await slotPool!.ReadReadOnlyMainFileAsync(project, rel, ct: ct).ConfigureAwait(true);
        }

        if (!string.IsNullOrWhiteSpace(worktreeId) && TryFindSlotSession(worktreeId, out var slotSession))
        {
            await EnsureSlotActiveAsync(slotSession!, ct).ConfigureAwait(true);
            return await ReadSlotFileAsync(slotSession!.WorktreeId, rel, ct).ConfigureAwait(true);
        }

        var root = ResolveTargetDirectory(worktreeId, requireWorktreeForMutation: false);
        var full = PathConfinement.ResolveUnder(root, rel, refuseLinks: true);
        if (!File.Exists(full))
        {
            throw new FileNotFoundException($"File '{relativePath}' does not exist in '{root}'.");
        }

        return await File.ReadAllTextAsync(full, Encoding.UTF8, ct).ConfigureAwait(true);
    }

    public async Task<string> WriteFile(string relativePath, string content, string worktreeId, CancellationToken ct = default)
    {
        RequireOwnerOrTrustedInoCaller();
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
        ArgumentNullException.ThrowIfNull(content);
        var rel = NormalizeRelative(relativePath);

        if (TryFindSlotSession(worktreeId, out var slotSession))
        {
            EnsureRelativeNotGitMetadata(rel);
            await EnsureSlotActiveAsync(slotSession!, ct).ConfigureAwait(true);
            await WriteSlotFileAsync(slotSession!.WorktreeId, rel, content, ct).ConfigureAwait(true);
            await Publish(new DevBoxWorkspaceMutated(
                Id.Key,
                "write-file",
                rel,
                worktreeId,
                ExitCode: null,
                _clock.GetUtcNow())).ConfigureAwait(true);
            return $"Wrote {content.Length} chars to '{relativePath}' in orchestrated slot '{slotSession.WorktreeId}'.";
        }

        var root = ResolveTargetDirectory(worktreeId, requireWorktreeForMutation: true);
        var full = PathConfinement.ResolveUnder(root, rel, refuseLinks: true);
        EnsureNotGitPointerOrRestricted(full, root);

        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        await File.WriteAllTextAsync(full, content, new UTF8Encoding(false), ct).ConfigureAwait(true);
        await Publish(new DevBoxWorkspaceMutated(
            Id.Key,
            "write-file",
            rel,
            worktreeId,
            ExitCode: null,
            _clock.GetUtcNow())).ConfigureAwait(true);
        return $"Wrote {content.Length} chars to '{relativePath}' in worktree '{worktreeId}'.";
    }

    public async Task<string> ReplaceInFile(
        string relativePath,
        string targetText,
        string replacementText,
        string worktreeId,
        CancellationToken ct = default)
    {
        RequireOwnerOrTrustedInoCaller();
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
        ArgumentException.ThrowIfNullOrEmpty(targetText);
        ArgumentNullException.ThrowIfNull(replacementText);

        var rel = NormalizeRelative(relativePath);
        if (TryFindSlotSession(worktreeId, out var slotSession))
        {
            EnsureRelativeNotGitMetadata(rel);
            await EnsureSlotActiveAsync(slotSession!, ct).ConfigureAwait(true);
            var slotOrig = await ReadSlotFileAsync(slotSession!.WorktreeId, rel, ct).ConfigureAwait(true);
            var slotUpdated = ApplySingleReplacement(slotOrig, targetText, replacementText, relativePath);
            await WriteSlotFileAsync(slotSession.WorktreeId, rel, slotUpdated, ct).ConfigureAwait(true);
            await Publish(new DevBoxWorkspaceMutated(
                Id.Key,
                "replace-in-file",
                rel,
                worktreeId,
                ExitCode: null,
                _clock.GetUtcNow())).ConfigureAwait(true);
            return $"Updated '{relativePath}' in orchestrated slot '{slotSession.WorktreeId}'.";
        }

        var root = ResolveTargetDirectory(worktreeId, requireWorktreeForMutation: true);
        var full = PathConfinement.ResolveUnder(root, NormalizeRelative(relativePath), refuseLinks: true);
        EnsureNotGitPointerOrRestricted(full, root);
        if (!File.Exists(full))
        {
            throw new FileNotFoundException($"File '{relativePath}' does not exist in worktree '{worktreeId}'.");
        }

        var original = await File.ReadAllTextAsync(full, Encoding.UTF8, ct).ConfigureAwait(true);
        var idx = original.IndexOf(targetText, StringComparison.Ordinal);
        if (idx < 0)
        {
            var normOrig = original.Replace("\r\n", "\n", StringComparison.Ordinal);
            var normTarget = targetText.Replace("\r\n", "\n", StringComparison.Ordinal);
            if (!normOrig.Contains(normTarget, StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"Target text was not found in '{relativePath}'. Read the file first to confirm exact lines.");
            }

            var normRepl = replacementText.Replace("\r\n", "\n", StringComparison.Ordinal);
            var updatedNorm = ReplaceFirst(normOrig, normTarget, normRepl);
            var usesCrLf = original.Contains("\r\n", StringComparison.Ordinal);
            var finalContent = usesCrLf ? updatedNorm.Replace("\n", "\r\n", StringComparison.Ordinal) : updatedNorm;
            await File.WriteAllTextAsync(full, finalContent, new UTF8Encoding(false), ct).ConfigureAwait(true);
            await Publish(new DevBoxWorkspaceMutated(
                Id.Key,
                "replace-in-file",
                NormalizeRelative(relativePath),
                worktreeId,
                ExitCode: null,
                _clock.GetUtcNow())).ConfigureAwait(true);
            return $"Updated '{relativePath}' in worktree '{worktreeId}'.";
        }

        var updated = ReplaceFirst(original, targetText, replacementText);
        await File.WriteAllTextAsync(full, updated, new UTF8Encoding(false), ct).ConfigureAwait(true);
        await Publish(new DevBoxWorkspaceMutated(
            Id.Key,
            "replace-in-file",
            NormalizeRelative(relativePath),
            worktreeId,
            ExitCode: null,
            _clock.GetUtcNow())).ConfigureAwait(true);
        return $"Updated '{relativePath}' in worktree '{worktreeId}'.";
    }

    [ReadOnlyCall]
    public async Task<DevBoxDiagnosticHit[]> RoslynDiagnostics(
        string? relativePath = null,
        string? projectName = null,
        string? worktreeId = null,
        int limit = 60,
        CancellationToken ct = default)
    {
        RequireOwnerOrTrustedInoCaller();
        var root = ResolveTargetDirectory(worktreeId, requireWorktreeForMutation: false);
        var resp = await localExecutor.ExecuteAsync(
            new DevBoxAgentRequest(
                NewJobId(),
                Id.Brain.Value,
                "ino-wb",
                "roslyn.diagnostics",
                WorkspaceRoot: root,
                RelativePath: relativePath,
                ProjectName: projectName,
                Limit: Math.Clamp(limit, 1, 200)),
            ct).ConfigureAwait(true);
        if (!resp.Ok)
        {
            throw new InvalidOperationException(resp.Error ?? "Roslyn diagnostics failed.");
        }

        return resp.Diagnostics ?? [];
    }

    [ReadOnlyCall]
    public async Task<DevBoxSymbolHit[]> RoslynSearchSymbols(
        string query,
        string? worktreeId = null,
        int limit = 40,
        CancellationToken ct = default)
    {
        RequireOwnerOrTrustedInoCaller();
        ArgumentException.ThrowIfNullOrWhiteSpace(query);
        var root = ResolveTargetDirectory(worktreeId, requireWorktreeForMutation: false);
        var resp = await localExecutor.ExecuteAsync(
            new DevBoxAgentRequest(
                NewJobId(),
                Id.Brain.Value,
                "ino-wb",
                "roslyn.search",
                WorkspaceRoot: root,
                SymbolQuery: query,
                Limit: Math.Clamp(limit, 1, 100)),
            ct).ConfigureAwait(true);
        if (!resp.Ok)
        {
            throw new InvalidOperationException(resp.Error ?? "Roslyn symbol search failed.");
        }

        return resp.Symbols ?? [];
    }

    [ReadOnlyCall]
    public async Task<DevBoxOutlineItem[]> RoslynOutline(
        string relativePath,
        string? worktreeId = null,
        CancellationToken ct = default)
    {
        RequireOwnerOrTrustedInoCaller();
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
        var root = ResolveTargetDirectory(worktreeId, requireWorktreeForMutation: false);
        var resp = await localExecutor.ExecuteAsync(
            new DevBoxAgentRequest(
                NewJobId(),
                Id.Brain.Value,
                "ino-wb",
                "roslyn.outline",
                WorkspaceRoot: root,
                RelativePath: relativePath),
            ct).ConfigureAwait(true);
        if (!resp.Ok)
        {
            throw new InvalidOperationException(resp.Error ?? "Roslyn outline failed.");
        }

        return resp.Outline ?? [];
    }

    [ReadOnlyCall]
    public async Task<DevBoxCallerHit[]> RoslynCallers(
        string symbolId,
        string? worktreeId = null,
        int limit = 40,
        CancellationToken ct = default)
    {
        RequireOwnerOrTrustedInoCaller();
        ArgumentException.ThrowIfNullOrWhiteSpace(symbolId);
        var root = ResolveTargetDirectory(worktreeId, requireWorktreeForMutation: false);
        var resp = await localExecutor.ExecuteAsync(
            new DevBoxAgentRequest(
                NewJobId(),
                Id.Brain.Value,
                "ino-wb",
                "roslyn.callers",
                WorkspaceRoot: root,
                SymbolId: symbolId,
                Limit: Math.Clamp(limit, 1, 100)),
            ct).ConfigureAwait(true);
        if (!resp.Ok)
        {
            throw new InvalidOperationException(resp.Error ?? "Roslyn callers query failed.");
        }

        return resp.Callers ?? [];
    }

    public async Task<DevBoxRoslynEditResult> RoslynApplyEdits(
        DevBoxRoslynEdit[] edits,
        string worktreeId,
        CancellationToken ct = default)
    {
        RequireOwnerOrTrustedInoCaller();
        ArgumentNullException.ThrowIfNull(edits);
        var root = ResolveTargetDirectory(worktreeId, requireWorktreeForMutation: true);
        var resp = await localExecutor.ExecuteAsync(
            new DevBoxAgentRequest(
                NewJobId(),
                Id.Brain.Value,
                "ino-wb",
                "roslyn.apply-edits",
                WorkspaceRoot: root,
                Edits: edits),
            ct).ConfigureAwait(true);
        var editRes = resp.EditResult ?? new DevBoxRoslynEditResult(resp.Ok, [], [], string.Empty, resp.Error);
        if (editRes.Succeeded)
        {
            foreach (var modified in editRes.TouchedFiles)
            {
                await Publish(new DevBoxWorkspaceMutated(
                    Id.Key,
                    "roslyn-apply-edits",
                    modified,
                    worktreeId,
                    ExitCode: 0,
                    _clock.GetUtcNow())).ConfigureAwait(true);
            }
        }

        return editRes;
    }

    [ReadOnlyCall]
    public async Task<InoDartOutlineItem[]> DartOutline(
        string relativePath,
        string? worktreeId = null,
        CancellationToken ct = default)
    {
        RequireOwnerOrTrustedInoCaller();
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
        var text = await ReadFile(relativePath, worktreeId, ct).ConfigureAwait(true);
        var lines = text.Split('\n');
        var items = new List<InoDartOutlineItem>();

        for (var i = 0; i < lines.Length; i++)
        {
            var rawLine = lines[i].TrimEnd('\r');
            var typeMatch = DartTypeRegex().Match(rawLine);
            if (typeMatch.Success)
            {
                items.Add(new InoDartOutlineItem(
                    typeMatch.Groups["kind"].Value,
                    typeMatch.Groups["name"].Value,
                    rawLine.Trim().TrimEnd('{').Trim(),
                    i + 1));
                continue;
            }

            var methodMatch = DartMethodRegex().Match(rawLine);
            if (methodMatch.Success)
            {
                var name = methodMatch.Groups["name"].Value;
                if (name is not ("if" or "for" or "while" or "switch" or "catch" or "return"))
                {
                    items.Add(new InoDartOutlineItem(
                        "method",
                        name,
                        rawLine.Trim().TrimEnd('{').Trim(),
                        i + 1));
                }
            }
        }

        return [.. items];
    }

    [ReadOnlyCall]
    public async Task<InoDartDiagnostic[]> DartAnalyze(
        string subDirectory = "ui",
        string? worktreeId = null,
        CancellationToken ct = default)
    {
        RequireOwnerOrTrustedInoCaller();
        var root = ResolveTargetDirectory(worktreeId, requireWorktreeForMutation: false);
        var targetDir = string.IsNullOrWhiteSpace(subDirectory) || subDirectory == "."
            ? root
            : PathConfinement.ResolveUnder(root, NormalizeRelative(subDirectory), refuseLinks: true);

        if (!Directory.Exists(targetDir))
        {
            return [];
        }

        var dartExe = ExecutableLocator.Resolve("dart");
        var isBatchShim = dartExe.EndsWith(".bat", StringComparison.OrdinalIgnoreCase)
            || dartExe.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase);
        var cmdRes = await RunProcessWithTimeoutAsync(
            isBatchShim ? "cmd.exe" : dartExe,
            isBatchShim ? ["/c", dartExe, "analyze", "--format=machine"] : ["analyze", "--format=machine"],
            targetDir,
            timeoutSeconds: MaxGrainSubprocessSeconds,
            ct).ConfigureAwait(true);

        var combined = (cmdRes.Output + "\n" + cmdRes.Error).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var diags = new List<InoDartDiagnostic>();
        foreach (var line in combined)
        {
            var parts = line.Split('|');
            if (parts.Length >= 8
                && int.TryParse(parts[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out var ln)
                && int.TryParse(parts[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out var col))
            {
                var relFile = Path.IsPathRooted(parts[3]) ? Path.GetRelativePath(root, parts[3]).Replace('\\', '/') : parts[3].Replace('\\', '/');
                diags.Add(new InoDartDiagnostic(
                    Code: parts[2],
                    Severity: parts[0],
                    Message: string.Join("|", parts.Skip(7)),
                    RelativePath: relFile,
                    Line: ln,
                    Column: col));
            }
        }

        return [.. diags];
    }

    public async Task<DevBoxCommandResult> RunCommand(
        string executable,
        string[] args,
        string? workingSubdir = null,
        string? worktreeId = null,
        int timeoutSeconds = 300,
        CancellationToken ct = default)
    {
        RequireOwnerOrTrustedInoCaller();
        ArgumentException.ThrowIfNullOrWhiteSpace(executable);
        ArgumentNullException.ThrowIfNull(args);

        if (!string.IsNullOrWhiteSpace(worktreeId) && TryFindSlotSession(worktreeId, out var slotSession))
        {
            return await RunSlotCommandAsync(slotSession!, executable, args, workingSubdir, worktreeId, ct).ConfigureAwait(true);
        }

        if (string.IsNullOrWhiteSpace(worktreeId) && await ShouldUseOrchestratedSlotAsync(ct).ConfigureAwait(true))
        {
            var latestSlot = State.Worktrees.LastOrDefault(IsSlotSession);
            if (latestSlot is null)
            {
                throw new InvalidOperationException("Direct execution against read-only @main is blocked. Call PrepareWorktree first to lease a CoW slot.");
            }

            return await RunSlotCommandAsync(latestSlot, executable, args, workingSubdir, latestSlot.WorktreeId, ct).ConfigureAwait(true);
        }

        var root = ResolveTargetDirectory(worktreeId, requireWorktreeForMutation: false);
        var jobKey = NewJobId();
        var cmdLabel = FormatCommandTitle(executable, args);
        var workId = await TryBeginWorkAsync($"cmd:{jobKey}", cmdLabel, total: 1, ct).ConfigureAwait(true);

        var resp = await localExecutor.ExecuteAsync(
            new DevBoxAgentRequest(
                workId ?? jobKey,
                Id.Brain.Value,
                "ino-wb",
                "exec",
                WorkspaceRoot: root,
                Executable: executable,
                Args: args,
                WorkingSubdir: workingSubdir,
                TimeoutSeconds: Math.Clamp(timeoutSeconds, 5, MaxGrainSubprocessSeconds)),
            ct).ConfigureAwait(true);

        if (!resp.Ok && resp.CommandResult is null)
        {
            var err = resp.Error ?? $"Command '{executable}' failed.";
            await TryFinishWorkAsync(workId, succeeded: false, err, CancellationToken.None).ConfigureAwait(true);
            throw new InvalidOperationException(err);
        }

        var result = resp.CommandResult ?? new DevBoxCommandResult(0, string.Empty, string.Empty, 0);
        await Publish(new DevBoxWorkspaceMutated(
            Id.Key,
            "exec",
            cmdLabel,
            worktreeId,
            result.ExitCode,
            _clock.GetUtcNow())).ConfigureAwait(true);
        await TryFinishWorkAsync(
            workId,
            succeeded: result.ExitCode == 0 && !result.TimedOut,
            error: result.TimedOut ? "Command timed out." : $"Exit code {result.ExitCode}",
            CancellationToken.None).ConfigureAwait(true);
        return result;
    }

    public async Task<WorkSnapshot> StartCommandWork(
        string executable,
        string[] args,
        string? workingSubdir = null,
        string? worktreeId = null,
        int timeoutSeconds = 900,
        CancellationToken ct = default)
    {
        RequireOwnerOrTrustedInoCaller();
        ArgumentException.ThrowIfNullOrWhiteSpace(executable);
        ArgumentNullException.ThrowIfNull(args);

        if (Context.ClassOf("ai.work") is null)
        {
            throw new InvalidOperationException("ai.work is not registered in this brain.");
        }

        var root = ResolveTargetDirectory(worktreeId, requireWorktreeForMutation: false);
        var clampedTimeout = Math.Clamp(timeoutSeconds, 5, 900);
        var jobKey = $"async-cmd:{Guid.NewGuid():N}";
        var cmdLabel = FormatCommandTitle(executable, args);
        var capturedCaller = Context.Caller;
        var brainId = Id.Brain;
        var workProxy = Brain.Get<IWork>(IWork.DefaultKey);
        var snap = await workProxy.Begin("ino.workbench", jobKey, cmdLabel, total: 1, "system/ino-workbench", ct).ConfigureAwait(true);

        _ = InoWorkbenchBackgroundWorkRunner.Launch(
            localExecutor,
            edge,
            capturedCaller,
            workProxy,
            _commandWorkResults,
            _logger,
            snap.WorkId,
            brainId.Value,
            root,
            executable,
            args,
            workingSubdir,
            clampedTimeout);

        return snap;
    }

    [ReadOnlyCall, Interleaves]
    public Task<DevBoxCommandResult?> ReadCommandWorkResult(string workId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RequireOwnerOrTrustedInoCaller();
        if (string.IsNullOrWhiteSpace(workId))
        {
            return Task.FromResult<DevBoxCommandResult?>(null);
        }

        return Task.FromResult(_commandWorkResults.TryGet(workId.Trim(), out var res) ? res : null);
    }

    public async Task<InoWorktreeCommitResult> CommitAndPushWorktree(
        string worktreeId,
        string commitMessage,
        bool pushToRemote = true,
        CancellationToken ct = default)
    {
        RequireOwnerOrTrustedInoCaller();
        ArgumentException.ThrowIfNullOrWhiteSpace(worktreeId);
        ArgumentException.ThrowIfNullOrWhiteSpace(commitMessage);

        var session = RequireWorktreeSession(worktreeId);
        if (!session.BranchName.StartsWith("ino/", StringComparison.Ordinal))
        {
            throw new SecurityException($"Refusing to commit or push branch '{session.BranchName}': branch must start with 'ino/'.");
        }

        if (IsSlotSession(session))
        {
            return await CommitAndPushSlotWorktreeAsync(session, commitMessage, pushToRemote, ct).ConfigureAwait(true);
        }

        var dotGitPath = Path.Combine(session.WorktreePath, ".git");
        if (!File.Exists(dotGitPath) || (File.GetAttributes(dotGitPath) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
        {
            throw new SecurityException($"Worktree '{session.WorktreePath}' failed .git pointer integrity check.");
        }

        var statusRes = await RunGitAsync(session.WorktreePath, ["status", "--porcelain=v1", "-uall"], ct).ConfigureAwait(true);
        if (statusRes.ExitCode != 0)
        {
            return new InoWorktreeCommitResult(false, session.BranchName, "", [], "", false, null, statusRes.Error);
        }

        var headBeforeRes = await RunGitAsync(session.WorktreePath, ["rev-parse", "HEAD"], ct).ConfigureAwait(true);
        var headBefore = headBeforeRes.ExitCode == 0 ? headBeforeRes.Output.Trim() : "";

        if (!string.IsNullOrWhiteSpace(statusRes.Output))
        {
            var addRes = await RunGitAsync(session.WorktreePath, ["add", "-A"], ct).ConfigureAwait(true);
            if (addRes.ExitCode != 0)
            {
                return new InoWorktreeCommitResult(false, session.BranchName, "", [], "", false, null, addRes.Error);
            }

            var cleanMsg = commitMessage.Replace('\r', ' ').Replace('\n', ' ').Trim();
            var commitRes = await RunGitAsync(
                session.WorktreePath,
                [
                    "-c", "user.name=Ino",
                    "-c", "user.email=ino@intochat.io",
                    "-c", "commit.gpgsign=false",
                    "commit", "--no-verify", "-m", cleanMsg,
                ],
                ct).ConfigureAwait(true);
            if (commitRes.ExitCode != 0)
            {
                return new InoWorktreeCommitResult(false, session.BranchName, "", [], "", false, null, commitRes.Error);
            }
        }
        else if (string.Equals(headBefore, session.BaseSha, StringComparison.OrdinalIgnoreCase))
        {
            return new InoWorktreeCommitResult(false, session.BranchName, headBefore, [], "", false, null, "No modified files in worktree to commit.");
        }

        var headAfterRes = await RunGitAsync(session.WorktreePath, ["rev-parse", "HEAD"], ct).ConfigureAwait(true);
        var commitSha = headAfterRes.ExitCode == 0 ? headAfterRes.Output.Trim() : "";

        var filesRes = await RunGitAsync(session.WorktreePath, ["diff", "--name-only", $"{session.BaseSha}..{commitSha}"], ct).ConfigureAwait(true);
        var changedFiles = filesRes.ExitCode == 0
            ? filesRes.Output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : [];

        var diffRes = await RunGitAsync(session.WorktreePath, ["diff", "--stat", $"{session.BaseSha}..{commitSha}"], ct).ConfigureAwait(true);
        var diffPreview = diffRes.ExitCode == 0 ? diffRes.Output.Trim() : "";

        var pushed = false;
        string? remoteRef = null;
        string? detail = "Committed cleanly in isolated worktree.";

        if (pushToRemote)
        {
            if (string.IsNullOrWhiteSpace(session.OriginUrl))
            {
                detail = "Committed in worktree; skipped remote push because repository has no 'origin' remote configured.";
            }
            else
            {
                remoteRef = $"refs/heads/{session.BranchName}";
                var isLocalOrigin = IsLocalFilesystemRemote(session.OriginUrl);
                string[] pushArgs = isLocalOrigin
                    ? ["-c", "protocol.file.allow=always", "push", "--porcelain", "--no-verify", "origin", $"{commitSha}:{remoteRef}"]
                    : ["push", "--porcelain", "--no-verify", "origin", $"{commitSha}:{remoteRef}"];

                var pushRes = await RunGitAsync(session.WorktreePath, pushArgs, ct, timeoutSeconds: 180).ConfigureAwait(true);
                if (pushRes.ExitCode != 0)
                {
                    return new InoWorktreeCommitResult(
                        false,
                        session.BranchName,
                        commitSha,
                        changedFiles,
                        diffPreview,
                        false,
                        remoteRef,
                        $"Commit {commitSha[..Math.Min(8, commitSha.Length)]} created, but git push failed: {pushRes.Error}");
                }

                pushed = true;
                detail = $"Committed {commitSha[..Math.Min(8, commitSha.Length)]} and pushed '{session.BranchName}' to origin ({remoteRef}).";
            }
        }

        var now = _clock.GetUtcNow();
        await Publish(new DevBoxGitChanged(
            Id.Key,
            pushed ? "commit-and-push" : "git-commit",
            session.BranchName,
            commitSha,
            session.WorktreeId,
            now)).ConfigureAwait(true);

        var commitWorkId = await TryBeginWorkAsync(
            $"commit:{session.WorktreeId}:{commitSha[..Math.Min(12, commitSha.Length)]}",
            $"Commit {session.BranchName}",
            total: 1,
            ct).ConfigureAwait(true);
        if (commitWorkId is not null && Context.ClassOf("ai.work") is not null)
        {
            try
            {
                var work = Brain.Get<IWork>(IWork.DefaultKey);
                await work.PublishEvent(
                    commitWorkId,
                    new WorkEvent.CodeChanged(
                        commitWorkId,
                        "ino.workbench",
                        "system/ino-workbench",
                        now,
                        changedFiles,
                        commitMessage.Trim(),
                        commitSha),
                    ct).ConfigureAwait(true);
                await work.Complete(commitWorkId, ct).ConfigureAwait(true);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogDebug(ex, "Optional IWork CodeChanged publication skipped for '{WorkId}'.", commitWorkId);
            }
        }

        return new InoWorktreeCommitResult(
            true,
            session.BranchName,
            commitSha,
            changedFiles,
            diffPreview,
            pushed,
            remoteRef,
            detail);
    }

    public async Task<InoDelegatedMissionResult> DelegateMission(
        string goal,
        string targetExperience = "software-engineering",
        string conversationId = "main",
        CancellationToken ct = default)
    {
        RequireOwnerOrTrustedInoCaller();
        ArgumentException.ThrowIfNullOrWhiteSpace(goal);

        var normalizedTarget = NormalizeTargetExperience(targetExperience);
        var cleanConvId = NormalizeConversationId(conversationId);
        var convId = ConversationId.TryParse(cleanConvId, out var parsed)
            ? parsed
            : ConversationId.Parse("main");
        var entryId = new EntryId($"delegated-{Guid.NewGuid():N}"[..22]);

        if (Context.ClassOf("behavior.host") is not null
            && services?.GetService<IDefaultBehaviorSeeder>() is { } seeder)
        {
            try
            {
                using var kernelScope = edge?.EnterKernel(Id.Brain);
                var host = Brain.Get<IBehaviorHost>(new NeuronId(Id.Brain, "behavior.host", IBehaviorHost.DefaultKey));
                Func<string, ISkill?>? skillResolver = Context.ClassOf("workspace.skill") is not null
                    ? skillId => Brain.Get<ISkill>(new NeuronId(Id.Brain, "workspace.skill", IScriptCursor.Name(skillId)))
                    : null;
                await seeder.EnsureMountedAsync(host, ct, skillResolver).ConfigureAwait(true);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogDebug(ex, "Best-effort shipped behavior seeding skipped during DelegateMission.");
            }
        }

        await Publish(new ExperienceRequestRouted(convId, entryId, normalizedTarget, goal.Trim())).ConfigureAwait(true);

        return new InoDelegatedMissionResult(
            true,
            normalizedTarget,
            convId.Value,
            entryId.Value,
            $"Delegated mission to @{normalizedTarget} on conversation '{convId.Value}'.");
    }

    private static string NormalizeTargetExperience(string? rawTarget)
    {
        if (string.IsNullOrWhiteSpace(rawTarget))
        {
            return "software-engineering";
        }

        var trimmed = rawTarget.Trim().TrimStart('@').ToLowerInvariant();
        if (trimmed.Length == 0)
        {
            return "software-engineering";
        }

        return trimmed switch
        {
            "intochat/software-engineering" or "into-chat/software-engineering" => "software-engineering",
            "intochat/creative-studio" or "into-chat/creative-studio" => "creative-studio",
            _ => trimmed,
        };
    }

    private static string NormalizeConversationId(string? rawConversationId)
    {
        if (string.IsNullOrWhiteSpace(rawConversationId))
        {
            return "main";
        }

        var trimmed = rawConversationId.Trim().TrimStart('/');
        const string prefix = "conversations/";
        if (trimmed.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[prefix.Length..].Trim();
        }

        return string.IsNullOrWhiteSpace(trimmed) ? "main" : trimmed.Replace('/', '-');
    }

    private static string FormatCommandTitle(string executable, string[] args)
    {
        var joined = args.Length == 0 ? executable.Trim() : $"{executable.Trim()} {string.Join(' ', args)}";
        return joined.Length <= 80 ? joined : joined[..80] + "…";
    }

    private async Task<string?> TryBeginWorkAsync(string key, string title, int total, CancellationToken ct)
    {
        if (Context.ClassOf("ai.work") is null)
        {
            return null;
        }

        try
        {
            var snap = await Brain.Get<IWork>(IWork.DefaultKey)
                .Begin("ino.workbench", key, title, total, "system/ino-workbench", ct)
                .ConfigureAwait(true);
            return snap.WorkId;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "Optional IWork.Begin skipped in InoWorkbenchNeuron for '{Key}'.", key);
            return null;
        }
    }

    private async Task TryFinishWorkAsync(string? workId, bool succeeded, string? error, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(workId) || Context.ClassOf("ai.work") is null)
        {
            return;
        }

        try
        {
            var work = Brain.Get<IWork>(IWork.DefaultKey);
            if (succeeded)
            {
                await work.Advance(workId, 1, 1, ct).ConfigureAwait(true);
                await work.Complete(workId, ct).ConfigureAwait(true);
            }
            else
            {
                await work.Fail(workId, error ?? "Workbench command failed.", ct).ConfigureAwait(true);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "Optional IWork finish skipped in InoWorkbenchNeuron for '{WorkId}'.", workId);
        }
    }

    private void RequireOwnerOrTrustedInoCaller()
    {
        var caller = RequireSameBrain();
        if (caller.Actor is Actor.Person or Actor.Kernel or Actor.Module or Actor.Agent)
        {
            return;
        }

        throw new UnauthorizedAccessException($"InoWorkbench refuses untrusted actor '{caller.Actor.GetType().Name}'.");
    }

    private string ResolveRepositoryRoot(string? explicitPath)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath))
        {
            var full = Path.GetFullPath(explicitPath.Trim());
            if (!Directory.Exists(full))
            {
                throw new DirectoryNotFoundException($"Repository path '{full}' does not exist.");
            }
            return full;
        }

        if (!string.IsNullOrWhiteSpace(State.DefaultRepositoryPath) && Directory.Exists(State.DefaultRepositoryPath))
        {
            return State.DefaultRepositoryPath;
        }

        var configuredOsRepo = configuration?["IntoChatOS:Repositories:os"]
            ?? Environment.GetEnvironmentVariable("IntoChatOS__Repositories__os");
        if (!string.IsNullOrWhiteSpace(configuredOsRepo) && Directory.Exists(configuredOsRepo))
        {
            return Path.GetFullPath(configuredOsRepo);
        }

        var cwd = new DirectoryInfo(Environment.CurrentDirectory);
        while (cwd is not null)
        {
            if (Directory.Exists(Path.Combine(cwd.FullName, ".git")) || File.Exists(Path.Combine(cwd.FullName, ".git")))
            {
                return cwd.FullName;
            }
            cwd = cwd.Parent;
        }

        throw new InvalidOperationException("No local Git repository checkout was found. Pass repositoryPath explicitly.");
    }

    private string ResolveTargetDirectory(string? worktreeId, bool requireWorktreeForMutation)
    {
        if (string.IsNullOrWhiteSpace(worktreeId))
        {
            if (requireWorktreeForMutation)
            {
                throw new InvalidOperationException("Direct edits to the user's active checkout are blocked. Call PrepareWorktree first and pass its worktreeId.");
            }

            return ResolveRepositoryRoot(null);
        }

        return RequireWorktreeSession(worktreeId).WorktreePath;
    }

    private InoWorktreeSession RequireWorktreeSession(string worktreeId)
    {
        var trimmed = worktreeId.Trim();
        var session = State.Worktrees.FirstOrDefault(w =>
            string.Equals(w.WorktreeId, trimmed, StringComparison.OrdinalIgnoreCase)
            || string.Equals(w.BranchName, trimmed, StringComparison.OrdinalIgnoreCase));
        if (session is null || (!IsSlotSession(session) && !Directory.Exists(session.WorktreePath)))
        {
            throw new KeyNotFoundException($"Worktree '{worktreeId}' is not active. Call PrepareWorktree or ListWorktrees first.");
        }

        return session;
    }

    private const string SlotPathPrefix = "slot://";

    private static bool IsSlotSession(InoWorktreeSession session)
        => session.WorktreePath.StartsWith(SlotPathPrefix, StringComparison.Ordinal);

    private async ValueTask<bool> ShouldUseOrchestratedSlotAsync(CancellationToken ct)
    {
        if (slotPool is null)
        {
            return false;
        }

        var configured = (configuration?["IntoChatOS:DevContainers:DefaultPlacement"]
            ?? Environment.GetEnvironmentVariable("INTOCHAT_DEVBOX_PLACEMENT"))?.Trim();
        if (string.Equals(configured, nameof(DevBoxPlacementKind.LocalDirect), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (string.Equals(configured, nameof(DevBoxPlacementKind.OrchestratedSlot), StringComparison.OrdinalIgnoreCase)
            || State.Worktrees.Any(IsSlotSession))
        {
            return true;
        }

        try
        {
            var snapshot = await slotPool.GetPoolSnapshotAsync(ct: ct).ConfigureAwait(true);
            return snapshot.Connected;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "OrchestratedSlot pool probe unavailable; falling back to local git worktrees.");
            return false;
        }
    }

    private bool TryFindSlotSession(string? worktreeId, out InoWorktreeSession? session)
    {
        session = null;
        if (slotPool is null || string.IsNullOrWhiteSpace(worktreeId))
        {
            return false;
        }

        var trimmed = worktreeId.Trim();
        session = State.Worktrees.FirstOrDefault(w =>
            IsSlotSession(w)
            && (string.Equals(w.WorktreeId, trimmed, StringComparison.OrdinalIgnoreCase)
                || string.Equals(w.BranchName, trimmed, StringComparison.OrdinalIgnoreCase)));
        return session is not null;
    }

    private string FormatBrainHolder()
        => Id.Brain.Value.StartsWith("brain/", StringComparison.Ordinal)
            ? Id.Brain.Value
            : $"brain/{Id.Brain.Value}";

    private string ResolveOrchestratedProject(string? explicitProject)
    {
        if (!string.IsNullOrWhiteSpace(explicitProject))
        {
            return explicitProject.Trim();
        }

        if (!string.IsNullOrWhiteSpace(State.DefaultRepositoryPath))
        {
            return State.DefaultRepositoryPath;
        }

        return configuration?["IntoChatOS:DevContainers:DefaultProject"]
            ?? configuration?["IntoChatOS:Repositories:os"]
            ?? Environment.GetEnvironmentVariable("IntoChatOS__Repositories__os")
            ?? DevContainerSlotPoolClient.DefaultWorkspacePath;
    }

    private async Task<InoWorktreeSession> PrepareOrchestratedSlotWorktreeAsync(
        string goal,
        string? repositoryPath,
        string? baseRef,
        CancellationToken ct)
    {
        var project = ResolveOrchestratedProject(repositoryPath);
        var slug = SanitizeGoalSlug(goal);
        var shortId = Guid.NewGuid().ToString("N")[..6];
        var branchName = $"ino/{slug}-{shortId}";
        var resolvedBaseRef = string.IsNullOrWhiteSpace(baseRef) ? "main" : ValidateGitRef(baseRef);
        var holder = FormatBrainHolder();

        var lease = await slotPool!.AcquireAsync(holder, project, branchName, extraAllowedHosts: null, ct).ConfigureAwait(true);
        if (proxyBridge is not null)
        {
            _ = await proxyBridge.PrepareSlotOnAcquireAsync(lease.SlotId, project, ct).ConfigureAwait(true);
        }
        idleTracker?.Touch(holder, lease.SlotId);

        var session = new InoWorktreeSession(
            WorktreeId: lease.SlotId,
            BranchName: branchName,
            BaseRef: resolvedBaseRef,
            BaseSha: string.Empty,
            RepositoryPath: project,
            WorktreePath: $"{SlotPathPrefix}{lease.SlotId}",
            OriginUrl: null);

        var updated = State.Worktrees
            .Where(w => !string.Equals(w.WorktreeId, lease.SlotId, StringComparison.OrdinalIgnoreCase))
            .Append(session)
            .ToArray();
        await Store(State with { Worktrees = updated, DefaultRepositoryPath = State.DefaultRepositoryPath ?? project }).ConfigureAwait(true);
        await Publish(new DevBoxGitChanged(
            Id.Key,
            "prepare-worktree",
            branchName,
            string.Empty,
            lease.SlotId,
            _clock.GetUtcNow())).ConfigureAwait(true);
        return session;
    }

    private async Task EnsureSlotActiveAsync(InoWorktreeSession session, CancellationToken ct)
    {
        var holder = FormatBrainHolder();
        if (idleTracker is not null)
        {
            _ = await idleTracker.EnsureActiveSlotAsync(
                holder,
                session.WorktreeId,
                session.RepositoryPath,
                explicitSlotId: session.WorktreeId,
                ct: ct).ConfigureAwait(true);
        }
        else
        {
            _ = await slotPool!.ResumeAsync(holder, session.WorktreeId, ct).ConfigureAwait(true);
        }
    }

    private async Task<string> ReadSlotFileAsync(string slotId, string relativePath, CancellationToken ct)
    {
        if (slotOps is not null)
        {
            var res = await slotOps.SlotFsAsync(new OrchestratorSlotFsRequest("read", slotId, Path: relativePath), ct).ConfigureAwait(true);
            return res.Content ?? string.Empty;
        }

        var cat = await slotPool!.ExecAsync(
            FormatBrainHolder(),
            slotId,
            ["cat", relativePath],
            DevContainerSlotPoolClient.DefaultWorkspacePath,
            ct).ConfigureAwait(true);
        if (!cat.Ok)
        {
            throw new FileNotFoundException($"File '{relativePath}' does not exist in orchestrated slot '{slotId}'.");
        }

        return cat.Stdout;
    }

    private async Task WriteSlotFileAsync(string slotId, string relativePath, string content, CancellationToken ct)
    {
        if (slotOps is not null)
        {
            _ = await slotOps.SlotFsAsync(
                new OrchestratorSlotFsRequest("write", slotId, Path: relativePath, Content: content),
                ct).ConfigureAwait(true);
            return;
        }

        var encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(content));
        var write = await slotPool!.ExecAsync(
            FormatBrainHolder(),
            slotId,
            ["sh", "-c", "mkdir -p \"$(dirname \"$1\")\" && printf '%s' \"$2\" | base64 -d > \"$1\"", "sh", relativePath, encoded],
            DevContainerSlotPoolClient.DefaultWorkspacePath,
            ct).ConfigureAwait(true);
        if (!write.Ok)
        {
            throw new IOException($"Failed writing '{relativePath}' in orchestrated slot '{slotId}': {write.Stderr}");
        }
    }

    private async Task<DevBoxCommandResult> RunSlotCommandAsync(
        InoWorktreeSession session,
        string executable,
        string[] args,
        string? workingSubdir,
        string worktreeId,
        CancellationToken ct)
    {
        await EnsureSlotActiveAsync(session, ct).ConfigureAwait(true);

        var cmd = new List<string>(1 + args.Length) { executable };
        cmd.AddRange(args);
        var cwd = string.IsNullOrWhiteSpace(workingSubdir)
            ? DevContainerSlotPoolClient.DefaultWorkspacePath
            : $"{DevContainerSlotPoolClient.DefaultWorkspacePath}/{workingSubdir.TrimStart('/')}";
        var jobKey = NewJobId();
        var cmdLabel = FormatCommandTitle(executable, args);
        var workId = await TryBeginWorkAsync($"cmd:{jobKey}", cmdLabel, total: 1, ct).ConfigureAwait(true);

        var exec = await slotPool!.ExecAsync(FormatBrainHolder(), session.WorktreeId, cmd, cwd, ct).ConfigureAwait(true);
        idleTracker?.Touch(FormatBrainHolder(), session.WorktreeId);

        var result = new DevBoxCommandResult(exec.ExitCode, exec.Stdout, exec.Stderr, 0);
        await Publish(new DevBoxWorkspaceMutated(
            Id.Key,
            "exec",
            cmdLabel,
            worktreeId,
            result.ExitCode,
            _clock.GetUtcNow())).ConfigureAwait(true);
        await TryFinishWorkAsync(
            workId,
            succeeded: result.ExitCode == 0,
            error: $"Exit code {result.ExitCode}",
            CancellationToken.None).ConfigureAwait(true);
        return result;
    }

    private async Task<InoWorktreeCommitResult> CommitAndPushSlotWorktreeAsync(
        InoWorktreeSession session,
        string commitMessage,
        bool pushToRemote,
        CancellationToken ct)
    {
        await EnsureSlotActiveAsync(session, ct).ConfigureAwait(true);
        var holder = FormatBrainHolder();
        const string slotWorkdir = DevContainerSlotPoolClient.DefaultWorkspacePath;

        var gitCheck = await slotPool!.ExecAsync(holder, session.WorktreeId, ["test", "-e", ".git"], slotWorkdir, ct).ConfigureAwait(true);
        if (!gitCheck.Ok)
        {
            throw new SecurityException($"Orchestrated slot '{session.WorktreeId}' does not contain a .git repository.");
        }

        var statusRes = await slotPool.ExecAsync(holder, session.WorktreeId, ["git", "status", "--porcelain=v1", "-uall"], slotWorkdir, ct).ConfigureAwait(true);
        if (!statusRes.Ok)
        {
            return new InoWorktreeCommitResult(false, session.BranchName, string.Empty, [], string.Empty, false, null, statusRes.Stderr);
        }

        var headBeforeRes = await slotPool.ExecAsync(holder, session.WorktreeId, ["git", "rev-parse", "HEAD"], slotWorkdir, ct).ConfigureAwait(true);
        var headBefore = headBeforeRes.Ok ? headBeforeRes.Stdout.Trim() : string.Empty;

        if (!string.IsNullOrWhiteSpace(statusRes.Stdout))
        {
            var addRes = await slotPool.ExecAsync(holder, session.WorktreeId, ["git", "add", "-A"], slotWorkdir, ct).ConfigureAwait(true);
            if (!addRes.Ok)
            {
                return new InoWorktreeCommitResult(false, session.BranchName, string.Empty, [], string.Empty, false, null, addRes.Stderr);
            }

            var cleanMsg = commitMessage.Replace('\r', ' ').Replace('\n', ' ').Trim();
            var commitRes = await slotPool.ExecAsync(
                holder,
                session.WorktreeId,
                [
                    "git",
                    "-c", "user.name=Ino",
                    "-c", "user.email=ino@intochat.io",
                    "-c", "commit.gpgsign=false",
                    "commit", "--no-verify", "-m", cleanMsg,
                ],
                slotWorkdir,
                ct).ConfigureAwait(true);
            if (!commitRes.Ok)
            {
                return new InoWorktreeCommitResult(false, session.BranchName, string.Empty, [], string.Empty, false, null, commitRes.Stderr);
            }
        }
        else if (string.IsNullOrEmpty(headBefore))
        {
            return new InoWorktreeCommitResult(false, session.BranchName, string.Empty, [], string.Empty, false, null, "No modified files in orchestrated slot to commit.");
        }

        var headAfterRes = await slotPool.ExecAsync(holder, session.WorktreeId, ["git", "rev-parse", "HEAD"], slotWorkdir, ct).ConfigureAwait(true);
        var commitSha = headAfterRes.Ok ? headAfterRes.Stdout.Trim() : string.Empty;

        var filesRes = await slotPool.ExecAsync(holder, session.WorktreeId, ["git", "diff", "--name-only", "HEAD~1..HEAD"], slotWorkdir, ct).ConfigureAwait(true);
        var changedFiles = filesRes.Ok
            ? filesRes.Stdout.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : [];

        var diffRes = await slotPool.ExecAsync(holder, session.WorktreeId, ["git", "diff", "--stat", "HEAD~1..HEAD"], slotWorkdir, ct).ConfigureAwait(true);
        var diffPreview = diffRes.Ok ? diffRes.Stdout.Trim() : string.Empty;

        var pushed = false;
        string? remoteRef = null;
        var detail = "Committed cleanly inside orchestrated slot.";

        if (pushToRemote)
        {
            var originRes = await slotPool.ExecAsync(holder, session.WorktreeId, ["git", "remote", "get-url", "origin"], slotWorkdir, ct).ConfigureAwait(true);
            if (!originRes.Ok || string.IsNullOrWhiteSpace(originRes.Stdout))
            {
                detail = "Committed in orchestrated slot; skipped remote push because slot has no 'origin' remote configured.";
            }
            else
            {
                remoteRef = $"refs/heads/{session.BranchName}";
                var pushRes = await slotPool.ExecAsync(
                    holder,
                    session.WorktreeId,
                    ["git", "push", "--porcelain", "--no-verify", "origin", $"{commitSha}:{remoteRef}"],
                    slotWorkdir,
                    ct).ConfigureAwait(true);
                if (!pushRes.Ok)
                {
                    return new InoWorktreeCommitResult(
                        false,
                        session.BranchName,
                        commitSha,
                        changedFiles,
                        diffPreview,
                        false,
                        remoteRef,
                        $"Commit {commitSha[..Math.Min(8, commitSha.Length)]} created in slot, but git push failed: {pushRes.Stderr}");
                }

                pushed = true;
                detail = $"Committed {commitSha[..Math.Min(8, commitSha.Length)]} in orchestrated slot and pushed '{session.BranchName}' to origin ({remoteRef}).";
            }
        }

        idleTracker?.Touch(holder, session.WorktreeId);

        var now = _clock.GetUtcNow();
        await Publish(new DevBoxGitChanged(
            Id.Key,
            pushed ? "commit-and-push" : "git-commit",
            session.BranchName,
            commitSha,
            session.WorktreeId,
            now)).ConfigureAwait(true);

        var commitWorkId = await TryBeginWorkAsync(
            $"commit:{session.WorktreeId}:{commitSha[..Math.Min(12, commitSha.Length)]}",
            $"Commit {session.BranchName}",
            total: 1,
            ct).ConfigureAwait(true);
        if (commitWorkId is not null && Context.ClassOf("ai.work") is not null)
        {
            try
            {
                var work = Brain.Get<IWork>(IWork.DefaultKey);
                await work.PublishEvent(
                    commitWorkId,
                    new WorkEvent.CodeChanged(
                        commitWorkId,
                        "ino.workbench",
                        "system/ino-workbench",
                        now,
                        changedFiles,
                        commitMessage.Trim(),
                        commitSha),
                    ct).ConfigureAwait(true);
                await work.Complete(commitWorkId, ct).ConfigureAwait(true);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogDebug(ex, "Optional IWork CodeChanged publication skipped for '{WorkId}'.", commitWorkId);
            }
        }

        return new InoWorktreeCommitResult(
            true,
            session.BranchName,
            commitSha,
            changedFiles,
            diffPreview,
            pushed,
            remoteRef,
            detail);
    }

    private static string ApplySingleReplacement(string original, string targetText, string replacementText, string relativePath)
    {
        var idx = original.IndexOf(targetText, StringComparison.Ordinal);
        if (idx >= 0)
        {
            return ReplaceFirst(original, targetText, replacementText);
        }

        var normOrig = original.Replace("\r\n", "\n", StringComparison.Ordinal);
        var normTarget = targetText.Replace("\r\n", "\n", StringComparison.Ordinal);
        if (!normOrig.Contains(normTarget, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"Target text was not found in '{relativePath}'. Read the file first to confirm exact lines.");
        }

        var normRepl = replacementText.Replace("\r\n", "\n", StringComparison.Ordinal);
        var updatedNorm = ReplaceFirst(normOrig, normTarget, normRepl);
        var usesCrLf = original.Contains("\r\n", StringComparison.Ordinal);
        return usesCrLf ? updatedNorm.Replace("\n", "\r\n", StringComparison.Ordinal) : updatedNorm;
    }

    private static void EnsureRelativeNotGitMetadata(string relativePath)
    {
        if (string.Equals(relativePath, ".git", StringComparison.OrdinalIgnoreCase)
            || relativePath.StartsWith(".git/", StringComparison.OrdinalIgnoreCase))
        {
            throw new SecurityException("Direct modification of .git metadata is prohibited.");
        }
    }

    private string ResolveWorktreesContainerDirectory(string repoRoot)
    {
        var home = configuration?["IntoChatOS:Home"] ?? Environment.GetEnvironmentVariable("IntoChatOS__Home");
        if (string.IsNullOrWhiteSpace(home))
        {
            home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".intochat-aspire");
        }

        var repoHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(repoRoot))))[..8];
        var repoName = SanitizeGoalSlug(Path.GetFileName(repoRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)));
        return Path.GetFullPath(Path.Combine(home, "ino-worktrees", $"{repoName}-{repoHash}"));
    }

    private async Task<string> ReadCurrentBranchOrHeadAsync(string repoRoot, CancellationToken ct)
    {
        var branchRes = await RunGitAsync(repoRoot, ["rev-parse", "--abbrev-ref", "HEAD"], ct).ConfigureAwait(true);
        if (branchRes.ExitCode == 0 && branchRes.Output.Trim() is { Length: > 0 } b && b != "HEAD")
        {
            return b;
        }

        return "HEAD";
    }

    private Task<HostProcessResult> RunGitAsync(string workDir, string[] args, CancellationToken ct, int timeoutSeconds = 120)
        => RunProcessWithTimeoutAsync("git", args, workDir, timeoutSeconds, ct);

    private async Task<HostProcessResult> RunProcessWithTimeoutAsync(
        string executable,
        string[] args,
        string workingDirectory,
        int timeoutSeconds,
        CancellationToken ct)
    {
        var timeout = TimeSpan.FromSeconds(Math.Clamp(timeoutSeconds, 5, 900));
        using var timeoutCts = new CancellationTokenSource(timeout, _clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);
        var env = new Dictionary<string, string>(StringComparer.Ordinal) { ["GIT_TERMINAL_PROMPT"] = "0" };
        return await processes.RunAsync(executable, args, workingDirectory, env, linked.Token).ConfigureAwait(true);
    }

    private static void EnsureNotGitPointerOrRestricted(string fullTarget, string worktreeRoot)
    {
        var rel = Path.GetRelativePath(worktreeRoot, fullTarget).Replace('\\', '/');
        if (string.Equals(rel, ".git", StringComparison.OrdinalIgnoreCase)
            || rel.StartsWith(".git/", StringComparison.OrdinalIgnoreCase))
        {
            throw new SecurityException("Direct modification of .git metadata is prohibited.");
        }
    }

    private static string NormalizeRelative(string raw)
        => raw.Trim().Replace('\\', '/').TrimStart('/');

    private static string ReplaceFirst(string source, string target, string replacement)
    {
        var pos = source.IndexOf(target, StringComparison.Ordinal);
        return pos < 0 ? source : string.Concat(source.AsSpan(0, pos), replacement, source.AsSpan(pos + target.Length));
    }

    private static string SanitizeGoalSlug(string raw)
    {
        var sb = new StringBuilder(raw.Length);
        var prevDash = true;
        foreach (var ch in raw)
        {
            if (char.IsAsciiLetterOrDigit(ch))
            {
                sb.Append(char.ToLowerInvariant(ch));
                prevDash = false;
            }
            else if (!prevDash)
            {
                sb.Append('-');
                prevDash = true;
            }
        }

        var slug = sb.ToString().Trim('-');
        if (slug.Length == 0) { slug = "change"; }
        return slug.Length <= 36 ? slug : slug[..36].TrimEnd('-');
    }

    private static string ValidateGitRef(string raw)
    {
        var trimmed = raw.Trim();
        if (string.IsNullOrWhiteSpace(trimmed)
            || trimmed.StartsWith('-')
            || trimmed.Contains("..", StringComparison.Ordinal)
            || trimmed.Any(static c => char.IsWhiteSpace(c) || char.IsControl(c)))
        {
            throw new ArgumentException($"Invalid git ref '{raw}'.", nameof(raw));
        }
        return trimmed;
    }

    private static string StripUrlCredentials(string rawUrl)
    {
        if (Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri) && !string.IsNullOrEmpty(uri.UserInfo))
        {
            var builder = new UriBuilder(uri) { UserName = string.Empty, Password = string.Empty };
            return builder.Uri.ToString();
        }
        return rawUrl;
    }

    private static bool IsLocalFilesystemRemote(string remoteUrl)
    {
        var u = remoteUrl.Trim();
        if (u.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            || u.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || u.StartsWith("ssh://", StringComparison.OrdinalIgnoreCase)
            || u.StartsWith("git@", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return u.StartsWith("file://", StringComparison.OrdinalIgnoreCase)
            || Path.IsPathRooted(u)
            || Directory.Exists(u);
    }

    private static string NewJobId() => "inowb-" + Guid.NewGuid().ToString("N")[..10];
}

internal static class InoWorkbenchBackgroundWorkRunner
{
    public static Task Launch(
        ILocalDevBoxExecutor localExecutor,
        EdgeAuthority? edge,
        Caller? capturedCaller,
        IWork workProxy,
        BoundedCache<string, DevBoxCommandResult> resultCache,
        ILogger logger,
        string workId,
        string brainId,
        string workspaceRoot,
        string executable,
        string[] args,
        string? workingSubdir,
        int clampedTimeout)
        => Task.Run(async () =>
        {
            try
            {
                var resp = await localExecutor.ExecuteAsync(
                    new DevBoxAgentRequest(
                        workId,
                        brainId,
                        "ino-wb",
                        "exec",
                        WorkspaceRoot: workspaceRoot,
                        Executable: executable,
                        Args: args,
                        WorkingSubdir: workingSubdir,
                        TimeoutSeconds: clampedTimeout),
                    CancellationToken.None).ConfigureAwait(false);

                var res = resp.CommandResult ?? new DevBoxCommandResult(resp.Ok ? 0 : 1, string.Empty, resp.Error ?? string.Empty, 0);
                resultCache.Set(workId, res);

                using var scope = edge is not null && capturedCaller is not null ? edge.Enter(capturedCaller) : null;
                if (resp.Ok && res.ExitCode == 0 && !res.TimedOut)
                {
                    await workProxy.Advance(workId, 1, 1, CancellationToken.None).ConfigureAwait(false);
                    await workProxy.Complete(workId, CancellationToken.None).ConfigureAwait(false);
                }
                else
                {
                    var err = res.TimedOut
                        ? $"Timed out after {clampedTimeout}s."
                        : (!string.IsNullOrWhiteSpace(resp.Error) ? resp.Error : $"Command exited with code {res.ExitCode}.");
                    await workProxy.Fail(workId, err, CancellationToken.None).ConfigureAwait(false);
                }
            }
            catch (Exception ex)
            {
                logger.LogDebug(ex, "Background StartCommandWork '{WorkId}' faulted.", workId);
                try
                {
                    using var scope = edge is not null && capturedCaller is not null ? edge.Enter(capturedCaller) : null;
                    await workProxy.Fail(workId, ex.Message, CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception inner)
                {
                    logger.LogDebug(inner, "Recording StartCommandWork failure skipped for '{WorkId}'.", workId);
                }
            }
        }, CancellationToken.None);
}
