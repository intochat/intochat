using System.Reflection;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Storage.Confinement;
using DigitalBrain.Confirmation;
using DigitalBrain.Contracts;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using DigitalBrain.Graph;
using IntoChat.OS.Modules.AI.Decisions;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Apps.Session;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Workspace.Session;

[Signal("codebase.gi-receipt-attached")]
internal sealed record CodebaseGiReceiptAttached(string Brain, GiTurnReceipt Receipt) : Signal;

[Signal("codebase.turn-outcome-recorded")]
internal sealed record CodebaseTurnOutcomeRecorded(string Brain, string Domain, string Action, double Score) : Signal;

/// <summary>
/// The one owner of a brain's codebase session (<c>codebase.session</c>): repository and worktree, solution path, the selection,
/// the expanded tree folders, the Roslyn/CodeGraph snapshot references and the read-only projection of <see cref="IWork"/>.
/// Plain aggregate functions project its persisted state into the screen's control props; no task store is duplicated.
/// </summary>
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

    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<CodebaseSessionNeuron>.Instance;

    static CodebaseSessionNeuron() => RuntimeProtocol.Register(CodebaseSessionJsonContext.Default);

    private CodebaseSessionInfo Current
    {
        get
        {
            var normalized = CodebaseSessionMigration.Normalize(base.State);
            return normalized.RecentGiReceipts is null ? normalized with { RecentGiReceipts = [] } : normalized;
        }
    }

    private CodebaseSessionPorts Ports => new(
        _logger,
        GetOptional,
        ApplyEditAsync,
        ConfirmAsync,
        WorktreeFileExistsAsync,
        WorktreeDeleteAsync);

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken);
        await FollowOptionalAsync<IWork, WorkChanged>(IWork.DefaultKey, _logger).ConfigureAwait(true);
        await FollowConfirmationResolvedAsync().ConfigureAwait(true);
    }

    // The confirmations neuron publishes ConfirmationResolved from its own neuron id; follow it for approved trash continuations.
    private async Task FollowConfirmationResolvedAsync()
    {
        if (Context.ClassOf(ConfirmationsNeuron.NeuronType) is null) { return; }
        try
        {
            await Context.Wires.Ensure<ConfirmationResolved>(IConfirmationRequests.Of(Id.Brain)).ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _logger.LogDebug(error, "Following runtime.confirmations for ConfirmationResolved is optional in this host.");
        }
    }

    private async Task FollowOptionalAsync<TNeuron, TSignal>(string key, ILogger logger)
        where TNeuron : class where TSignal : Signal
    {
        try { await Context.Wires.Ensure<TSignal>(new NeuronId(Id.Brain, NeuronTypeOf(typeof(TNeuron)), key)).ConfigureAwait(true); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger.LogDebug(error, "Following {Neuron} ({Key}) for {Signal} is optional in this host.", typeof(TNeuron).Name, key, typeof(TSignal).Name);
        }
    }

    [On]
    public Task OnWorkChanged(WorkChanged? changed, CancellationToken ct = default)
    {
        if (changed is null) { return Task.CompletedTask; }
        return RefreshProjectionAsync("work.changed", ct);
    }

    // ── ICodebaseSession ──────────────────────────────────────────────────────

    public async Task<CodebaseSessionInfo> Open(string repository, string? solutionPath = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repository);
        var ports = Ports;
        var requested = repository.Trim();
        var resolved = ResolveRepository(ports, requested)
            ?? throw new InvalidOperationException(
                $"Repository '{requested}' is not a readable codebase here. Add it to the Roslyn 'Repositories' or 'AllowedRoots' configuration, or use a configured checkout.");

        var state = Current;
        var cleanSolution = NormalizeSolution(solutionPath, resolved);
        var treeFiles = ReadTreeFiles(resolved);
        var expanded = state.ExpandedPaths ?? [];
        _ = CodebaseSessionProjection.TreeFromRepository(resolved, treeFiles, out var visible);
        var roslyn = await ports.RoslynStateAsync(cancellationToken).ConfigureAwait(true);
        var graph = await ports.CodeGraphIndexAsync(resolved, cancellationToken).ConfigureAwait(true);
        var tasks = await ProjectTasksAsync(ports, cancellationToken).ConfigureAwait(true);
        var revision = state.Revision + 1;
        var by = CallerName();
        var next = state with
        {
            Repository = resolved,
            WorktreePath = resolved,
            SolutionPath = cleanSolution,
            Selection = SameRepository(state.Selection, resolved)
                ? state.Selection
                : CodebaseSelection.None,
            ExpandedPaths = expanded,
            TreeNodes = visible,
            RoslynSnapshot = CodebaseSnapshots.RoslynOf(roslyn),
            CodeGraphSnapshot = CodebaseSnapshots.CodeGraphOf(graph),
            Tasks = tasks,
            Revision = revision,
            LastAction = "open",
        };
        await Save(next, [new CodebaseSessionOpened(resolved, cleanSolution, by)]).ConfigureAwait(true);
        await ApplySelectionContextAsync(next.Selection).ConfigureAwait(true);
        return next;
    }

    public new Task<CodebaseSessionInfo> State(CancellationToken cancellationToken = default)
    {
        _ = cancellationToken;
        return Task.FromResult(Current);
    }

    public async Task<CodebaseSelection> Select(
        string kind,
        string? path = null,
        int? line = null,
        int? column = null,
        string? symbolId = null,
        string? symbol = null,
        string? detail = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(kind);
        var parsedKind = ParseKind(kind) ?? throw new ArgumentException($"Unknown selection kind '{kind}'.", nameof(kind));
        var state = Current;
        var ports = Ports;
        var repository = state.Repository;
        var cleanPath = CodebaseSessionProjection.ValidateRelativePath(path);
        if (parsedKind is CodebaseSelectionKind.Task)
        {
            cleanPath = string.IsNullOrWhiteSpace(path) ? null : path.Trim();
        }

        var selection = parsedKind switch
        {
            CodebaseSelectionKind.Task => new CodebaseSelection(parsedKind, repository, cleanPath ?? detail, Detail: detail ?? cleanPath ?? "task"),
            CodebaseSelectionKind.Symbol => CodebaseSelection.SymbolAt(repository ?? string.Empty, cleanPath ?? string.Empty, symbolId ?? (cleanPath ?? "") + "#" + (symbol ?? ""), symbol ?? symbolId, line),
            CodebaseSelectionKind.Diagnostic => new CodebaseSelection(parsedKind, repository, cleanPath, line, column, SymbolId: symbolId, Symbol: symbol, Detail: detail ?? symbolId),
            CodebaseSelectionKind.DiffHunk => new CodebaseSelection(parsedKind, repository, cleanPath, line, column, SymbolId: symbolId, Symbol: symbol, Detail: detail),
            CodebaseSelectionKind.None => CodebaseSelection.None,
            _ => new CodebaseSelection(parsedKind, repository, cleanPath, line, column, SymbolId: symbolId, Symbol: symbol, Detail: detail),
        };

        var selected = await RecordSelectionAsync(selection, CallerName(), "select").ConfigureAwait(true);
        _ = ports;
        _ = cancellationToken;
        return selected;
    }

    public async Task<CodebaseSessionInfo> Expand(string path, bool isExpanded, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var clean = path.Trim().Replace('\\', '/').Trim('/');
        if (clean.StartsWith("folder:", StringComparison.Ordinal)) { clean = clean["folder:".Length..]; }
        if (clean == "repo") { clean = string.Empty; }
        var state = Current;
        var set = new SortedSet<string>(state.ExpandedPaths ?? [], StringComparer.Ordinal);
        if (isExpanded) { set.Add(clean); }
        else { set.Remove(clean); }
        var next = state with { ExpandedPaths = [.. set], Revision = state.Revision + 1, LastAction = "expand" };
        await Save(next, [new CodebaseSelectionChanged(state.Selection ?? CodebaseSelection.None, CallerName())]).ConfigureAwait(true);
        _ = cancellationToken;
        return next;
    }

    public async Task<CodebaseSymbolHit[]> Search(string query, int limit = 25, CancellationToken cancellationToken = default)
    {
        var state = Current;
        if (string.IsNullOrWhiteSpace(query)) { return []; }
        var bounded = Math.Clamp(limit, 1, 100);
        var ports = Ports;
        var hits = new List<CodebaseSymbolHit>();
        if (!string.IsNullOrWhiteSpace(state.Repository))
        {
            if (await ports.CodeGraphSearchAsync(state.Repository, query, bounded, cancellationToken).ConfigureAwait(true) is { } graph)
            {
                foreach (var symbol in graph.Symbols)
                {
                    hits.Add(new CodebaseSymbolHit(symbol.Name, symbol.Kind, symbol.RelativePath, symbol.Line, symbol.Container, symbol.Signature));
                }
            }
        }
        foreach (var symbol in await ports.RoslynSearchAsync(query, bounded, cancellationToken).ConfigureAwait(true))
        {
            if (hits.Count >= bounded) { break; }
            hits.Add(new CodebaseSymbolHit(symbol.Name, symbol.Kind, symbol.RelativePath, symbol.Line, symbol.ProjectName, symbol.DisplayName));
        }
        return [.. hits.Take(bounded)];
    }

    public Task<CodebaseTaskItem[]> RefreshTasks(CancellationToken cancellationToken = default)
        => RefreshProjectionAsync("refresh-tasks", cancellationToken);

    [ReadOnlyCall, Interleaves]
    public Task<CodebaseFileLine[]> ReadLines(int? aroundLine = null, int radius = 20, CancellationToken cancellationToken = default)
    {
        _ = cancellationToken;
        var state = Current;
        var path = state.Selection?.Path ?? (state.TreeNodes ?? []).FirstOrDefault();
        var text = ReadFileText(state, path);
        return Task.FromResult(ExcerptLines(text, aroundLine ?? state.Selection?.Line, radius));
    }

    public async Task<CodebaseTaskItem> CancelTask(string workId, string? reason = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workId);
        var ports = Ports;
        if (ports.Work is not { } work)
        {
            throw new InvalidOperationException("IWork is not available in this host.");
        }
        var snapshot = await work.Cancel(workId.Trim(), reason, cancellationToken).ConfigureAwait(true);
        var item = CodebaseSessionProjection.ToItem(snapshot);
        await RefreshProjectionAsync("cancel-task", cancellationToken).ConfigureAwait(true);
        await TryForwardTaskOutcomeAsync(item, score: -1.0, reason ?? "Task cancelled", cancellationToken).ConfigureAwait(true);
        return item;
    }

    public async Task<CodebaseTaskItem> CompleteTask(string workId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workId);
        var ports = Ports;
        if (ports.Work is not { } work)
        {
            throw new InvalidOperationException("IWork is not available in this host.");
        }
        await work.Complete(workId.Trim(), cancellationToken).ConfigureAwait(true);
        var snapshot = await work.Inspect(workId.Trim(), cancellationToken).ConfigureAwait(true);
        await RefreshProjectionAsync("complete-task", cancellationToken).ConfigureAwait(true);
        var item = snapshot is { } inspected
            ? CodebaseSessionProjection.ToItem(inspected)
            : new CodebaseTaskItem(workId.Trim(), workId.Trim(), "unknown", workId.Trim(), "completed", 0, 0);
        await TryForwardTaskOutcomeAsync(item, score: 1.0, "Task completed", cancellationToken).ConfigureAwait(true);
        return item;
    }

    public async Task<CodebaseSessionInfo> AttachGiReceipt(GiTurnReceipt receipt, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        var state = Current;
        var existing = state.RecentGiReceipts ?? [];
        var merged = existing
            .Where(r => !string.Equals(r.TurnId, receipt.TurnId, StringComparison.Ordinal))
            .Append(receipt)
            .TakeLast(16)
            .ToArray();

        var next = state with
        {
            RecentGiReceipts = merged,
            Revision = state.Revision + 1,
            LastAction = "gi-receipt",
        };
        await Save(next, new CodebaseGiReceiptAttached(Id.Brain.Value, receipt)).ConfigureAwait(true);
        return next;
    }

    public async Task<DecisionOutcomeResult> RecordTurnOutcome(
        string domain,
        string contextText,
        string action,
        double outcomeScore,
        string? turnId = null,
        CancellationToken cancellationToken = default)
    {
        var state = Current;
        var score = Math.Clamp(outcomeScore, -1.0, 1.0);
        var cleanDomain = string.IsNullOrWhiteSpace(domain) ? "intochat/codebase-guardian" : domain.Trim();
        var cleanAction = string.IsNullOrWhiteSpace(action)
            ? (score >= 0 ? "approve-clean-ddd-csharp" : "reject-swallow-catch")
            : action.Trim();
        var cleanContext = string.IsNullOrWhiteSpace(contextText)
            ? (state.Selection?.Describe() ?? state.Repository ?? "codebase-session")
            : contextText.Trim();

        var outcomeResult = new DecisionOutcomeResult(cleanDomain, 0, 0, false, null, 0);
        if (Context.ClassOf("ai.decision-gate") is not null)
        {
            outcomeResult = await Brain.Get<IDecisionGate>(IDecisionGate.DefaultKey)
                .RecordOutcomeWithReceiptAsync(new DecisionOutcome(cleanDomain, cleanContext, cleanAction, score), cancellationToken)
                .ConfigureAwait(true);
        }

        if (Context.ClassOf("ai.resonance") is not null)
        {
            var resonance = Brain.Get<IResonanceField>(IResonanceField.DefaultKey);
            var targetKnot = !string.IsNullOrWhiteSpace(turnId)
                ? $"zettel:turn:{turnId.Trim()}"
                : $"zettel:codebase:{SanitizeFeedbackToken(cleanAction)}";
            if (score >= 0)
            {
                _ = await resonance.Observe(
                    new KnotObservation(
                        PrimaryKnotId: targetKnot,
                        Modality: KnotModality.StablePattern,
                        ContentCasSha256: null,
                        EnvironmentAnchor: $"codebase/{cleanDomain}",
                        TiedKnotIds: [$"domain:{cleanDomain}", $"action:{cleanAction}"],
                        OutcomeScore: (float)Math.Clamp(score, 0.1, 1.3),
                        Summary: $"Codebase feedback +{score:0.0}: {cleanAction} ({cleanDomain})"),
                    cancellationToken).ConfigureAwait(true);
            }
            else
            {
                _ = await resonance.Inhibit(
                    new KnotInhibition(
                        TriggerKnotId: $"ctx:codebase-reject:{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}",
                        RetiredKnotIds: [targetKnot, $"action:{cleanAction}"],
                        Weight: -1.0f,
                        Reason: $"Codebase feedback {score:0.0}: {cleanAction} ({cleanDomain})"),
                    cancellationToken).ConfigureAwait(true);
            }
        }

        var receipts = state.RecentGiReceipts ?? [];
        if (receipts.Length > 0)
        {
            var status = score > 0 ? "Positive" : (score < 0 ? "Negative" : "Neutral");
            var idx = !string.IsNullOrWhiteSpace(turnId)
                ? Array.FindLastIndex(receipts, r => string.Equals(r.TurnId, turnId.Trim(), StringComparison.Ordinal))
                : receipts.Length - 1;
            if (idx >= 0)
            {
                var updatedReceipts = (GiTurnReceipt[])receipts.Clone();
                var cur = updatedReceipts[idx];
                updatedReceipts[idx] = cur with
                {
                    OutcomeStatus = status,
                    TriggeredRecompile = cur.TriggeredRecompile || outcomeResult.TriggeredRecompile,
                    AutoCompileVersion = Math.Max(cur.AutoCompileVersion, outcomeResult.AutoCompileVersion),
                };
                await Save(state with
                {
                    RecentGiReceipts = updatedReceipts,
                    Revision = state.Revision + 1,
                    LastAction = "gi-outcome",
                }, new CodebaseTurnOutcomeRecorded(Id.Brain.Value, cleanDomain, cleanAction, score)).ConfigureAwait(true);
            }
        }

        return outcomeResult;
    }

    public async Task<CodebaseBuildOracleReport> VerifyBuildOracle(
        string? targetProjectOrSolution = null,
        string? turnId = null,
        CancellationToken cancellationToken = default)
    {
        var state = Current;
        var repoRoot = state.WorktreePath ?? state.Repository;
        if (string.IsNullOrWhiteSpace(repoRoot) || !Directory.Exists(repoRoot))
        {
            return new CodebaseBuildOracleReport(
                Succeeded: false,
                ExitCode: -1,
                DiagnosticCodes: [],
                DiffSummary: string.Empty,
                OutputExcerpt: "No open repository in CodebaseSession.",
                RecordedOutcome: null);
        }

        var ports = Ports;
        var diffText = string.Empty;
        if (ports.SourceControl is { } vcs)
        {
            try
            {
                diffText = await vcs.ReadDiffAsync(repoRoot, cancellationToken).ConfigureAwait(true);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogDebug(ex, "ISourceControlEntity diff read skipped during build oracle.");
            }
        }

        var target = !string.IsNullOrWhiteSpace(targetProjectOrSolution)
            ? targetProjectOrSolution.Trim()
            : (!string.IsNullOrWhiteSpace(state.SolutionPath) ? state.SolutionPath! : ".");
        string[] buildArgs = ["build", target, "-c", "Release", "-p:UseSharedCompilation=false", "--nologo", "-v", "minimal"];

        int exitCode;
        string combinedOutput;

        if (ports.Workbench is { } workbench)
        {
            var res = await workbench.RunCommand("dotnet", buildArgs, timeoutSeconds: 95, ct: cancellationToken).ConfigureAwait(true);
            exitCode = res.ExitCode;
            combinedOutput = string.Concat(res.Stdout, "\n", res.Stderr).Trim();
        }
        else
        {
            (exitCode, combinedOutput) = await RunLocalBuildProcessAsync(repoRoot, buildArgs, cancellationToken).ConfigureAwait(true);
        }

        var diagCodes = ExtractCompilerDiagnosticCodes(combinedOutput);
        var succeeded = exitCode == 0;
        var diffSummary = string.IsNullOrWhiteSpace(diffText)
            ? (state.Selection?.Describe() ?? target)
            : (diffText.Length <= 800 ? diffText : diffText[..800]);
        var excerpt = combinedOutput.Length <= 1200 ? combinedOutput : combinedOutput[..1200];

        var action = ClassifyOracleAction(succeeded, diagCodes);
        var contextPayload = succeeded
            ? $"Verified clean build ({target}): {diffSummary}"
            : $"Compiler oracle failed ({string.Join(",", diagCodes)}): {diffSummary}";

        var outcome = await RecordTurnOutcome(
            domain: "intochat/codebase-guardian",
            contextText: contextPayload,
            action: action,
            outcomeScore: succeeded ? 1.0 : -1.0,
            turnId: turnId,
            cancellationToken: cancellationToken).ConfigureAwait(true);

        if (!succeeded && diagCodes.Length > 0 && Context.ClassOf("ai.resonance") is not null)
        {
            var resonance = Brain.Get<IResonanceField>(IResonanceField.DefaultKey);
            var retired = diagCodes.Select(static c => $"diag:{c.ToLowerInvariant()}").ToList();
            if (!string.IsNullOrWhiteSpace(state.Selection?.Path))
            {
                retired.Add($"ref:{state.Selection.Path.Replace('\\', '/')}");
            }

            _ = await resonance.Inhibit(
                new KnotInhibition(
                    TriggerKnotId: $"ctx:build-fail:{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}",
                    RetiredKnotIds: [.. retired],
                    Weight: -1.0f,
                    Reason: $"Build oracle failed with [{string.Join(", ", diagCodes)}] on {target}."),
                cancellationToken).ConfigureAwait(true);
        }

        return new CodebaseBuildOracleReport(
            Succeeded: succeeded,
            ExitCode: exitCode,
            DiagnosticCodes: diagCodes,
            DiffSummary: diffSummary,
            OutputExcerpt: excerpt,
            RecordedOutcome: outcome);
    }

    [ReadOnlyCall, Interleaves]
    public async Task<CodebaseAtlasSnapshot> BuildAtlas(
        string? focusPath = null,
        CancellationToken cancellationToken = default)
    {
        var state = Current;
        var repoRoot = state.Repository ?? ResolveDefaultWorkspaceRoot(configuration);
        if (string.IsNullOrWhiteSpace(repoRoot) || !Directory.Exists(repoRoot))
        {
            return new CodebaseAtlasSnapshot();
        }

        return await CodebaseAtlasBuilder.BuildAsync(
            repositoryRoot: repoRoot,
            solutionPath: state.SolutionPath,
            focusPath: focusPath,
            tasks: state.Tasks ?? [],
            receipts: state.RecentGiReceipts ?? [],
            codeGraph: Ports.CodeGraph,
            ct: cancellationToken,
            logger: _logger).ConfigureAwait(true);
    }

    private static string? ResolveDefaultWorkspaceRoot(IConfiguration? cfg)
    {
        var configured = cfg?["IntoChatOS:Repositories:os"];
        if (!string.IsNullOrWhiteSpace(configured) && Directory.Exists(configured))
        {
            return Path.GetFullPath(configured);
        }

        var current = Directory.GetCurrentDirectory();
        for (var dir = new DirectoryInfo(current); dir is not null; dir = dir.Parent)
        {
            var gitPath = Path.Combine(dir.FullName, ".git");
            if (Directory.Exists(gitPath) || File.Exists(gitPath))
            {
                return dir.FullName;
            }
        }

        return Directory.Exists(current) ? current : null;
    }

    private static async Task<(int ExitCode, string Output)> RunLocalBuildProcessAsync(
        string workingDirectory,
        string[] args,
        CancellationToken ct)
    {
        var psi = new System.Diagnostics.ProcessStartInfo("dotnet")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        psi.Environment["CodeGraphRefresh"] = "false";
        foreach (var arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        using var proc = System.Diagnostics.Process.Start(psi);
        if (proc is null)
        {
            return (-1, "Failed to start dotnet build process.");
        }

        var stdoutTask = proc.StandardOutput.ReadToEndAsync(ct);
        var stderrTask = proc.StandardError.ReadToEndAsync(ct);
        await proc.WaitForExitAsync(ct).ConfigureAwait(true);
        var stdout = await stdoutTask.ConfigureAwait(true);
        var stderr = await stderrTask.ConfigureAwait(true);
        return (proc.ExitCode, string.Concat(stdout, "\n", stderr).Trim());
    }

    private static string[] ExtractCompilerDiagnosticCodes(string buildOutput)
    {
        if (string.IsNullOrWhiteSpace(buildOutput))
        {
            return [];
        }

        var codes = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (System.Text.RegularExpressions.Match m in CompilerDiagnosticRegex().Matches(buildOutput))
        {
            codes.Add(m.Groups[1].Value.ToUpperInvariant());
        }

        return [.. codes];
    }

    private static string ClassifyOracleAction(bool succeeded, string[] diagCodes)
    {
        if (succeeded)
        {
            return "approve-clean-ddd-csharp";
        }

        if (diagCodes.Any(static c => c is "DB0050" or "DB0053" || c.StartsWith("ORLEANS", StringComparison.OrdinalIgnoreCase)))
        {
            return "reject-db0050-or-grain-hazard";
        }

        if (diagCodes.Any(static c => c is "IL2026" or "IL3050" or "IL2070" or "IL2075"))
        {
            return "reject-aot-reflection-hazard";
        }

        return "reject-swallow-catch";
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"\b(?:error|warning)\s+((?:CS|DB|IL|CA|SYSLIB|ORLEANS)\d{4})\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant)]
    private static partial System.Text.RegularExpressions.Regex CompilerDiagnosticRegex();

    private async Task TryForwardTaskOutcomeAsync(CodebaseTaskItem item, double score, string detail, CancellationToken ct)
    {
        if (Context.ClassOf("ai.decision-gate") is null && Context.ClassOf("ai.resonance") is null)
        {
            return;
        }

        try
        {
            _ = await RecordTurnOutcome(
                domain: "intochat/codebase-guardian",
                contextText: $"{item.Title} ({detail})",
                action: score >= 0 ? "approve-clean-ddd-csharp" : "reject-swallow-catch",
                outcomeScore: score,
                turnId: null,
                cancellationToken: ct).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "Optional closed-loop task outcome forwarding skipped for {WorkId}.", item.WorkId);
        }
    }

    private static string SanitizeFeedbackToken(string raw)
    {
        var chars = raw.ToLowerInvariant().Select(static c => char.IsAsciiLetterOrDigit(c) ? c : '-').ToArray();
        var clean = string.Join('-', new string(chars).Split('-', StringSplitOptions.RemoveEmptyEntries));
        return clean.Length == 0 ? "feedback" : (clean.Length <= 32 ? clean : clean[..32].TrimEnd('-'));
    }

    public async Task<CodebaseTrashResult> RequestTrash(string? path = null, CancellationToken cancellationToken = default)
    {
        var state = Current;
        var raw = string.IsNullOrWhiteSpace(path) ? state.Selection?.Path : path;
        var clean = CodebaseSessionProjection.ValidateRelativePath(raw);
        if (clean is null || state.Repository is null)
        {
            return new CodebaseTrashResult(raw, null, false, false, "invalid", "A repository and a relative path are required to trash a file.");
        }

        string full;
        try
        {
            full = PathConfinement.ResolveUnder(state.Repository, clean, refuseLinks: true);
        }
        catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return new CodebaseTrashResult(clean, null, false, false, "invalid", $"The path is outside the session's repository: {error.Message}");
        }

        var ports = Ports;
        if (!File.Exists(full))
        {
            return new CodebaseTrashResult(clean, null, false, false, "missing", $"'{clean}' does not exist in {state.Repository}.");
        }

        // One trash question per path at a time: a second request while the person has not answered returns the same plan.
        if (state.PendingTrash.FirstOrDefault(pending => string.Equals(pending.Path, clean, StringComparison.Ordinal)) is { } waiting)
        {
            return new CodebaseTrashResult(clean, waiting.PlanId, false, false, "pending", $"Awaiting the person's confirmation to trash '{clean}'.");
        }

        var plan = new ConfirmationPlan(
            Id: "trash-" + Guid.NewGuid().ToString("N"),
            Action: ConfirmationAction.Delete,
            Destructive: true,
            Title: "Trash file?",
            Body: $"Remove '{clean}' from the working tree. This cannot be undone from the codebase session.",
            ApproveLabel: "Trash",
            DenyLabel: "Keep",
            TargetLabel: clean)
        {
            RequiresPerson = true,
            Kind = "codebase.trash",
            Subject = clean,
        };

        var (approved, pending) = await ports.ConfirmAsync(plan, cancellationToken).ConfigureAwait(true);
        if (pending)
        {
            // Staged so the person's later approval (ConfirmationResolved) completes the trash and a repeat request reuses the plan.
            await Store(state with { PendingTrash = [.. state.PendingTrash, new CodebasePendingTrash(plan.Id, clean)] }).ConfigureAwait(true);
            return new CodebaseTrashResult(clean, plan.Id, false, false, "pending", $"Awaiting the person's confirmation to trash '{clean}'.");
        }
        if (!approved)
        {
            return new CodebaseTrashResult(clean, plan.Id, false, false, "denied", $"The person did not approve trashing '{clean}'.");
        }

        return await CompleteTrashAsync(state, clean, full, plan.Id, CallerName(), cancellationToken).ConfigureAwait(true);
    }

    // The person answered a plan this session raised: an approved trash removes the file now, any other answer keeps it.
    [On]
    public async Task OnConfirmationResolved(ConfirmationResolved? resolved, CancellationToken ct = default)
    {
        if (resolved is null) { return; }
        var state = Current;
        if (state.PendingTrash.FirstOrDefault(pending => string.Equals(pending.PlanId, resolved.PlanId, StringComparison.Ordinal)) is not { } pending)
        {
            return;
        }

        var remaining = state.PendingTrash.Where(entry => !string.Equals(entry.PlanId, resolved.PlanId, StringComparison.Ordinal)).ToArray();
        if (resolved.Outcome != ConfirmationOutcome.Approved || state.Repository is null)
        {
            await Store(state with { PendingTrash = remaining }).ConfigureAwait(true);
            return;
        }

        string full;
        try
        {
            full = PathConfinement.ResolveUnder(state.Repository, pending.Path, refuseLinks: true);
        }
        catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException)
        {
            _logger.LogDebug(error, "The approved trash path {Path} is no longer valid in this session.", pending.Path);
            await Store(state with { PendingTrash = remaining }).ConfigureAwait(true);
            return;
        }

        if (!File.Exists(full))
        {
            await Store(state with { PendingTrash = remaining }).ConfigureAwait(true);
            return;
        }

        await CompleteTrashAsync(state with { PendingTrash = remaining }, pending.Path, full, pending.PlanId,
            resolved.Approver?.Id ?? CallerName(), ct).ConfigureAwait(true);
    }

    // Removes an approved trash target, refreshes the projection and drops the pending intent with one journal entry.
    private async Task<CodebaseTrashResult> CompleteTrashAsync(CodebaseSessionInfo state, string clean, string full, string planId, string by, CancellationToken ct)
    {
        var ports = Ports;
        var removed = await ports.DeleteFileAsync(clean, ct).ConfigureAwait(true);
        if (!removed)
        {
            try
            {
                File.Delete(full);
                removed = true;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                return new CodebaseTrashResult(clean, planId, true, false, "failed", $"Could not remove '{clean}': {error.Message}");
            }
        }

        var treeFiles = ReadTreeFiles(state.Repository!);
        var next = state with
        {
            TreeNodes = treeFiles,
            Selection = state.Selection is { Path: { } selected } && string.Equals(selected, clean, StringComparison.Ordinal)
                ? CodebaseSelection.None
                : (state.Selection ?? CodebaseSelection.None),
            Revision = state.Revision + 1,
            LastAction = "trash",
            PendingTrash = [.. state.PendingTrash.Where(entry => !string.Equals(entry.PlanId, planId, StringComparison.Ordinal))],
        };
        await Save(next, [new CodebaseSelectionChanged(next.Selection ?? CodebaseSelection.None, by)]).ConfigureAwait(true);
        return new CodebaseTrashResult(clean, planId, true, removed, removed ? "removed" : "not-removed",
            removed ? $"Trashed '{clean}' after the person approved." : $"The person approved but '{clean}' was not removed.");
    }

    // ── Internal helpers ──────────────────────────────────────────────────────

    private async Task<CodebaseSelection> RecordSelectionAsync(CodebaseSelection selection, string by, string action)
    {
        var state = Current;
        var next = state with
        {
            Selection = selection,
            Revision = state.Revision + 1,
            LastAction = action,
        };
        await Save(next, [new CodebaseSelectionChanged(selection, by)]).ConfigureAwait(true);
        await ApplySelectionContextAsync(selection).ConfigureAwait(true);
        return selection;
    }

    private async Task ApplySelectionContextAsync(CodebaseSelection selection)
    {
        if (selection.Kind == CodebaseSelectionKind.None) { return; }
        if (Context.ClassOf("agent-context") is null) { return; }
        try
        {
            var contextId = new NeuronId(Id.Brain, "agent-context", "context/ui.state");
            var entry = new IntoChat.OS.Modules.AI.Agents.Context.ContextEntry(
                CodebaseSessionNeuron.SelectionEntryName,
                DescribeSelection(selection),
                [],
                [IntoChat.OS.Modules.AI.Agents.Context.ContextTags.UiFocus]);
            await Brain.Get<Modules.AI.Agents.Context.IAgentContext>(contextId).Set(entry).ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _logger.LogDebug(error, "Writing the codebase selection into context/ui.state failed.");
        }
    }

    internal static string DescribeSelection(CodebaseSelection selection)
        => (selection ?? CodebaseSelection.None).Describe();

    private async Task<CodebaseTaskItem[]> RefreshProjectionAsync(string action, CancellationToken ct)
    {
        var state = Current;
        var ports = Ports;
        var tasks = await ProjectTasksAsync(ports, ct).ConfigureAwait(true);
        var next = state with { Tasks = tasks, Revision = state.Revision + 1, LastAction = action };
        var changed = new CodebaseTasksChanged(
            "*",
            "projection",
            tasks.Count(static t => t.IsActive),
            tasks.Count(static t => t.IsBlocked),
            tasks.Count(static t => t.IsTerminal),
            CallerName());
        await Save(next, [changed]).ConfigureAwait(true);
        return tasks;
    }

    private static async Task<CodebaseTaskItem[]> ProjectTasksAsync(CodebaseSessionPorts ports, CancellationToken ct)
    {
        var snapshots = await ports.WorkListAsync(ct).ConfigureAwait(true);
        return CodebaseSessionProjection.Sorted([.. snapshots.Select(CodebaseSessionProjection.ToItem)]);
    }

    private string? ResolveRepository(CodebaseSessionPorts ports, string requested)
    {
        if (Directory.Exists(requested))
        {
            return Path.GetFullPath(requested);
        }

        var configured = configuration?["IntoChatOS:Repositories:os"]
            ?? Environment.GetEnvironmentVariable("IntoChatOS__Repositories__os");
        if (!string.IsNullOrWhiteSpace(configured) && Directory.Exists(configured)
            && string.Equals(Path.GetFileName(configured.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)), requested, StringComparison.OrdinalIgnoreCase))
        {
            return Path.GetFullPath(configured);
        }

        if (ports.Workbench is { } workbench)
        {
            try
            {
                var worktrees = workbench.ListWorktrees().GetAwaiter().GetResult();
                var match = worktrees.FirstOrDefault(w => string.Equals(w.RepositoryPath, requested, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(w.WorktreePath, requested, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(w.WorktreeId, requested, StringComparison.OrdinalIgnoreCase));
                if (match is not null)
                {
                    return Directory.Exists(match.WorktreePath) ? Path.GetFullPath(match.WorktreePath) : match.RepositoryPath;
                }
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                _logger.LogDebug(error, "Listing worktrees for a repository alias failed.");
            }
        }

        return null;
    }

    private static string? NormalizeSolution(string? solutionPath, string repository)
    {
        if (string.IsNullOrWhiteSpace(solutionPath)) { return null; }
        var clean = solutionPath.Trim();
        var candidate = Path.IsPathRooted(clean) ? clean : Path.Combine(repository, clean);
        return CodebaseSessionProjection.IsWithin(repository, candidate) ? clean.Replace('\\', '/') : null;
    }

    private static bool SameRepository(CodebaseSelection? selection, string repository)
        => selection is not null && string.Equals(selection.Repository, repository, StringComparison.Ordinal);

    private static CodebaseSelectionKind? ParseKind(string kind)
        => kind.Trim().ToLowerInvariant() switch
        {
            "none" => CodebaseSelectionKind.None,
            "file" => CodebaseSelectionKind.File,
            "symbol" => CodebaseSelectionKind.Symbol,
            "diagnostic" or "diag" => CodebaseSelectionKind.Diagnostic,
            "diff" or "diff-hunk" or "diffhunk" or "hunk" => CodebaseSelectionKind.DiffHunk,
            "task" or "work" => CodebaseSelectionKind.Task,
            _ => null,
        };

    private string[] ReadTreeFiles(string repository)
    {
        try
        {
            var count = 0;
            var files = new List<string>();
            foreach (var file in Directory.EnumerateFiles(repository, "*", SearchOption.AllDirectories))
            {
                if (count >= CodebaseSessionProjection.MaxTreeNodes) { break; }
                var relative = Path.GetRelativePath(repository, file).Replace('\\', '/');
                if (relative.StartsWith(".git/", StringComparison.OrdinalIgnoreCase)) { continue; }
                files.Add(relative);
                count++;
            }
            return [.. files];
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _logger.LogDebug(error, "Reading the tree of {Repository} failed.", repository);
            return [];
        }
    }

    private string? ReadFileText(CodebaseSessionInfo state, string? path)
    {
        var clean = CodebaseSessionProjection.ValidateRelativePath(path);
        if (clean is null || state.Repository is null) { return null; }
        return Ports.ReadWorktreeFile(state.Repository, clean);
    }

    private static CodebaseFileLine[] ExcerptLines(string? text, int? aroundLine, int radius)
    {
        if (string.IsNullOrEmpty(text)) { return []; }
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var bounded = Math.Clamp(radius, 1, 200);
        var start = aroundLine is { } line && line > 0 ? Math.Max(1, line - bounded) : 1;
        var end = aroundLine is { } around && around > 0 ? Math.Min(lines.Length, around + bounded) : Math.Min(lines.Length, bounded * 2);
        var list = new List<CodebaseFileLine>();
        for (var i = start; i <= end; i++)
        {
            list.Add(new CodebaseFileLine(i, lines[i - 1]));
        }
        return [.. list];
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
                Actor.Agent => "agent",
                Actor.App => "app",
                Actor.Module => "module",
                Actor.Scheduler => "scheduler",
                Actor.Kernel => "kernel",
                Actor.Person person => string.IsNullOrWhiteSpace(person.Principal) ? "person" : person.Principal,
                _ => "unknown",
            };
        }
        catch (InvalidOperationException)
        {
            return "unknown";
        }
    }

    private object? GetOptional(Type contract, string key)
    {
        try
        {
            var neuronType = NeuronTypeOf(contract);
            if (Context.ClassOf(neuronType) is null) { return null; }
            var method = typeof(Neuron).GetMethod("Get", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic, [typeof(NeuronId)]);
            return method?.MakeGenericMethod(contract).Invoke(this, [new NeuronId(Id.Brain, neuronType, key)]);
        }
        catch (Exception error) when (error is TargetInvocationException or InvalidOperationException or ArgumentException)
        {
            _logger.LogDebug(error, "Optional codebase session collaborator {Contract} ({Key}) is unavailable.", contract.Name, key);
            return null;
        }
    }

    private async Task<DevBoxRoslynEditResult?> ApplyEditAsync(DevBoxRoslynEdit[] edits, string worktreeId, CancellationToken ct)
    {
        if (Ports.Roslyn is { } roslyn)
        {
            return await roslyn.ApplyEdits(edits, ct).ConfigureAwait(true);
        }
        if (Ports.Workbench is { } workbench)
        {
            return await workbench.RoslynApplyEdits(edits, worktreeId, ct).ConfigureAwait(true);
        }
        return null;
    }

    private async Task<ConfirmationAnswer> ConfirmAsync(ConfirmationPlan plan, CancellationToken ct)
    {
        // Raise the plan without blocking: a destructive trash returns as pending with its plan id, and the person answers it
        // through the confirmation inbox. A blocking IConfirmations wait (AwaitedConfirmations) would hold the tool call until
        // the person answers or the request is cancelled, which is never what a tool call should do.
        if (Context.ClassOf("runtime.confirmations") is not null)
        {
            try
            {
                var requests = Brain.Get<IConfirmationRequests>(IConfirmationRequests.Of(Id.Brain));
                var result = await requests.Request(plan).WaitAsync(ct).ConfigureAwait(true);
                if (result is { Outcome: ConfirmationOutcome.Approved }) { return ConfirmationAnswer.ApprovedAnswer; }
                if (result is not null) { return ConfirmationAnswer.Denied; }
                // Pending: the plan is raised and waits for the person; nothing is deleted without an approved answer.
                return ConfirmationAnswer.Awaiting;
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                _logger.LogDebug(error, "Requesting a person confirmation for {Plan} failed.", plan.Id);
                return ConfirmationAnswer.Denied;
            }
        }

        // Hosts without the confirmations neuron (a plain unit-test host) fall back to the composed gate, if any.
        if (services?.GetService<IConfirmations>() is { } confirmations)
        {
            var result = await confirmations.Confirm(plan, ct).ConfigureAwait(true);
            return result.Outcome == ConfirmationOutcome.Approved ? ConfirmationAnswer.ApprovedAnswer : ConfirmationAnswer.Denied;
        }
        return ConfirmationAnswer.Denied;
    }

    private async Task<bool> WorktreeFileExistsAsync(string path, CancellationToken ct)
        => await Task.FromResult(File.Exists(path)).WaitAsync(ct).ConfigureAwait(true);

    private async Task<bool> WorktreeDeleteAsync(string path, CancellationToken ct)
    {
        _ = ct;
        if (Ports.Workbench is { } workbench)
        {
            try
            {
                var result = await workbench.RunCommand("git", ["rm", "--quiet", "--", path], timeoutSeconds: 30, ct: ct).ConfigureAwait(true);
                return result is { ExitCode: 0 };
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                _logger.LogDebug(error, "git rm of {Path} failed; trying a direct file deletion.", path);
            }
        }
        return false;
    }

    private static string NeuronTypeOf(Type contract)
        => DefaultNeuronTypeAttribute.Of(contract) ?? contract.Name;
}
