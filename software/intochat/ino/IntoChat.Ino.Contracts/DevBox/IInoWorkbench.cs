using System.ComponentModel;
using IntoChat.Contracts;
using IntoChat.Signals;

namespace IntoChat.Modules.Apps.DevBox;

[NeuronAlias("ino.workbench"), DefaultNeuronType("ino.workbench"), DefaultNeuronKey(DefaultKey)]
[Description("Owner-only software engineering workbench for Ino: isolated git worktrees with remote branch push, Passenger IDE MCP codebase analysis, Dart/Flutter analysis, and Windows FigCraft design sync.")]
public interface IInoWorkbench
{
    const string DefaultKey = "main";

    [Description("Create an isolated git worktree on an 'ino/<goal>' feature branch from the active local repository HEAD without dirtying the user's checkout.")]
    Task<InoWorktreeSession> PrepareWorktree(string goal, string? repositoryPath = null, string? baseRef = null, CancellationToken ct = default);

    [Orleans.Concurrency.ReadOnly, Description("List active isolated worktrees managed by Ino's engineering workbench.")]
    Task<InoWorktreeSession[]> ListWorktrees(CancellationToken ct = default);

    [Description("Remove and clean up a temporary git worktree once merged, pushed, or discarded.")]
    Task<bool> CleanupWorktree(string worktreeId, CancellationToken ct = default);

    [Orleans.Concurrency.ReadOnly, Description("Read a UTF-8 text file inside an isolated worktree (or the default local checkout when worktreeId is omitted).")]
    Task<string> ReadFile(string relativePath, string? worktreeId = null, int? startLine = null, int? maxLines = null, CancellationToken ct = default);

    [Description("Write or update a UTF-8 file inside an isolated worktree (refuses direct writes to the user's primary checkout unless worktreeId is provided).")]
    Task<string> WriteFile(string relativePath, string content, string worktreeId, CancellationToken ct = default);

    [Description("Apply a targeted exact-match substring replacement inside a file in an isolated worktree.")]
    Task<string> ReplaceInFile(string relativePath, string targetText, string replacementText, string worktreeId, CancellationToken ct = default);

    [Orleans.Concurrency.ReadOnly, Description("Extract a fast structural AST outline (classes, widgets, mixins, methods) of a Dart/Flutter .dart source file.")]
    Task<InoDartOutlineItem[]> DartOutline(string relativePath, string? worktreeId = null, CancellationToken ct = default);

    [Orleans.Concurrency.ReadOnly, Description("Run 'dart analyze' on the Flutter/Dart package (e.g. 'ui') inside the worktree or checkout and return structured diagnostics.")]
    Task<InoDartDiagnostic[]> DartAnalyze(string subDirectory = "ui", string? worktreeId = null, CancellationToken ct = default);

    [Description("Run a build, test, or verification command (e.g. 'dotnet', 'dart', 'flutter', 'git') inside an isolated worktree.")]
    Task<DevBoxCommandResult> RunCommand(string executable, string[] args, string? workingSubdir = null, string? worktreeId = null, int timeoutSeconds = 300, CancellationToken ct = default);

    [Description("Start a durable WorkUpdated-backed background command (up to 900s, bypassing the 100s grain turn limit) inside a worktree or checkout; await completion reactively via orchestration_await or ISignalWatch on WorkUpdated, then read output with ReadCommandWorkResult.")]
    Task<WorkUpdated> StartCommandWork(string executable, string[] args, string? workingSubdir = null, string? worktreeId = null, int timeoutSeconds = 900, CancellationToken ct = default)
        => throw new NotSupportedException();

    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave, Description("Read the captured DevBoxCommandResult of a completed StartCommandWork orchestrationId.")]
    Task<DevBoxCommandResult?> ReadCommandWorkResult(string workId, CancellationToken ct = default)
        => Task.FromResult<DevBoxCommandResult?>(null);

    [Description("Cancel an active StartCommandWork background execution by orchestrationId and steer its IOrchestrator to Cancelled.")]
    Task<bool> CancelCommandWork(string workId, CancellationToken ct = default)
        => Task.FromResult(false);

    [Orleans.Concurrency.AlwaysInterleave]
    Task RecordCommandWorkResult(string workId, DevBoxCommandResult result, CancellationToken ct = default)
        => Task.CompletedTask;

    [Description("Stage changes in an isolated 'ino/...' worktree, create a verified git commit, and optionally push the feature branch to the 'origin' remote.")]
    Task<InoWorktreeCommitResult> CommitAndPushWorktree(string worktreeId, string commitMessage, bool pushToRemote = true, CancellationToken ct = default);

    [Description("Fast-forward or merge a committed worktree branch into targetBranch (defaults to base ref), remove the worktree, and optionally delete the feature branch.")]
    Task<InoWorktreeMergeResult> MergeAndCleanupWorktree(string worktreeId, string? targetBranch = null, bool deleteBranch = true, CancellationToken ct = default)
        => throw new NotSupportedException();

    [Description("Prune stale or missing worktree entries and remove orphaned git worktrees.")]
    Task<int> PruneStaleWorktrees(CancellationToken ct = default)
        => Task.FromResult(0);

    [Description("Delegate a multi-file (>=3 files) software engineering feature, architectural refactor, or creative campaign to the mounted specialist pipeline ('software-engineering' / '@architect' -> '@scrum-master' -> '@developer' -> '@qa', or 'creative-studio' / '@creative-director') tracked durably by IOrchestrator.")]
    Task<InoDelegatedMissionResult> DelegateMission(
        string goal,
        string targetExperience = "software-engineering",
        string conversationId = "main",
        CancellationToken ct = default)
        => throw new NotSupportedException();
}
