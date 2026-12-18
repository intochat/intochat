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

internal sealed partial class InoWorkbenchNeuron
{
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
}
