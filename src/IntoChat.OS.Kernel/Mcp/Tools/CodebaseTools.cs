using System.ComponentModel;
using DigitalBrain;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.Apps.Session;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace IntoChat.OS.Kernel.Mcp.Tools;

/// <summary>
/// First-class MCP codebase session tools backed by <see cref="ICodebaseSession"/> / <see cref="ICodebaseSessionView"/>:
/// read the selection and projected IWork tasks, select a file/symbol/diagnostic/diff-hunk/task, search symbols, and open a repository.
/// Reads are the same session Ino, voice and the screen use; destructive actions stay gated by the person confirmation.
/// </summary>
[McpServerToolType]
internal sealed class CodebaseTools(
    INeuronProxies brain,
    McpCaller caller,
    ILogger<CodebaseTools> logger,
    IHttpContextAccessor? httpContextAccessor = null)
{
    private readonly ILogger _logger = logger;

    private const string ViewName = "codebase_view";
    private const string OpenName = "codebase_open";
    private const string SelectName = "codebase_select";
    private const string SearchName = "codebase_search";
    private const string TasksName = "codebase_tasks";
    private const string TrashName = "codebase_trash";
    private const string RecordOutcomeName = "codebase_record_outcome";
    private const string VerifyBuildName = "codebase_verify_build_oracle";
    private const string AtlasName = "codebase_atlas";

    private ICodebaseSession Session(string tool)
    {
        var stamped = caller.Stamp(tool);
        if (GuestSurface.Is(stamped))
        {
            throw new UnauthorizedAccessException($"A guest session cannot use {tool}.");
        }

        return brain.Get<ICodebaseSession>(ICodebaseSession.Key(stamped.Brain));
    }

    private ICodebaseSession AuthorizedSession(string tool)
    {
        var brainId = LocalBrainToolAuth.AuthorizeBrain(caller, httpContextAccessor, tool);
        return brain.Get<ICodebaseSession>(ICodebaseSession.Key(brainId));
    }

    private ICodebaseSessionView View(string tool)
    {
        var stamped = caller.Stamp(tool);
        if (GuestSurface.Is(stamped))
        {
            throw new UnauthorizedAccessException($"A guest session cannot use {tool}.");
        }

        return brain.Get<ICodebaseSessionView>(new NeuronId(stamped.Brain, "codebase.view", ICodebaseSessionView.DefaultKey));
    }

    [McpServerTool(Name = ViewName), Description("Read the current codebase session: repository, selection, IWork task projection and symbol hits.")]
    public Task<CallToolResult> View([Description("Optional symbol or file query; when set the tree/search hits are included.")] string? query = null, CancellationToken cancellationToken = default)
        => McpToolResults.ExecuteAsync<CodebaseTools>(async () =>
        {
            var session = Session(ViewName);
            var state = await session.State(cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(query))
            {
                return McpToolResults.Json(state, CodebaseSessionJsonContext.Default.CodebaseSessionInfo);
            }

            var hits = await session.Search(query, 25, cancellationToken).ConfigureAwait(false);
            return McpToolResults.Json(state with { TreeNodes = hits.Select(static h => $"{h.Kind}:{h.Name}@{h.RelativePath}:{h.Line}").ToArray() }, CodebaseSessionJsonContext.Default.CodebaseSessionInfo);
        }, _logger);

    [McpServerTool(Name = OpenName), Description("Open an allowlisted repository in the brain's codebase session.")]
    public Task<CallToolResult> Open(
        [Description("Allowlisted repository path or configured hug name.")] string repository,
        [Description("Optional solution path relative to the repository.")] string? solutionPath = null,
        CancellationToken cancellationToken = default)
        => McpToolResults.ExecuteAsync<CodebaseTools>(async () =>
        {
            var info = await AuthorizedSession(OpenName).Open(repository, solutionPath, cancellationToken).ConfigureAwait(false);
            return McpToolResults.Json(info, CodebaseSessionJsonContext.Default.CodebaseSessionInfo);
        }, _logger);

    [McpServerTool(Name = SelectName), Description("Select a file, symbol, diagnostic, diff-hunk or task in the codebase session so Ino's turn context points at it.")]
    public Task<CallToolResult> Select(
        [Description("Selection kind: file, symbol, diagnostic, diff-hunk or task.")] string kind,
        [Description("Repository-relative path (or task id for kind=task).")] string? path = null,
        [Description("1-based line number, when known.")] int? line = null,
        [Description("1-based column number, when known.")] int? column = null,
        [Description("Symbol id, for kind=symbol or diagnostic.")] string? symbolId = null,
        [Description("Symbol display name.")] string? symbol = null,
        [Description("Optional detail (for example a diagnostic id or hunk label).")] string? detail = null,
        CancellationToken cancellationToken = default)
        => McpToolResults.ExecuteAsync<CodebaseTools>(async () =>
        {
            var selection = await Session(SelectName).Select(kind, path, line, column, symbolId, symbol, detail, cancellationToken).ConfigureAwait(false);
            return McpToolResults.Json(selection, CodebaseSessionJsonContext.Default.CodebaseSelection);
        }, _logger);

    [McpServerTool(Name = SearchName), Description("Search symbols and files in the open codebase session through Roslyn and CodeGraph.")]
    public Task<CallToolResult> Search(
        [Description("Symbol name or partial query.")] string query,
        [Description("Maximum hits to return (1..100).")] int limit = 25,
        CancellationToken cancellationToken = default)
        => McpToolResults.ExecuteAsync<CodebaseTools>(async () =>
        {
            var hits = await Session(SearchName).Search(query, limit, cancellationToken).ConfigureAwait(false);
            return McpToolResults.Json(hits, CodebaseSessionJsonContext.Default.CodebaseSymbolHitArray);
        }, _logger);

    [McpServerTool(Name = TasksName), Description("Refresh and read the read-only projection of IWork tasks in the codebase session.")]
    public Task<CallToolResult> Tasks(CancellationToken cancellationToken = default)
        => McpToolResults.ExecuteAsync<CodebaseTools>(async () =>
        {
            var tasks = await Session(TasksName).RefreshTasks(cancellationToken).ConfigureAwait(false);
            return McpToolResults.Json(tasks, CodebaseSessionJsonContext.Default.CodebaseTaskItemArray);
        }, _logger);

    [McpServerTool(Name = TrashName), Description("Ask a person to confirm trashing (removing) a worktree file. Never deletes without an approved person confirmation; returns the plan id and outcome.")]
    public Task<CallToolResult> Trash(
        [Description("Repository-relative path to trash; defaults to the current selection.")] string? path = null,
        CancellationToken cancellationToken = default)
        => McpToolResults.ExecuteAsync<CodebaseTools>(async () =>
        {
            var result = await Session(TrashName).RequestTrash(path, cancellationToken).ConfigureAwait(false);
            return McpToolResults.Json(result, CodebaseSessionJsonContext.Default.CodebaseTrashResult);
        }, _logger);

    [McpServerTool(Name = RecordOutcomeName), Description("Record closed-loop +1.0/-1.0 feedback for a codebase session turn or review into IDecisionGate and Graph B.")]
    public Task<CallToolResult> RecordOutcome(
        [Description("Decision or skill domain (e.g. 'intochat/codebase-guardian').")] string domain,
        [Description("Code context or diff summary.")] string contextText,
        [Description("Chosen action or verdict.")] string action,
        [Description("Outcome score in [-1.0, +1.0] (+1.0 good/pass, -1.0 bad/reject).")] double outcomeScore,
        [Description("Optional turn receipt TurnId.")] string? turnId = null,
        CancellationToken cancellationToken = default)
        => McpToolResults.ExecuteAsync<CodebaseTools>(async () =>
        {
            var result = await Session(RecordOutcomeName)
                .RecordTurnOutcome(domain, contextText, action, outcomeScore, turnId, cancellationToken)
                .ConfigureAwait(false);
            return McpToolResults.Json(result, CodebaseSessionJsonContext.Default.DecisionOutcomeResult);
        }, _logger);

    [McpServerTool(Name = VerifyBuildName), Description("Run the real dotnet build + Roslyn analyzer (DB0050/DB0053/IL2026/CS*) + git diff oracle on the open repository and record automatic +1.0/-1.0 feedback into DecisionGate and Graph B.")]
    public Task<CallToolResult> VerifyBuildOracle(
        [Description("Optional relative .csproj or .slnx path (defaults to the session's SolutionPath).")] string? target = null,
        [Description("Optional GiTurnReceipt TurnId to bind the compiler verdict to.")] string? turnId = null,
        CancellationToken cancellationToken = default)
        => McpToolResults.ExecuteAsync<CodebaseTools>(async () =>
        {
            var report = await AuthorizedSession(VerifyBuildName)
                .VerifyBuildOracle(target, turnId, cancellationToken)
                .ConfigureAwait(false);
            return McpToolResults.Json(report, CodebaseSessionJsonContext.Default.CodebaseBuildOracleReport);
        }, _logger);

    [McpServerTool(Name = AtlasName), Description("Build the 3-tier Codebase Architecture Atlas (Bounded Contexts/Layers -> Modules/Slices -> Hotspot Files & Callers) enriched with active IWork tasks and GI receipts.")]
    public Task<CallToolResult> Atlas(
        [Description("Optional relative directory prefix to zoom Tier-2 file hotspots into.")] string? focusPath = null,
        CancellationToken cancellationToken = default)
        => McpToolResults.ExecuteAsync<CodebaseTools>(async () =>
        {
            var atlas = await Session(AtlasName).BuildAtlas(focusPath, cancellationToken).ConfigureAwait(false);
            return McpToolResults.Json(atlas, CodebaseSessionJsonContext.Default.CodebaseAtlasSnapshot);
        }, _logger);
}
