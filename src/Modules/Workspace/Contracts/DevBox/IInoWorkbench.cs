using System.ComponentModel;
using IntoChat.OS.Contracts;
using IntoChat.OS.Modules.AI;

namespace IntoChat.OS.Modules.Apps.DevBox;

[GenerateSerializer, Alias("ino.workbench.worktree")]
public sealed record InoWorktreeSession(
    [property: Id(0)] string WorktreeId,
    [property: Id(1)] string BranchName,
    [property: Id(2)] string BaseRef,
    [property: Id(3)] string BaseSha,
    [property: Id(4)] string RepositoryPath,
    [property: Id(5)] string WorktreePath,
    [property: Id(6)] string? OriginUrl)
{
    public InoWorktreeSession() : this("", "", "", "", "", "", null) { }
}

[GenerateSerializer, Alias("ino.workbench.dart-diagnostic")]
public sealed record InoDartDiagnostic(
    [property: Id(0)] string Code,
    [property: Id(1)] string Severity,
    [property: Id(2)] string Message,
    [property: Id(3)] string RelativePath,
    [property: Id(4)] int Line,
    [property: Id(5)] int Column)
{
    public InoDartDiagnostic() : this("", "", "", "", 0, 0) { }
}

[GenerateSerializer, Alias("ino.workbench.dart-outline-item")]
public sealed record InoDartOutlineItem(
    [property: Id(0)] string Kind,
    [property: Id(1)] string Name,
    [property: Id(2)] string Signature,
    [property: Id(3)] int Line)
{
    public InoDartOutlineItem() : this("", "", "", 0) { }
}

[GenerateSerializer, Alias("ino.workbench.commit-result")]
public sealed record InoWorktreeCommitResult(
    [property: Id(0)] bool Succeeded,
    [property: Id(1)] string BranchName,
    [property: Id(2)] string CommitSha,
    [property: Id(3)] string[] ChangedFiles,
    [property: Id(4)] string DiffPreview,
    [property: Id(5)] bool PushedToRemote,
    [property: Id(6)] string? RemoteRef,
    [property: Id(7)] string? Detail)
{
    public InoWorktreeCommitResult() : this(false, "", "", [], "", false, null, null) { }
}

[GenerateSerializer, Alias("ino.workbench.merge-result")]
public sealed record InoWorktreeMergeResult(
    [property: Id(0)] bool Succeeded,
    [property: Id(1)] string TargetBranch,
    [property: Id(2)] string CommitSha,
    [property: Id(3)] bool WorktreeCleaned,
    [property: Id(4)] string Detail)
{
    public InoWorktreeMergeResult() : this(false, "", "", false, "") { }
}

[GenerateSerializer, Alias("ino.workbench.delegated-mission")]
public sealed record InoDelegatedMissionResult(
    [property: Id(0)] bool Routed,
    [property: Id(1)] string TargetExperience,
    [property: Id(2)] string ConversationId,
    [property: Id(3)] string EntryId,
    [property: Id(4)] string Summary)
{
    public InoDelegatedMissionResult() : this(false, "", "", "", "") { }
}

[NeuronAlias("ino.workbench"), DefaultNeuronType("ino.workbench"), DefaultNeuronKey(DefaultKey)]
[Description("Owner-only software engineering workbench for Ino: isolated git worktrees with remote branch push, live C# Roslyn AST diagnostics/edits, Dart/Flutter analysis, and Windows FigCraft design sync.")]
public interface IInoWorkbench
{
    const string DefaultKey = "main";

    [Description("Create an isolated git worktree on an 'ino/<goal>' feature branch from the active local repository HEAD without dirtying the user's checkout.")]
    Task<InoWorktreeSession> PrepareWorktree(string goal, string? repositoryPath = null, string? baseRef = null, CancellationToken ct = default);

    [ReadOnlyCall, Description("List active isolated worktrees managed by Ino's engineering workbench.")]
    Task<InoWorktreeSession[]> ListWorktrees(CancellationToken ct = default);

    [Description("Remove and clean up a temporary git worktree once merged, pushed, or discarded.")]
    Task<bool> CleanupWorktree(string worktreeId, CancellationToken ct = default);

