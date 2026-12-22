using DigitalBrain;
using IntoChat.OS.Access;
using IntoChat.OS.Confirmation;
using IntoChat.OS.Graph;
using IntoChat.OS.Modules.AI.Decisions;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Apps.Session;
using IntoChat.OS.Modules.Passenger;
using IntoChat.OS.Modules.Workspace.Entities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Workspace.Session;

internal static class CodebaseSessionCollaboration
{
    public static string CallerName(Caller? caller)
    {
        if (caller is null) { return "unknown"; }
        if (!string.IsNullOrWhiteSpace(caller.For?.Principal)) { return caller.For.Principal; }
        if (!string.IsNullOrWhiteSpace(caller.For?.Account)) { return caller.For.Account; }
        return caller.Actor switch
        {
            Actor.Agent => "agent",
            Actor.App => "app",
            Actor.Module => "module",
            Actor.Scheduler => "scheduler",
            Actor.Kernel => "kernel",
            Actor.Person p => string.IsNullOrWhiteSpace(p.Principal) ? "person" : p.Principal,
            _ => "unknown",
        };
    }

    public static async Task<CodebaseSymbolHit[]> SearchAsync(
        CodebaseSessionPorts ports, CodebaseSessionInfo state, string query, int limit, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(query)) { return []; }
        var bounded = Math.Clamp(limit, 1, 100);
        var hits = await ports.PassengerSearchAsync(state.Repository, query, bounded, ct).ConfigureAwait(false);
        if (hits.Length > 0 || string.IsNullOrWhiteSpace(state.Repository)) { return [.. hits.Take(bounded)]; }
        return SearchRepositoryFilesFallback(state.Repository, query.Trim(), bounded);
    }

    private static CodebaseSymbolHit[] SearchRepositoryFilesFallback(string repository, string query, int limit)
    {
        if (!Directory.Exists(repository)) { return []; }
        var hits = new List<CodebaseSymbolHit>();
        foreach (var file in CodebaseWorktreeOperations.ReadTreeFiles(repository, logger: null))
        {
            if (hits.Count >= limit) { break; }
            var name = Path.GetFileNameWithoutExtension(file);
            if (name.Contains(query, StringComparison.OrdinalIgnoreCase) || file.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                hits.Add(new CodebaseSymbolHit(name, "file", file, 1));
            }
        }
        return [.. hits];
    }

    public static async Task RecordResonanceFeedbackAsync(
        IResonanceField resonance, string cleanDomain, string cleanAction, double score, string? turnId, CancellationToken ct)
    {
        var targetKnot = !string.IsNullOrWhiteSpace(turnId) ? $"zettel:turn:{turnId.Trim()}" : $"zettel:codebase:{CodebaseBuildOracleRunner.SanitizeFeedbackToken(cleanAction)}";
        if (score >= 0)
        {
            _ = await resonance.Observe(new KnotObservation(targetKnot, KnotModality.StablePattern, null, $"codebase/{cleanDomain}",
                [$"domain:{cleanDomain}", $"action:{cleanAction}"], null, (float)Math.Clamp(score, 0.1, 1.3),
                $"Codebase feedback +{score:0.0}: {cleanAction} ({cleanDomain})"), ct).ConfigureAwait(false);
            return;
        }
        _ = await resonance.Inhibit(new KnotInhibition($"ctx:codebase-reject:{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}",
            [targetKnot, $"action:{cleanAction}"], -1.0f, $"Codebase feedback {score:0.0}: {cleanAction} ({cleanDomain})"), ct).ConfigureAwait(false);
    }

    public static async Task<ConfirmationAnswer> ConfirmAsync(
        IBrain brain, BrainId brainId, Func<string, bool> hasClass, IServiceProvider? services, ConfirmationPlan plan, ILogger? logger, CancellationToken ct)
    {
        if (hasClass("runtime.confirmations"))
        {
            try
            {
                var res = await brain.Get<IConfirmationRequests>(IConfirmationRequests.Of(brainId)).Request(plan).WaitAsync(ct).ConfigureAwait(false);
                return res is { Outcome: ConfirmationOutcome.Approved } ? ConfirmationAnswer.ApprovedAnswer : res is not null ? ConfirmationAnswer.Denied : ConfirmationAnswer.Awaiting;
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { logger?.LogDebug(ex, "Confirmation failed."); return ConfirmationAnswer.Denied; }
        }
        if (services?.GetService<IConfirmations>() is { } confirmations)
        {
            return (await confirmations.Confirm(plan, ct).ConfigureAwait(false)).Outcome == ConfirmationOutcome.Approved ? ConfirmationAnswer.ApprovedAnswer : ConfirmationAnswer.Denied;
        }
        return ConfirmationAnswer.Denied;
    }

    public static Task<CodebaseSessionInfo> NormalizeAsync(CodebaseSessionInfo? state)
        => Task.FromResult(NormalizeState(state));

    public static CodebaseSessionInfo NormalizeState(CodebaseSessionInfo? state)
        => state is null
            ? new(null, null, null, CodebaseSelection.None, [], [], null, null, [], 0, null)
            : state with
            {
                Selection = state.Selection ?? CodebaseSelection.None,
                ExpandedPaths = state.ExpandedPaths ?? [],
                TreeNodes = state.TreeNodes ?? [],
                Tasks = state.Tasks ?? [],
                PendingTrash = state.PendingTrash ?? [],
                RecentGiReceipts = state.RecentGiReceipts ?? [],
            };

    public static object? GetOptionalCollaborator(Type contract, string key, Func<Type, string, object?> resolver)
        => contract switch
        {
            _ when contract == typeof(IPassengerIde) => resolver(typeof(IPassengerIde), key),
            _ when contract == typeof(IInoWorkbench) => resolver(typeof(IInoWorkbench), key),
            _ when contract == typeof(IOrchestrator) => resolver(typeof(IOrchestrator), key),
            _ when contract == typeof(ISourceControlEntity) => resolver(typeof(ISourceControlEntity), key),
            _ => null,
        };

    public static async Task ApplySelectionContextAsync(
        CodebaseSelection selection, IBrain brain, BrainId brainId, Func<string, bool> hasClass, ILogger? logger)
    {
        if (selection.Kind == CodebaseSelectionKind.None || !hasClass("agent-context")) { return; }
        try
        {
            var entry = new AI.Agents.Context.ContextEntry(CodebaseSessionNeuron.SelectionEntryName, (selection ?? CodebaseSelection.None).Describe(), [], [AI.Agents.Context.ContextTags.UiFocus]);
            await brain.Get<AI.Agents.Context.IAgentContext>(new NeuronId(brainId, "agent-context", "context/ui.state")).Set(entry).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { logger?.LogDebug(ex, "Writing selection into context/ui.state failed."); }
    }

    public static GiTurnReceipt[]? BuildUpdatedReceipts(CodebaseSessionInfo state, double score, string? turnId, DecisionOutcomeResult outcome)
    {
        var receipts = state.RecentGiReceipts ?? [];
        if (receipts.Length == 0) { return null; }
        var idx = !string.IsNullOrWhiteSpace(turnId) ? Array.FindLastIndex(receipts, r => string.Equals(r.TurnId, turnId.Trim(), StringComparison.Ordinal)) : receipts.Length - 1;
        if (idx < 0) { return null; }
        var updated = (GiTurnReceipt[])receipts.Clone();
        var cur = updated[idx];
        updated[idx] = cur with
        {
            OutcomeStatus = score > 0 ? "Positive" : (score < 0 ? "Negative" : "Neutral"),
            TriggeredRecompile = cur.TriggeredRecompile || outcome.TriggeredRecompile,
            AutoCompileVersion = Math.Max(cur.AutoCompileVersion, outcome.AutoCompileVersion),
        };
        return updated;
    }

    public static async Task<bool> WorktreeDeleteAsync(CodebaseSessionPorts ports, string path, ILogger? logger, CancellationToken ct)
    {
        if (ports.Workbench is not { } wb) { return false; }
        try { return (await wb.RunCommand("git", ["rm", "--quiet", "--", path], timeoutSeconds: 30, ct: ct).ConfigureAwait(false)) is { ExitCode: 0 }; }
        catch (Exception ex) when (ex is not OperationCanceledException) { logger?.LogDebug(ex, "git rm of {Path} failed.", path); return false; }
    }

    public static CodebaseSelection BuildSelection(CodebaseSelectionKind parsedKind, string? repo, string? cleanPath, int? line, int? column, string? symbolId, string? symbol, string? detail)
        => parsedKind switch
        {
            CodebaseSelectionKind.Task => new CodebaseSelection(parsedKind, repo, cleanPath ?? detail, Detail: detail ?? cleanPath ?? "task"),
            CodebaseSelectionKind.Symbol => CodebaseSelection.SymbolAt(repo ?? string.Empty, cleanPath ?? string.Empty, symbolId ?? (cleanPath ?? "") + "#" + (symbol ?? ""), symbol ?? symbolId, line),
            CodebaseSelectionKind.None => CodebaseSelection.None,
            _ => new CodebaseSelection(parsedKind, repo, cleanPath, line, column, SymbolId: symbolId, Symbol: symbol, Detail: detail ?? symbolId),
        };

    public static async Task<CodebaseTaskItem[]> ProjectTasksAsync(CodebaseSessionPorts ports, CancellationToken ct)
        => CodebaseSessionProjection.Sorted([.. (await ports.OrchestrationsAsync(ct).ConfigureAwait(false)).Select(CodebaseSessionProjection.ToItem)]);
}
