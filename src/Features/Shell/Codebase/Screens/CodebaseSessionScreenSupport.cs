using DigitalBrain;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Apps.Session;
using IntoChat.OS.Modules.Workspace.Session;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Apps.Codebase;

internal static class CodebaseSessionScreenSupport
{
    public static AppBundle CreateBundle() => AppBundle.FromScreen<CodebaseSessionScreen>(
        CodebaseSessionScreen.AppName,
        "1.0.0",
        description: "Codebase session workbench over the one CodebaseSession aggregate: repository tree, selected file/diff view, symbol search and the IWork task panel.",
        operations:
        [
            new("open", "Open a repository in the session: loads the tree, solution path, Roslyn/CodeGraph snapshots and tasks."),
            new("select", "Select a file, symbol, diagnostic, diff hunk or task in the session."),
            new("expand", "Expand or collapse a folder path in the tree."),
            new("search", "Search symbols and files in the open repository through Roslyn and CodeGraph."),
            new("refresh", "Refresh the read-only projection of IWork tasks."),
            new("trash", "Request person-confirmed removal of a worktree file (never deletes without approval)."),
            new("cancel-task", "Cancel a durable work task through IWork.Cancel."),
            new("complete-task", "Complete a durable work task through IWork.Complete."),
            new("select-task", "Point the session at a work task."),
            new("gi-feedback", "Record +1.0 / -1.0 closed-loop DecisionGate & Graph B feedback for the latest turn."),
        ],
        toolbar: [new("refresh", Icon: "refresh-cw", Label: "Refresh")]);

    public static string ResolveOpenPath(CodebaseOpen open, IConfiguration? configuration)
        => !string.IsNullOrWhiteSpace(open.Repository)
            ? open.Repository.Trim()
            : (!string.IsNullOrWhiteSpace(open.Value) ? open.Value.Trim() : WorkspaceScreenSupport.ResolveDefaultWorkspacePath(configuration));

    public static (string Domain, string ContextText, string Action, string? TurnId) ResolveGiFeedback(
        CodebaseGiFeedback feedback,
        CodebaseScreenState state)
    {
        var latest = (state.RecentGiReceipts ?? []).LastOrDefault();
        var domain = !string.IsNullOrWhiteSpace(feedback.Domain) ? feedback.Domain! : (latest?.ActiveVennHeadId ?? "intochat/codebase-guardian");
        var contextText = !string.IsNullOrWhiteSpace(feedback.ContextText) ? feedback.ContextText! : (state.Selection?.Describe() ?? state.Repository ?? "codebase");
        var action = !string.IsNullOrWhiteSpace(feedback.Action)
            ? feedback.Action!
            : (latest?.SelectedRoute is { Length: > 0 } r && r != "none" ? r : (feedback.Score >= 0 ? "approve-clean-ddd-csharp" : "reject-swallow-catch"));
        return (domain, contextText, action, feedback.TurnId ?? latest?.TurnId);
    }

    public static async Task<CodebaseScreenState> BuildSnapshotAsync(
        ICodebaseSession session,
        CodebaseScreenState state,
        string status,
        CodebaseTrashResult? trash,
        CancellationToken ct)
    {
        var info = await session.State(ct).ConfigureAwait(true);
        var excerpt = info.Selection is { Kind: not CodebaseSelectionKind.None } selection
            ? await session.ReadLines(selection.Line, 20, ct).ConfigureAwait(true)
            : [];
        return state.Snapshot(info) with
        {
            Status = status,
            Excerpt = excerpt,
            LastTrashPlanId = trash?.PlanId ?? state.LastTrashPlanId,
            LastTrashOutcome = trash?.Reason ?? state.LastTrashOutcome,
        };
    }

    public static async Task FollowSessionAsync<TSignal>(INeuronContext context, NeuronId id, string key, ILogger logger) where TSignal : Signal
    {
        try
        {
            if (context.ClassOf("codebase.session") is not null) { await context.Wires.Ensure<TSignal>(new NeuronId(id.Brain, "codebase.session", key)).ConfigureAwait(true); }
        }
        catch (Exception error) when (error is not OperationCanceledException) { logger.LogDebug(error, "Following the codebase session for {Signal} is optional in this host.", typeof(TSignal).Name); }
    }

    public static async Task FollowWorkOptionalAsync(INeuronContext context, NeuronId id, ILogger logger)
    {
        try
        {
            if (context.ClassOf("ai.work") is not null) { await context.Wires.Ensure<WorkChanged>(new NeuronId(id.Brain, "ai.work", IWork.DefaultKey)).ConfigureAwait(true); }
        }
        catch (Exception error) when (error is not OperationCanceledException) { logger.LogDebug(error, "Following IWork for the codebase screen is optional in this host."); }
    }

    public static string NormalizeTaskId(string workId)
        => workId.StartsWith("task:", StringComparison.Ordinal) ? workId["task:".Length..] : workId;

    public static (string Kind, string Path) ParseTreeNode(string id)
        => id.StartsWith("file:", StringComparison.Ordinal) ? ("file", id["file:".Length..])
            : id.StartsWith("symbol:", StringComparison.Ordinal) ? ("symbol", id["symbol:".Length..])
            : id.StartsWith("diag:", StringComparison.Ordinal) ? ("diagnostic", id["diag:".Length..])
            : id.StartsWith("hunk:", StringComparison.Ordinal) ? ("diff-hunk", id["hunk:".Length..])
            : id.StartsWith("task:", StringComparison.Ordinal) ? ("task", id["task:".Length..])
            : ("file", id);
}