    [ReadOnlyCall, Description("Read a UTF-8 text file inside an isolated worktree (or the default local checkout when worktreeId is omitted).")]
    Task<string> ReadFile(string relativePath, string? worktreeId = null, int? startLine = null, int? maxLines = null, CancellationToken ct = default);

    [Description("Write or update a UTF-8 file inside an isolated worktree (refuses direct writes to the user's primary checkout unless worktreeId is provided).")]
    Task<string> WriteFile(string relativePath, string content, string worktreeId, CancellationToken ct = default);

    [Description("Apply a targeted exact-match substring replacement inside a file in an isolated worktree.")]
    Task<string> ReplaceInFile(string relativePath, string targetText, string replacementText, string worktreeId, CancellationToken ct = default);

    [ReadOnlyCall, Description("Query live Roslyn C# compiler & semantic diagnostics across a worktree or specific project/file.")]
    Task<DevBoxDiagnosticHit[]> RoslynDiagnostics(string? relativePath = null, string? projectName = null, string? worktreeId = null, int limit = 60, CancellationToken ct = default);

    [ReadOnlyCall, Description("Search live Roslyn C# symbols (classes, records, methods, interfaces) in a worktree or checkout.")]
    Task<DevBoxSymbolHit[]> RoslynSearchSymbols(string query, string? worktreeId = null, int limit = 40, CancellationToken ct = default);

    [ReadOnlyCall, Description("Get the live Roslyn C# syntax & member outline of a .cs file.")]
    Task<DevBoxOutlineItem[]> RoslynOutline(string relativePath, string? worktreeId = null, CancellationToken ct = default);

    [ReadOnlyCall, Description("Find callers of a C# symbol using live Roslyn semantic analysis.")]
    Task<DevBoxCallerHit[]> RoslynCallers(string symbolId, string? worktreeId = null, int limit = 40, CancellationToken ct = default);

    [Description("Apply structured Roslyn syntax/member edits to C# files inside an isolated worktree and return updated compiler diagnostics + unified diff.")]
    Task<DevBoxRoslynEditResult> RoslynApplyEdits(DevBoxRoslynEdit[] edits, string worktreeId, CancellationToken ct = default);

    [ReadOnlyCall, Description("Extract a fast structural AST outline (classes, widgets, mixins, methods) of a Dart/Flutter .dart source file.")]
    Task<InoDartOutlineItem[]> DartOutline(string relativePath, string? worktreeId = null, CancellationToken ct = default);

    [ReadOnlyCall, Description("Run 'dart analyze' on the Flutter/Dart package (e.g. 'ui') inside the worktree or checkout and return structured diagnostics.")]
    Task<InoDartDiagnostic[]> DartAnalyze(string subDirectory = "ui", string? worktreeId = null, CancellationToken ct = default);

    [Description("Run a build, test, or verification command (e.g. 'dotnet', 'dart', 'flutter', 'git') inside an isolated worktree.")]
    Task<DevBoxCommandResult> RunCommand(string executable, string[] args, string? workingSubdir = null, string? worktreeId = null, int timeoutSeconds = 300, CancellationToken ct = default);

    [Description("Start a durable IOrchestrator-backed background command (up to 900s, bypassing the 100s grain turn limit) inside a worktree or checkout; await completion reactively via orchestration_await or ISignalWatch on OrchestrationChanged, then read output with ReadCommandWorkResult.")]
    Task<Orchestration> StartCommandWork(string executable, string[] args, string? workingSubdir = null, string? worktreeId = null, int timeoutSeconds = 900, CancellationToken ct = default)
        => throw new NotSupportedException();

    [ReadOnlyCall, Interleaves, Description("Read the captured DevBoxCommandResult of a completed StartCommandWork orchestrationId.")]
    Task<DevBoxCommandResult?> ReadCommandWorkResult(string workId, CancellationToken ct = default)
        => Task.FromResult<DevBoxCommandResult?>(null);

    [Description("Cancel an active StartCommandWork background execution by orchestrationId and steer its IOrchestrator to Cancelled.")]
    Task<bool> CancelCommandWork(string workId, CancellationToken ct = default)
        => Task.FromResult(false);

    [Interleaves]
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
    [CoreTool]
    Task<InoDelegatedMissionResult> DelegateMission(
        string goal,
        string targetExperience = "software-engineering",
        string conversationId = "main",
        CancellationToken ct = default)
        => throw new NotSupportedException();
}
