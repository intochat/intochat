using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Confirmation;
using DigitalBrain.Contracts;
using DigitalBrain.Graph;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Decisions;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Apps.Session;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using IntoChat.OS.Modules.Workspace.Entities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Workspace.Session;

[Signal("codebase.gi-receipt-attached")]
internal sealed record CodebaseGiReceiptAttached(string Brain, GiTurnReceipt Receipt) : Signal;

[Signal("codebase.turn-outcome-recorded")]
internal sealed record CodebaseTurnOutcomeRecorded(string Brain, string Domain, string Action, double Score) : Signal;

[Neuron("codebase.session")]
internal sealed partial class CodebaseSessionNeuron(
    ILogger<CodebaseSessionNeuron>? logger = null,
    IServiceProvider? services = null,
    IConfiguration? configuration = null) : Neuron<CodebaseSessionInfo>, ICodebaseSession
{
    public const string TypeName = "codebase.session";
    public const string SelectionEntryName = "codebase.selection";
    public const string TreeSlotKey = "tree";
    public const string DiffSlotKey = "diff";
    public const string TasksSlotKey = "tasks";
    public const string SearchSlotKey = "search";

    static CodebaseSessionNeuron() => RuntimeProtocol.Register(WorkspaceJsonContext.Default);

    private CodebaseSessionInfo Current => NormalizeState(base.State);
    private CodebaseSessionPorts Ports => new(logger, GetOptional, ApplyEditAsync, ConfirmAsync, WorktreeFileExistsAsync, WorktreeDeleteAsync);
    private CodebaseBuildOracleRunner Oracle => new(logger, RecordTurnOutcome, () => Context.ClassOf("ai.resonance") is not null ? Brain.Get<IResonanceField>(IResonanceField.DefaultKey) : null);
    private CodebaseTrashCoordinator Trash => new(logger, () => Current, () => Ports, CallerName, s => Store(s), (s, sig) => Save(s, [sig]));

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken);
        await FollowOptionalAsync<IWork, WorkChanged>(IWork.DefaultKey).ConfigureAwait(true);
        if (Context.ClassOf(ConfirmationsNeuron.NeuronType) is not null)
        {
            try { await Context.Wires.Ensure<ConfirmationResolved>(IConfirmationRequests.Of(Id.Brain)).ConfigureAwait(true); }
            catch (Exception ex) when (ex is not OperationCanceledException) { logger?.LogDebug(ex, "Following runtime.confirmations is optional."); }
        }
    }

    private async Task FollowOptionalAsync<TNeuron, TSignal>(string key) where TNeuron : class where TSignal : Signal
    {
        try { await Context.Wires.Ensure<TSignal>(new NeuronId(Id.Brain, DefaultNeuronTypeAttribute.Of(typeof(TNeuron)) ?? typeof(TNeuron).Name, key)).ConfigureAwait(true); }
        catch (Exception ex) when (ex is not OperationCanceledException) { logger?.LogDebug(ex, "Following {Neuron} ({Key}) is optional.", typeof(TNeuron).Name, key); }
    }

    [On]
    public Task OnWorkChanged(WorkChanged? changed, CancellationToken ct = default)
        => changed is null ? Task.CompletedTask : RefreshProjectionAsync("work.changed", ct);

    public async Task<CodebaseSessionInfo> Open(string repository, string? solutionPath = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repository);
        var ports = Ports;
        var resolved = await CodebaseWorktreeOperations.ResolveRepositoryAsync(ports, configuration, repository.Trim(), logger, cancellationToken).ConfigureAwait(true)
            ?? throw new InvalidOperationException($"Repository '{repository.Trim()}' is not a readable codebase here. Add it to the Roslyn 'Repositories' or 'AllowedRoots' configuration, or use a configured checkout.");
        var state = Current;
        var cleanSolution = CodebaseWorktreeOperations.NormalizeSolution(solutionPath, resolved);
        _ = CodebaseSessionProjection.TreeFromRepository(resolved, CodebaseWorktreeOperations.ReadTreeFiles(resolved, logger), out var visible);
        var next = state with
        {
            Repository = resolved, WorktreePath = resolved, SolutionPath = cleanSolution,
            Selection = state.Selection is not null && string.Equals(state.Selection.Repository, resolved, StringComparison.Ordinal) ? state.Selection : CodebaseSelection.None,
            ExpandedPaths = state.ExpandedPaths ?? [], TreeNodes = visible,
            RoslynSnapshot = CodebaseSnapshots.RoslynOf(await ports.RoslynStateAsync(cancellationToken).ConfigureAwait(true)),
            CodeGraphSnapshot = CodebaseSnapshots.CodeGraphOf(await ports.CodeGraphIndexAsync(resolved, cancellationToken).ConfigureAwait(true)),
            Tasks = await ProjectTasksAsync(ports, cancellationToken).ConfigureAwait(true),
            Revision = state.Revision + 1, LastAction = "open",
        };
        await Save(next, [new CodebaseSessionOpened(resolved, cleanSolution, CallerName())]).ConfigureAwait(true);
        await ApplySelectionContextAsync(next.Selection).ConfigureAwait(true);
        return next;
    }

    public new Task<CodebaseSessionInfo> State(CancellationToken cancellationToken = default) => Task.FromResult(Current);

    public async Task<CodebaseSelection> Select(
        string kind, string? path = null, int? line = null, int? column = null, string? symbolId = null, string? symbol = null, string? detail = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(kind);
        var parsedKind = CodebaseWorktreeOperations.ParseSelectionKind(kind) ?? throw new ArgumentException($"Unknown selection kind '{kind}'.", nameof(kind));
        var state = Current;
        var cleanPath = parsedKind is CodebaseSelectionKind.Task ? (string.IsNullOrWhiteSpace(path) ? null : path.Trim()) : CodebaseSessionProjection.ValidateRelativePath(path);
        var selection = parsedKind switch
        {
            CodebaseSelectionKind.Task => new CodebaseSelection(parsedKind, state.Repository, cleanPath ?? detail, Detail: detail ?? cleanPath ?? "task"),
            CodebaseSelectionKind.Symbol => CodebaseSelection.SymbolAt(state.Repository ?? string.Empty, cleanPath ?? string.Empty, symbolId ?? (cleanPath ?? "") + "#" + (symbol ?? ""), symbol ?? symbolId, line),
            CodebaseSelectionKind.None => CodebaseSelection.None,
            _ => new CodebaseSelection(parsedKind, state.Repository, cleanPath, line, column, SymbolId: symbolId, Symbol: symbol, Detail: detail ?? symbolId),
        };
        var next = state with { Selection = selection, Revision = state.Revision + 1, LastAction = "select" };
        await Save(next, [new CodebaseSelectionChanged(selection, CallerName())]).ConfigureAwait(true);
        await ApplySelectionContextAsync(selection).ConfigureAwait(true);
        return selection;
    }

    public async Task<CodebaseSessionInfo> Expand(string path, bool isExpanded, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var clean = path.Trim().Replace('\\', '/').Trim('/');
        if (clean.StartsWith("folder:", StringComparison.Ordinal)) { clean = clean["folder:".Length..]; }
        if (clean == "repo") { clean = string.Empty; }
        var state = Current;
        var set = new SortedSet<string>(state.ExpandedPaths ?? [], StringComparer.Ordinal);
        if (isExpanded) { set.Add(clean); } else { set.Remove(clean); }
        var next = state with { ExpandedPaths = [.. set], Revision = state.Revision + 1, LastAction = "expand" };
        await Save(next, [new CodebaseSelectionChanged(state.Selection ?? CodebaseSelection.None, CallerName())]).ConfigureAwait(true);
        return next;
    }

    public async Task<CodebaseSymbolHit[]> Search(string query, int limit = 25, CancellationToken cancellationToken = default)
    {
        var state = Current;
        if (string.IsNullOrWhiteSpace(query)) { return []; }
        var bounded = Math.Clamp(limit, 1, 100);
        var ports = Ports;
        var hits = new List<CodebaseSymbolHit>();
        if (!string.IsNullOrWhiteSpace(state.Repository) && await ports.CodeGraphSearchAsync(state.Repository, query, bounded, cancellationToken).ConfigureAwait(true) is { } graph)
        {
            hits.AddRange(graph.Symbols.Select(static s => new CodebaseSymbolHit(s.Name, s.Kind, s.RelativePath, s.Line, s.Container, s.Signature)));
        }
        foreach (var sym in await ports.RoslynSearchAsync(query, bounded, cancellationToken).ConfigureAwait(true))
        {
            if (hits.Count >= bounded) { break; }
            hits.Add(new CodebaseSymbolHit(sym.Name, sym.Kind, sym.RelativePath, sym.Line, sym.ProjectName, sym.DisplayName));
        }
        return [.. hits.Take(bounded)];
    }

    public Task<CodebaseTaskItem[]> RefreshTasks(CancellationToken cancellationToken = default) => RefreshProjectionAsync("refresh-tasks", cancellationToken);

    [ReadOnlyCall, Interleaves]
    public Task<CodebaseFileLine[]> ReadLines(int? aroundLine = null, int radius = 20, CancellationToken cancellationToken = default)
    {
        var state = Current;
        var clean = CodebaseSessionProjection.ValidateRelativePath(state.Selection?.Path ?? (state.TreeNodes ?? []).FirstOrDefault());
        var text = clean is not null && state.Repository is not null ? Ports.ReadWorktreeFile(state.Repository, clean) : null;
        return Task.FromResult(CodebaseWorktreeOperations.ExcerptLines(text, aroundLine ?? state.Selection?.Line, radius));
    }

    public async Task<CodebaseTaskItem> CancelTask(string workId, string? reason = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workId);
        var work = Ports.Work ?? throw new InvalidOperationException("IWork is not available in this host.");
        var item = CodebaseSessionProjection.ToItem(await work.Cancel(workId.Trim(), reason, cancellationToken).ConfigureAwait(true));
        await RefreshProjectionAsync("cancel-task", cancellationToken).ConfigureAwait(true);
        await TryForwardTaskOutcomeAsync(item, -1.0, reason ?? "Task cancelled", cancellationToken).ConfigureAwait(true);
        return item;
    }

    public async Task<CodebaseTaskItem> CompleteTask(string workId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workId);
        var work = Ports.Work ?? throw new InvalidOperationException("IWork is not available in this host.");
        await work.Complete(workId.Trim(), cancellationToken).ConfigureAwait(true);
        var snapshot = await work.Inspect(workId.Trim(), cancellationToken).ConfigureAwait(true);
        await RefreshProjectionAsync("complete-task", cancellationToken).ConfigureAwait(true);
        var item = snapshot is { } ins ? CodebaseSessionProjection.ToItem(ins) : new CodebaseTaskItem(workId.Trim(), workId.Trim(), "unknown", workId.Trim(), "completed", 0, 0);
        await TryForwardTaskOutcomeAsync(item, 1.0, "Task completed", cancellationToken).ConfigureAwait(true);
        return item;
    }

    public async Task<CodebaseSessionInfo> AttachGiReceipt(GiTurnReceipt receipt, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        var state = Current;
        var merged = (state.RecentGiReceipts ?? []).Where(r => !string.Equals(r.TurnId, receipt.TurnId, StringComparison.Ordinal)).Append(receipt).TakeLast(16).ToArray();
        var next = state with { RecentGiReceipts = merged, Revision = state.Revision + 1, LastAction = "gi-receipt" };
        await Save(next, new CodebaseGiReceiptAttached(Id.Brain.Value, receipt)).ConfigureAwait(true);
        return next;
    }

    public async Task<DecisionOutcomeResult> RecordTurnOutcome(
        string domain, string contextText, string action, double outcomeScore, string? turnId = null, CancellationToken cancellationToken = default)
    {
        var state = Current;
        var score = Math.Clamp(outcomeScore, -1.0, 1.0);
        var cleanDomain = string.IsNullOrWhiteSpace(domain) ? "intochat/codebase-guardian" : domain.Trim();
        var cleanAction = string.IsNullOrWhiteSpace(action) ? (score >= 0 ? "approve-clean-ddd-csharp" : "reject-swallow-catch") : action.Trim();
        var cleanCtx = string.IsNullOrWhiteSpace(contextText) ? (state.Selection?.Describe() ?? state.Repository ?? "codebase-session") : contextText.Trim();
        var outcomeResult = Context.ClassOf("ai.decision-gate") is not null
            ? await Brain.Get<IDecisionGate>(IDecisionGate.DefaultKey).RecordOutcomeWithReceiptAsync(new DecisionOutcome(cleanDomain, cleanCtx, cleanAction, score), cancellationToken).ConfigureAwait(true)
            : new DecisionOutcomeResult(cleanDomain, 0, 0, false, null, 0);
        await RecordResonanceFeedbackAsync(cleanDomain, cleanAction, score, turnId, cancellationToken).ConfigureAwait(true);
        await UpdateReceiptOutcomeAsync(state, score, turnId, outcomeResult, cleanDomain, cleanAction).ConfigureAwait(true);
        return outcomeResult;
    }

    private async Task RecordResonanceFeedbackAsync(string cleanDomain, string cleanAction, double score, string? turnId, CancellationToken ct)
    {
        if (Context.ClassOf("ai.resonance") is null) { return; }
        var resonance = Brain.Get<IResonanceField>(IResonanceField.DefaultKey);
        var targetKnot = !string.IsNullOrWhiteSpace(turnId) ? $"zettel:turn:{turnId.Trim()}" : $"zettel:codebase:{CodebaseBuildOracleRunner.SanitizeFeedbackToken(cleanAction)}";
        if (score >= 0)
        {
            _ = await resonance.Observe(new KnotObservation(targetKnot, KnotModality.StablePattern, null, $"codebase/{cleanDomain}",
                [$"domain:{cleanDomain}", $"action:{cleanAction}"], (float)Math.Clamp(score, 0.1, 1.3),
                $"Codebase feedback +{score:0.0}: {cleanAction} ({cleanDomain})"), ct).ConfigureAwait(true);
            return;
        }
        _ = await resonance.Inhibit(new KnotInhibition($"ctx:codebase-reject:{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}",
            [targetKnot, $"action:{cleanAction}"], -1.0f, $"Codebase feedback {score:0.0}: {cleanAction} ({cleanDomain})"), ct).ConfigureAwait(true);
    }

    private async Task UpdateReceiptOutcomeAsync(CodebaseSessionInfo state, double score, string? turnId, DecisionOutcomeResult outcome, string domain, string action)
    {
        var receipts = state.RecentGiReceipts ?? [];
        if (receipts.Length == 0) { return; }
        var idx = !string.IsNullOrWhiteSpace(turnId) ? Array.FindLastIndex(receipts, r => string.Equals(r.TurnId, turnId.Trim(), StringComparison.Ordinal)) : receipts.Length - 1;
        if (idx < 0) { return; }
        var updated = (GiTurnReceipt[])receipts.Clone();
        var cur = updated[idx];
        updated[idx] = cur with
        {
            OutcomeStatus = score > 0 ? "Positive" : (score < 0 ? "Negative" : "Neutral"),
            TriggeredRecompile = cur.TriggeredRecompile || outcome.TriggeredRecompile,
            AutoCompileVersion = Math.Max(cur.AutoCompileVersion, outcome.AutoCompileVersion),
        };
        await Save(state with { RecentGiReceipts = updated, Revision = state.Revision + 1, LastAction = "gi-outcome" },
            new CodebaseTurnOutcomeRecorded(Id.Brain.Value, domain, action, score)).ConfigureAwait(true);
    }

    public Task<CodebaseBuildOracleReport> VerifyBuildOracle(string? targetProjectOrSolution = null, string? turnId = null, CancellationToken cancellationToken = default)
        => Oracle.VerifyAsync(Current, Ports, targetProjectOrSolution, turnId, cancellationToken);

    [ReadOnlyCall, Interleaves]
    public async Task<CodebaseAtlasSnapshot> BuildAtlas(string? focusPath = null, CancellationToken cancellationToken = default)
    {
        var state = Current;
        var repoRoot = state.Repository ?? CodebaseBuildOracleRunner.ResolveDefaultWorkspaceRoot(configuration);
        if (string.IsNullOrWhiteSpace(repoRoot) || !Directory.Exists(repoRoot)) { return new CodebaseAtlasSnapshot(); }
        return await CodebaseAtlasBuilder.BuildAsync(repoRoot, state.SolutionPath, focusPath, state.Tasks, state.RecentGiReceipts ?? [], Ports.CodeGraph, cancellationToken, logger).ConfigureAwait(true);
    }

    public Task<CodebaseTrashResult> RequestTrash(string? path = null, CancellationToken cancellationToken = default)
        => Trash.RequestTrashAsync(path, cancellationToken);

    [On]
    public Task OnConfirmationResolved(ConfirmationResolved? resolved, CancellationToken ct = default)
        => Trash.OnConfirmationResolvedAsync(resolved, ct);

    internal static string DescribeSelection(CodebaseSelection selection) => (selection ?? CodebaseSelection.None).Describe();

    private async Task ApplySelectionContextAsync(CodebaseSelection selection)
    {
        if (selection.Kind == CodebaseSelectionKind.None || Context.ClassOf("agent-context") is null) { return; }
        try
        {
            var entry = new AI.Agents.Context.ContextEntry(SelectionEntryName, DescribeSelection(selection), [], [AI.Agents.Context.ContextTags.UiFocus]);
            await Brain.Get<AI.Agents.Context.IAgentContext>(new NeuronId(Id.Brain, "agent-context", "context/ui.state")).Set(entry).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { logger?.LogDebug(ex, "Writing selection into context/ui.state failed."); }
    }

    private async Task<CodebaseTaskItem[]> RefreshProjectionAsync(string action, CancellationToken ct)
    {
        var state = Current;
        var tasks = await ProjectTasksAsync(Ports, ct).ConfigureAwait(true);
        var next = state with { Tasks = tasks, Revision = state.Revision + 1, LastAction = action };
        var changed = new CodebaseTasksChanged("*", "projection", tasks.Count(static t => t.IsActive), tasks.Count(static t => t.IsBlocked), tasks.Count(static t => t.IsTerminal), CallerName());
        await Save(next, [changed]).ConfigureAwait(true);
        return tasks;
    }

    private static async Task<CodebaseTaskItem[]> ProjectTasksAsync(CodebaseSessionPorts ports, CancellationToken ct)
        => CodebaseSessionProjection.Sorted([.. (await ports.WorkListAsync(ct).ConfigureAwait(true)).Select(CodebaseSessionProjection.ToItem)]);

    private async Task TryForwardTaskOutcomeAsync(CodebaseTaskItem item, double score, string detail, CancellationToken ct)
    {
        if (Context.ClassOf("ai.decision-gate") is null && Context.ClassOf("ai.resonance") is null) { return; }
        try { _ = await RecordTurnOutcome("intochat/codebase-guardian", $"{item.Title} ({detail})", score >= 0 ? "approve-clean-ddd-csharp" : "reject-swallow-catch", score, null, ct).ConfigureAwait(true); }
        catch (Exception ex) when (ex is not OperationCanceledException) { logger?.LogDebug(ex, "Task outcome forwarding skipped."); }
    }

    private string CallerName()
    {
        try
        {
            var caller = Context.Caller;
            if (caller is null) { return "unknown"; }
            if (!string.IsNullOrWhiteSpace(caller.For?.Principal)) { return caller.For.Principal; }
            if (!string.IsNullOrWhiteSpace(caller.For?.Account)) { return caller.For.Account; }
            return caller.Actor switch
            {
                Actor.Agent => "agent", Actor.App => "app", Actor.Module => "module", Actor.Scheduler => "scheduler",
                Actor.Kernel => "kernel", Actor.Person p => string.IsNullOrWhiteSpace(p.Principal) ? "person" : p.Principal, _ => "unknown",
            };
        }
        catch (InvalidOperationException) { return "unknown"; }
    }

    private object? GetOptional(Type contract, string key)
        => contract switch
        {
            _ when contract == typeof(IRoslynSolution) => ResolveTyped<IRoslynSolution>(contract, key),
            _ when contract == typeof(ICodeGraph) => ResolveTyped<ICodeGraph>(contract, key),
            _ when contract == typeof(IInoWorkbench) => ResolveTyped<IInoWorkbench>(contract, key),
            _ when contract == typeof(IWork) => ResolveTyped<IWork>(contract, key),
            _ when contract == typeof(ISourceControlEntity) => ResolveTyped<ISourceControlEntity>(contract, key),
            _ => null,
        };

    private T? ResolveTyped<T>(Type contract, string key) where T : class
    {
        try
        {
            var neuronType = DefaultNeuronTypeAttribute.Of(contract) ?? contract.Name;
            return Context.ClassOf(neuronType) is null ? null : Get<T>(new NeuronId(Id.Brain, neuronType, key));
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            logger?.LogDebug(ex, "Optional collaborator {Contract} ({Key}) unavailable.", contract.Name, key);
            return null;
        }
    }

    private async Task<DevBoxRoslynEditResult?> ApplyEditAsync(DevBoxRoslynEdit[] edits, string worktreeId, CancellationToken ct)
        => Ports.Roslyn is { } r ? await r.ApplyEdits(edits, ct).ConfigureAwait(true)
        : Ports.Workbench is { } w ? await w.RoslynApplyEdits(edits, worktreeId, ct).ConfigureAwait(true) : null;

    private async Task<ConfirmationAnswer> ConfirmAsync(ConfirmationPlan plan, CancellationToken ct)
    {
        if (Context.ClassOf("runtime.confirmations") is not null)
        {
            try
            {
                var res = await Brain.Get<IConfirmationRequests>(IConfirmationRequests.Of(Id.Brain)).Request(plan).WaitAsync(ct).ConfigureAwait(true);
                return res is { Outcome: ConfirmationOutcome.Approved } ? ConfirmationAnswer.ApprovedAnswer : res is not null ? ConfirmationAnswer.Denied : ConfirmationAnswer.Awaiting;
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { logger?.LogDebug(ex, "Confirmation failed."); return ConfirmationAnswer.Denied; }
        }
        if (services?.GetService<IConfirmations>() is { } confirmations)
        {
            return (await confirmations.Confirm(plan, ct).ConfigureAwait(true)).Outcome == ConfirmationOutcome.Approved ? ConfirmationAnswer.ApprovedAnswer : ConfirmationAnswer.Denied;
        }
        return ConfirmationAnswer.Denied;
    }

    private Task<bool> WorktreeFileExistsAsync(string path, CancellationToken ct) => Task.FromResult(File.Exists(path)).WaitAsync(ct);

    private async Task<bool> WorktreeDeleteAsync(string path, CancellationToken ct)
    {
        if (Ports.Workbench is not { } wb) { return false; }
        try { return (await wb.RunCommand("git", ["rm", "--quiet", "--", path], timeoutSeconds: 30, ct: ct).ConfigureAwait(true)) is { ExitCode: 0 }; }
        catch (Exception ex) when (ex is not OperationCanceledException) { logger?.LogDebug(ex, "git rm of {Path} failed.", path); return false; }
    }

    private static CodebaseSessionInfo NormalizeState(CodebaseSessionInfo? state)
        => state is null
            ? new(null, null, null, CodebaseSelection.None, [], [], null, null, [], 0, null, [])
            : state with
            {
                Selection = state.Selection ?? CodebaseSelection.None,
                ExpandedPaths = state.ExpandedPaths ?? [],
                TreeNodes = state.TreeNodes ?? [],
                Tasks = state.Tasks ?? [],
                PendingTrash = state.PendingTrash ?? [],
                RecentGiReceipts = state.RecentGiReceipts ?? [],
            };
}
