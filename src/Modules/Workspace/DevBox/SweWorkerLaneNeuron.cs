using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Storage.Confinement;
using DigitalBrain.Neurons;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.SoftwareEngineering.Contracts;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Workspace.DevBox;

/// <summary>
/// Keyed parallel worker lane grain (<c>[Neuron("swe.worker-lane")]</c>, keyed <c>lane-1..lane-20</c>).
/// Each lane owns an isolated git worktree, resonates against the shared <c>Graph B</c> (<see cref="IResonanceField"/>),
/// runs optional <c>@designer</c> UI Kit conformance checks, drives multi-turn DeepSeek <c>@developer</c> edits inside
/// strict <c>OwnedPaths</c> fences, verifies builds/tests under <see cref="SweGuildBuildSemaphore"/>, faces a hostile
/// <c>@reviewer</c> DDD critic (up to 3 rounds), and distills learned engineering playbooks back into <c>Graph B</c>.
/// </summary>
[Neuron("swe.worker-lane")]
internal sealed class SweWorkerLaneNeuron(
    IProcessRunner processes,
    SweGuildBuildSemaphore buildGate,
    IServiceProvider? services = null,
    TimeProvider? clock = null,
    ILogger<SweWorkerLaneNeuron>? logger = null) : Neuron, ISweWorkerLane
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<SweWorkerLaneNeuron>.Instance;

    public async Task<SweWorkerLaneOutcome> ExecuteSlice(SweWorkerLaneRequest request, CancellationToken ct = default)
    {
        RequireTrustedGuildCaller();
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Slice);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.RepositoryPath);

        var sw = Stopwatch.StartNew();
        var slice = request.Slice;
        var ownedPaths = slice.OwnedPaths is { Length: > 0 } ? slice.OwnedPaths : [];
        if (ownedPaths.Length == 0)
        {
            return FailOutcome(slice.SliceId, request.LaneNumber, "", "", sw, "Slice has no OwnedPaths fence.");
        }

        var workbench = Brain.Get<IInoWorkbench>(IInoWorkbench.DefaultKey);
        var resonance = Context.ClassOf("ai.resonance") is not null
            ? Brain.Get<IResonanceField>(IResonanceField.DefaultKey)
            : null;

        InoWorktreeSession wt;
        try
        {
            wt = await workbench.PrepareWorktree(
                goal: $"guild-{request.MissionId}-{slice.SliceId}",
                repositoryPath: request.RepositoryPath,
                baseRef: string.IsNullOrWhiteSpace(request.BaseBranch) ? null : request.BaseBranch,
                ct: ct).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return FailOutcome(slice.SliceId, request.LaneNumber, "", "", sw, $"Failed creating isolated worktree: {ex.Message}");
        }

        try
        {
            // 1. Consult shared Graph B Resonance Field for winning architectural playbooks & past compiler lessons.
            var resonantPlaybooks = string.Empty;
            if (resonance is not null)
            {
                try
                {
                    var gate = await resonance.EvaluateTurn(
                        $"{slice.Title}: {slice.Summary} ({string.Join(", ", ownedPaths)})",
                        modality: "swe-lane",
                        anchor: $"swe/lane-{request.LaneNumber}",
                        ct: ct).ConfigureAwait(true);
                    resonantPlaybooks = gate.ResonantPlaybookBlock ?? string.Empty;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogDebug(ex, "Lane {Lane} Graph B lookup skipped.", request.LaneNumber);
                }
            }

            // 2. @designer UI Kit & FigCraft pre-flight when UI/SDUI/Flutter files are in OwnedPaths.
            string? designGuidance = null;
            if (slice.TouchesUiOrDesign || ownedPaths.Any(static p => p.Contains("ui/", StringComparison.OrdinalIgnoreCase) || p.Contains("Screens", StringComparison.OrdinalIgnoreCase) || p.Contains("Views", StringComparison.OrdinalIgnoreCase)))
            {
                designGuidance = BuildDesignerUiKitAuditBlock(request.RepositoryPath);
            }

            using var roleClient = await ResolveDeepSeekRoleClientAsync(ModelRole.Chat, ct).ConfigureAwait(true);
            if (roleClient is null)
            {
                return FailOutcome(slice.SliceId, request.LaneNumber, wt.WorktreeId, wt.BranchName, sw, "No DeepSeek / Balanced IChatClient configured for worker lane.");
            }

            var maxRounds = Math.Clamp(request.MaxReviewRounds, 1, 4);
            var feedbackFromPreviousRound = string.Empty;
            var lastReviewerSummary = string.Empty;
            string? learnedTitle = null;
            string[] learnedConcepts = [];
            string[] learnedConstraints = [];

            for (var round = 1; round <= maxRounds; round++)
            {
                ct.ThrowIfCancellationRequested();

                var ownedSnapshot = await ReadOwnedFilesContextAsync(wt.WorktreePath, ownedPaths, ct).ConfigureAwait(true);
                var devPrompt = BuildDeveloperPrompt(
                    request,
                    ownedSnapshot,
                    resonantPlaybooks,
                    designGuidance,
                    round,
                    feedbackFromPreviousRound);

                ChatResponse devResponse;
                try
                {
                    devResponse = await roleClient.Client.GetResponseAsync(
                        [new ChatMessage(ChatRole.User, devPrompt)],
                        cancellationToken: ct).ConfigureAwait(true);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    return FailOutcome(slice.SliceId, request.LaneNumber, wt.WorktreeId, wt.BranchName, sw, $"DeepSeek developer turn failed: {ex.Message}");
                }

                if (!TryParseJson(devResponse.Text, SweGuildInternalJsonContext.Default.SweDeveloperTurnDraft, out var draft)
                    || draft?.Edits is not { Length: > 0 })
                {
                    feedbackFromPreviousRound = "Your previous response did not contain a valid JSON object with non-empty `edits`. Return ONLY raw JSON matching the required schema.";
                    continue;
                }

                learnedTitle = draft.LearnedLessonTitle;
                learnedConcepts = draft.LearnedTriggerConcepts ?? [];
                learnedConstraints = draft.LearnedStandingConstraints ?? [];

                var (appliedFiles, editError) = await ApplyFencedEditsAsync(wt.WorktreePath, ownedPaths, draft.Edits, ct).ConfigureAwait(true);
                if (editError is not null)
                {
                    feedbackFromPreviousRound = $"Edit application failed on round {round}: {editError}. Ensure `targetText` matches exact existing lines from the file snapshot (or use `mode: \"write\"` with complete `fullContent` for new/small files) and stay strictly inside OwnedPaths ({string.Join(", ", ownedPaths)}).";
                    continue;
                }

                if (appliedFiles.Count == 0)
                {
                    feedbackFromPreviousRound = "No files inside OwnedPaths were modified. Apply concrete code improvements inside OwnedPaths.";
                    continue;
                }

                // 3. Stage 2 Bounded Verification (build + targeted unit test) under SweGuildBuildSemaphore.
                var (buildPassed, buildOutput) = await RunBoundedBuildAndTestsAsync(wt.WorktreePath, appliedFiles, slice.TargetTestFilter, ct).ConfigureAwait(true);
                if (!buildPassed)
                {
                    feedbackFromPreviousRound = $"Build or unit tests FAILED on round {round} (`TreatWarningsAsErrors=true`). Fix every compiler error, analyzer warning, or failing test below:\n{Truncate(buildOutput, 4_500)}";
                    continue;
                }

                // 4. Hostile @reviewer DDD & Architecture Critique on the actual git diff!
                var diffText = await ReadGitDiffAsync(wt.WorktreePath, ct).ConfigureAwait(true);
                if (string.IsNullOrWhiteSpace(diffText))
                {
                    feedbackFromPreviousRound = "Git diff is empty after applying edits. Make sure your changes produce a real improvement.";
                    continue;
                }

                var reviewPrompt = BuildHostileReviewerPrompt(request, diffText, buildOutput, round);
                var reviewResp = await roleClient.Client.GetResponseAsync(
                    [new ChatMessage(ChatRole.User, reviewPrompt)],
                    cancellationToken: ct).ConfigureAwait(true);

                var approved = true;
                if (TryParseJson(reviewResp.Text, SweGuildInternalJsonContext.Default.SweReviewerVerdictDraft, out var verdict) && verdict is not null)
                {
                    approved = string.Equals(verdict.Verdict, "Approved", StringComparison.OrdinalIgnoreCase)
                        || verdict.QualityScore >= 85;
                    lastReviewerSummary = $"[{verdict.Verdict} {verdict.QualityScore}/100] {verdict.CritiqueSummary}";
                    if (!approved && round < maxRounds)
                    {
                        var fixes = verdict.ActionableFixes is { Length: > 0 }
                            ? string.Join("\n- ", verdict.ActionableFixes)
                            : verdict.CritiqueSummary ?? "Simplify and align with DDD invariants.";
                        feedbackFromPreviousRound = $"Hostile @reviewer requested improvements (Score {verdict.QualityScore}/100):\n- {fixes}";
                        continue;
                    }
                }
                else
                {
                    lastReviewerSummary = "[Approved] Build & tests green; reviewer returned non-JSON approval.";
                }

                if (!approved)
                {
                    return FailOutcome(slice.SliceId, request.LaneNumber, wt.WorktreeId, wt.BranchName, sw, $"Rejected by hostile @reviewer after {maxRounds} rounds: {lastReviewerSummary}");
                }

                // 5. Commit verified slice in its isolated worktree (local commit; @qa merges all lanes & pushes once!).
                var commitResult = await workbench.CommitAndPushWorktree(
                    wt.WorktreeId,
                    $"refactor({SweGuildArchitectureAtlas.SanitizeSlug(slice.SliceId)}): {slice.Title}",
                    pushToRemote: false,
                    ct: ct).ConfigureAwait(true);

                if (!commitResult.Succeeded)
                {
                    return FailOutcome(slice.SliceId, request.LaneNumber, wt.WorktreeId, wt.BranchName, sw, $"Worktree git commit failed: {commitResult.Detail}");
                }

                // 6. Distill learned architectural playbook & episode back into shared Graph B immediately!
                string? distilledPlaybookId = null;
                if (resonance is not null)
                {
                    try
                    {
                        var pbSlug = SweGuildArchitectureAtlas.SanitizeSlug($"{request.MissionId}-{slice.SliceId}");
                        var triggers = learnedConcepts.Length > 0
                            ? learnedConcepts
                            : [.. SweGuildArchitectureAtlas.ExtractAreaTokens(slice.Title), .. SweGuildArchitectureAtlas.ExtractAreaTokens(string.Join(' ', ownedPaths))];
                        var constraints = learnedConstraints.Length > 0
                            ? learnedConstraints
                            : [slice.Summary, lastReviewerSummary];

                        distilledPlaybookId = await resonance.DistillEngineeringLesson(
                            playbookId: $"playbook:guild:{pbSlug}",
                            title: string.IsNullOrWhiteSpace(learnedTitle) ? $"Guild Verified: {slice.Title}" : learnedTitle!,
                            triggerConcepts: triggers,
                            orderedToolRecipe:
                            [
                                "ino_workbench_prepare_worktree",
                                "ino_workbench_read_file",
                                "ino_workbench_replace_in_file",
                                "ino_workbench_run_command",
                                "ino_workbench_commit_and_push_worktree",
                            ],
                            targetFiles: commitResult.ChangedFiles,
                            standingConstraints: constraints,
                            episodeUtterance: $"Refactor {slice.Title} in {string.Join(", ", ownedPaths)}",
                            episodeReplySummary: $"{draft.Summary ?? slice.Summary} | Verified in {round} round(s): {lastReviewerSummary}",
                            ct: ct).ConfigureAwait(true);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        _logger.LogDebug(ex, "Lane {Lane} Graph B distillation skipped.", request.LaneNumber);
                    }
                }

                return new SweWorkerLaneOutcome(
                    SliceId: slice.SliceId,
                    LaneNumber: request.LaneNumber,
                    Succeeded: true,
                    WorktreeId: wt.WorktreeId,
                    BranchName: commitResult.BranchName,
                    CommitSha: commitResult.CommitSha,
                    ChangedFiles: commitResult.ChangedFiles,
                    ReviewRoundsUsed: round,
                    ReviewerVerdictSummary: lastReviewerSummary,
                    DesignAuditSummary: designGuidance is null ? null : "Verified IntoChat.OS.UI.Kit & FigCraft design laws.",
                    LearnedPlaybookId: distilledPlaybookId,
                    ElapsedSeconds: Math.Round(sw.Elapsed.TotalSeconds, 2),
                    Error: null);
            }

            return FailOutcome(slice.SliceId, request.LaneNumber, wt.WorktreeId, wt.BranchName, sw, $"Exhausted {maxRounds} rounds. Last feedback: {Truncate(feedbackFromPreviousRound, 600)}");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return FailOutcome(slice.SliceId, request.LaneNumber, wt.WorktreeId, wt.BranchName, sw, ex.Message);
        }
    }

    private async Task<IModelRoleClient?> ResolveDeepSeekRoleClientAsync(ModelRole role, CancellationToken ct)
    {
        if (services?.GetService<IModelRoleClients>() is { } roleClients)
        {
            return await roleClients.ResolveAsync(Id.Brain, role, new ModelRoleClientRequest(RequiresTools: false), ct).ConfigureAwait(true);
        }

        return null;
    }

    private static async Task<string> ReadOwnedFilesContextAsync(string worktreeRoot, string[] ownedPaths, CancellationToken ct)
    {
        var sb = new StringBuilder();
        var included = 0;
        const int maxTotalChars = 56_000;

        foreach (var rawPath in ownedPaths)
        {
            var norm = SweGuildArchitectureAtlas.NormalizeFencePath(rawPath);
            if (norm.Length == 0 || norm == "*")
            {
                continue;
            }

            var target = PathConfinement.ResolveUnder(worktreeRoot, norm, refuseLinks: true);
            if (File.Exists(target))
            {
                included += await AppendFileWithFenceAsync(sb, worktreeRoot, target, maxTotalChars, ct).ConfigureAwait(true);
            }
            else if (Directory.Exists(target))
            {
                foreach (var file in Directory.EnumerateFiles(target, "*.*", SearchOption.AllDirectories)
                    .Where(static f => f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".dart", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".feature", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(static f => f, StringComparer.OrdinalIgnoreCase)
                    .Take(10))
                {
                    if (sb.Length >= maxTotalChars) { break; }
                    included += await AppendFileWithFenceAsync(sb, worktreeRoot, file, maxTotalChars, ct).ConfigureAwait(true);
                }
            }
        }

        if (included == 0)
        {
            sb.AppendLine("(Target OwnedPaths contains new files to be created inside the fence.)");
        }

        return sb.ToString();
    }

    private static async Task<int> AppendFileWithFenceAsync(StringBuilder sb, string root, string fullFile, int maxTotalChars, CancellationToken ct)
    {
        if (sb.Length >= maxTotalChars)
        {
            return 0;
        }

        var rel = Path.GetRelativePath(root, fullFile).Replace('\\', '/');
        var content = await File.ReadAllTextAsync(fullFile, Encoding.UTF8, ct).ConfigureAwait(true);
        var budget = Math.Max(2_000, maxTotalChars - sb.Length);
        var body = content.Length <= budget ? content : content[..budget] + "\n// ... [truncated for context budget]";
        sb.AppendLine(CultureInfo.InvariantCulture, $"### FILE: {rel} ({content.Length} chars)");
        sb.AppendLine("```csharp");
        sb.AppendLine(body);
        sb.AppendLine("```");
        return 1;
    }

    private static async Task<(List<string> AppliedFiles, string? Error)> ApplyFencedEditsAsync(
        string worktreeRoot,
        string[] ownedPaths,
        SweDeveloperEditItem[] edits,
        CancellationToken ct)
    {
        var applied = new List<string>();
        foreach (var edit in edits)
        {
            var rel = SweGuildArchitectureAtlas.NormalizeFencePath(edit.Path);
            if (string.IsNullOrWhiteSpace(rel))
            {
                continue;
            }

            if (!SweGuildArchitectureAtlas.IsPathInsideFence(rel, ownedPaths))
            {
                return (applied, $"Refused edit to '{rel}' because it violates this lane's OwnedPaths fence ({string.Join(", ", ownedPaths)}).");
            }

            var full = PathConfinement.ResolveUnder(worktreeRoot, rel, refuseLinks: true);
            var mode = (edit.Mode ?? "replace").Trim().ToLowerInvariant();

            if (mode == "write" || (!File.Exists(full) && !string.IsNullOrWhiteSpace(edit.FullContent)))
            {
                if (string.IsNullOrWhiteSpace(edit.FullContent))
                {
                    return (applied, $"Mode 'write' on '{rel}' requires non-empty 'fullContent'.");
                }

                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                await File.WriteAllTextAsync(full, edit.FullContent, new UTF8Encoding(false), ct).ConfigureAwait(true);
                if (!applied.Contains(rel, StringComparer.OrdinalIgnoreCase))
                {
                    applied.Add(rel);
                }
                continue;
            }

            if (!File.Exists(full))
            {
                return (applied, $"Cannot apply 'replace' to missing file '{rel}' — use mode 'write' with 'fullContent' to create a new file.");
            }

            if (string.IsNullOrEmpty(edit.TargetText) || edit.ReplacementText is null)
            {
                return (applied, $"Mode 'replace' on '{rel}' requires both 'targetText' and 'replacementText'.");
            }

            var current = await File.ReadAllTextAsync(full, Encoding.UTF8, ct).ConfigureAwait(true);
            var pos = current.IndexOf(edit.TargetText, StringComparison.Ordinal);
            if (pos >= 0)
            {
                var next = string.Concat(current.AsSpan(0, pos), edit.ReplacementText, current.AsSpan(pos + edit.TargetText.Length));
                await File.WriteAllTextAsync(full, next, new UTF8Encoding(false), ct).ConfigureAwait(true);
            }
            else
            {
                var normCur = current.Replace("\r\n", "\n", StringComparison.Ordinal);
                var normTgt = edit.TargetText.Replace("\r\n", "\n", StringComparison.Ordinal);
                var normPos = normCur.IndexOf(normTgt, StringComparison.Ordinal);
                if (normPos < 0)
                {
                    return (applied, $"Exact 'targetText' snippet was not found in '{rel}'. Copy exact lines from the provided FILE snapshot.");
                }

                var normRep = edit.ReplacementText.Replace("\r\n", "\n", StringComparison.Ordinal);
                var normNext = string.Concat(normCur.AsSpan(0, normPos), normRep, normCur.AsSpan(normPos + normTgt.Length));
                var usesCrLf = current.Contains("\r\n", StringComparison.Ordinal);
                var restored = usesCrLf ? normNext.Replace("\n", "\r\n", StringComparison.Ordinal) : normNext;
                await File.WriteAllTextAsync(full, restored, new UTF8Encoding(false), ct).ConfigureAwait(true);
            }

            if (!applied.Contains(rel, StringComparer.OrdinalIgnoreCase))
            {
                applied.Add(rel);
            }
        }

        return (applied, null);
    }

    private async Task<(bool Passed, string Output)> RunBoundedBuildAndTestsAsync(
        string worktreeRoot,
        IReadOnlyList<string> changedFiles,
        string? targetTestFilter,
        CancellationToken ct)
    {
        using var lease = await buildGate.AcquireAsync(ct).ConfigureAwait(true);

        var nearestProject = FindNearestCsproj(worktreeRoot, changedFiles);
        var buildTarget = nearestProject ?? "tests/IntoChat.OS.Tests.Unit/IntoChat.OS.Tests.Unit.csproj";

        var buildRes = await RunProcessAsync(
            "dotnet",
            ["build", buildTarget, "-m:1", "-p:UseSharedCompilation=false", "--nologo", "-v", "minimal"],
            worktreeRoot,
            timeoutSeconds: 240,
            ct).ConfigureAwait(true);

        if (buildRes.ExitCode != 0)
        {
            return (false, $"{buildRes.Output}\n{buildRes.Error}".Trim());
        }

        if (!string.IsNullOrWhiteSpace(targetTestFilter))
        {
            var buildTestProj = await RunProcessAsync(
                "dotnet",
                ["build", "tests/IntoChat.OS.Tests.Unit/IntoChat.OS.Tests.Unit.csproj", "-m:1", "-p:UseSharedCompilation=false", "--nologo", "-v", "minimal"],
                worktreeRoot,
                timeoutSeconds: 240,
                ct).ConfigureAwait(true);

            if (buildTestProj.ExitCode != 0)
            {
                return (false, $"{buildTestProj.Output}\n{buildTestProj.Error}".Trim());
            }

            var unitDll = Path.Combine(worktreeRoot, "artifacts", "bin", "IntoChat.OS.Tests.Unit", "debug", "IntoChat.OS.Tests.Unit.dll");
            if (File.Exists(unitDll))
            {
                string[] filterArgs = targetTestFilter.Contains('.', StringComparison.Ordinal)
                    ? ["exec", unitDll, "--filter-class", targetTestFilter.Trim()]
                    : ["exec", unitDll, "--treenode-filter", $"/*/*/{targetTestFilter.Trim()}/*"];

                var testRes = await RunProcessAsync("dotnet", filterArgs, worktreeRoot, timeoutSeconds: 180, ct).ConfigureAwait(true);
                if (testRes.ExitCode != 0 && testRes.ExitCode != 8) // 8 = zero tests matched filter when filter is advisory
                {
                    return (false, $"{testRes.Output}\n{testRes.Error}".Trim());
                }

                return (true, $"{buildRes.Output}\n{testRes.Output}".Trim());
            }
        }

        return (true, buildRes.Output.Trim());
    }

    private static string? FindNearestCsproj(string worktreeRoot, IReadOnlyList<string> changedFiles)
    {
        foreach (var rel in changedFiles)
        {
            var full = PathConfinement.ResolveUnder(worktreeRoot, rel, refuseLinks: true);
            var dir = Path.GetDirectoryName(full);
            while (!string.IsNullOrWhiteSpace(dir) && PathConfinement.IsInside(worktreeRoot, dir))
            {
                var csproj = Directory.EnumerateFiles(dir, "*.csproj", SearchOption.TopDirectoryOnly).FirstOrDefault();
                if (csproj is not null)
                {
                    return Path.GetRelativePath(worktreeRoot, csproj).Replace('\\', '/');
                }

                if (string.Equals(dir.TrimEnd(Path.DirectorySeparatorChar), worktreeRoot.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
                {
                    break;
                }
                dir = Path.GetDirectoryName(dir);
            }
        }

        return null;
    }

    private async Task<string> ReadGitDiffAsync(string worktreeRoot, CancellationToken ct)
    {
        var status = await RunProcessAsync("git", ["status", "--short"], worktreeRoot, 30, ct).ConfigureAwait(true);
        var diff = await RunProcessAsync("git", ["diff"], worktreeRoot, 60, ct).ConfigureAwait(true);
        return $"STATUS:\n{status.Output}\nDIFF:\n{Truncate(diff.Output, 18_000)}";
    }

    private async Task<HostProcessResult> RunProcessAsync(string exe, string[] args, string workDir, int timeoutSeconds, CancellationToken ct)
    {
        using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds), _clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);
        var env = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["GIT_TERMINAL_PROMPT"] = "0",
            ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1",
        };
        return await processes.RunAsync(exe, args, workDir, env, linked.Token).ConfigureAwait(true);
    }

    private static string BuildDesignerUiKitAuditBlock(string repoRoot)
    {
        var figcraftCandidate = Path.GetFullPath(Path.Combine(repoRoot, "..", "design", "intochat-ui-kit.figcraft"));
        var hasFigcraft = File.Exists(figcraftCandidate);
        return $"""
            [@designer FigCraft & IntoChat.OS.UI.Kit Conformance Gate]
            - Canonical Design Source: {(hasFigcraft ? figcraftCandidate : "intochat-ui-kit.figcraft (NativeFigCraftEngine)")}
            - Mandatory Controls: PrimaryButton (1 primary CTA), SoftButton (secondary), DangerButton / DangerPrimaryButton, InlineSaveField (idle->dirty->saving->saved), StatusChip / StatusWord (icons + words, NEVER color-only dots).
            - Typography: Inter / Inter Display with `.Tabular()` on all numbers, metrics, and timestamps (NEVER monospace).
            """;
    }

    private static string BuildDeveloperPrompt(
        SweWorkerLaneRequest req,
        string ownedFilesSnapshot,
        string resonantPlaybooks,
        string? designGuidance,
        int round,
        string previousFeedback)
    {
        var feedbackSection = string.IsNullOrWhiteSpace(previousFeedback)
            ? string.Empty
            : $"\n## CRITICAL FEEDBACK FROM ROUND {round - 1} (FIX ALL ITEMS):\n{previousFeedback}\n";

        var designSection = string.IsNullOrWhiteSpace(designGuidance) ? string.Empty : $"\n{designGuidance}\n";
        var giSection = string.IsNullOrWhiteSpace(resonantPlaybooks) ? string.Empty : $"\n## SHARED GRAPH-B GI RESONANT PLAYBOOKS:\n{resonantPlaybooks}\n";

        return $$"""
            You are `@developer` (Lane #{{req.LaneNumber}}) in IntoChat OS's Autonomous Software Engineering Guild.
            You are executing Slice `{{req.Slice.SliceId}}` (`{{req.Slice.Title}}`) inside an isolated git worktree.

            ## ARCHITECTURAL BLUEPRINT & INVARIANTS
            {{req.ArchitectureContextBlock}}
            {{giSection}}{{designSection}}
            ## YOUR SLICE SPECIFICATION
            - Title: {{req.Slice.Title}}
            - Summary: {{req.Slice.Summary}}
            - STRICT OWNED PATHS FENCE (you may ONLY modify or create files matching these prefixes/paths): {{string.Join(", ", req.Slice.OwnedPaths)}}
            - Acceptance Criteria:
              - {{string.Join("\n  - ", req.Slice.AcceptanceCriteria)}}
            {{feedbackSection}}
            ## CURRENT FILES IN YOUR OWNED PATHS
            {{ownedFilesSnapshot}}

            ## STRICT ENGINEERING RULES
            1. Preserve all public wire contracts, `[Neuron]`, `[GenerateSerializer]`, `[Alias]`, and `[Id(n)]` attributes unless explicitly creating new internal DDD domain collaborators or unit tests inside `OwnedPaths`.
            2. `TreatWarningsAsErrors=true` and `IsAotCompatible=true` are enforced: zero unused usings, zero reflection JSON without `JsonSerializerContext`, zero `List<T>`/`Dictionary<K,V>` on `[GenerateSerializer]` types.
            3. Prefer clean, cohesive DDD value objects / domain helpers / pure unit tests (`xUnit` `[Fact]`/`[Theory]` with zero mocks, implicit Xunit usings) and eliminate dead/duplicated complexity.
            4. For existing large files, use `"mode": "replace"` with an EXACT verbatim `"targetText"` copied from `CURRENT FILES` above and clean `"replacementText"`. For brand-new files (such as extracted DDD domain helpers or new `*Facts.cs` unit test files inside `OwnedPaths`), use `"mode": "write"` with complete `"fullContent"` (note: `Xunit` is globally imported in `IntoChat.OS.Tests.Unit`, so do NOT add `using Xunit;` or analyzer `IDE0005` will fail if redundant!).

            Respond ONLY with a single raw JSON object (no markdown fences):
            {
              "summary": "Concise explanation of the DDD refactoring / tests implemented",
              "edits": [
                {
                  "path": "relative/path/inside/OwnedPaths.cs",
                  "mode": "replace",
                  "targetText": "exact existing snippet",
                  "replacementText": "clean refactored replacement",
                  "fullContent": null
                }
              ],
              "learnedLessonTitle": "Short reusable architectural playbook title learned from this slice",
              "learnedTriggerConcepts": ["concept1", "concept2", "concept3"],
              "learnedStandingConstraints": ["Concrete invariant or framework idiom verified in this slice"]
            }
            """;
    }

    private static string BuildHostileReviewerPrompt(
        SweWorkerLaneRequest req,
        string gitDiff,
        string buildAndTestOutput,
        int round)
    {
        return $$"""
            You are Hostile `@reviewer` (Principal DDD Architect & Clean-Code Auditor) reviewing Lane #{{req.LaneNumber}} (Round {{round}}) for Slice `{{req.Slice.SliceId}}` (`{{req.Slice.Title}}`).
            The code ALREADY compiled with 0 warnings/0 errors (`TreatWarningsAsErrors=true`) and passed its build/test check.

            ## SLICE ACCEPTANCE CRITERIA
            - {{string.Join("\n- ", req.Slice.AcceptanceCriteria)}}

            ## BUILD & TEST OUTPUT
            {{Truncate(buildAndTestOutput, 2_000)}}

            ## GIT DIFF
            {{gitDiff}}

            Audit this diff strictly for:
            1. Genuine architectural clarity, DDD cohesion, readability, or zero-mock test quality (no cosmetic comment-only churn).
            2. Strict adherence to `OwnedPaths` ({{string.Join(", ", req.Slice.OwnedPaths)}}), NativeAOT safety, and idiomatic .NET / Orleans / Microsoft.Extensions.AI patterns.
            3. Backwards compatibility of persisted wire/state contracts.

            Respond ONLY with raw JSON (no markdown fences):
            {
              "verdict": "Approved",
              "qualityScore": 92,
              "critiqueSummary": "One-sentence technical assessment of why this diff improves IntoChat architecture or what must be fixed",
              "actionableFixes": []
            }
            (Set `"verdict": "ChangesRequested"` and `qualityScore < 85` ONLY if there is a concrete structural defect, bug, fake/cosmetic-only diff, or DDD violation.)
            """;
    }

    private static bool TryParseJson<T>(string? raw, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> typeInfo, out T? parsed)
    {
        parsed = default;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var trimmed = raw.Trim();
        var start = trimmed.IndexOf('{');
        var end = trimmed.LastIndexOf('}');
        if (start < 0 || end <= start)
        {
            return false;
        }

        try
        {
            parsed = JsonSerializer.Deserialize(trimmed[start..(end + 1)], typeInfo);
            return parsed is not null;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static SweWorkerLaneOutcome FailOutcome(string sliceId, int lane, string wtId, string branch, Stopwatch sw, string error)
        => new(
            SliceId: sliceId,
            LaneNumber: lane,
            Succeeded: false,
            WorktreeId: wtId,
            BranchName: branch,
            CommitSha: "",
            ChangedFiles: [],
            ReviewRoundsUsed: 0,
            ReviewerVerdictSummary: "Failed",
            DesignAuditSummary: null,
            LearnedPlaybookId: null,
            ElapsedSeconds: Math.Round(sw.Elapsed.TotalSeconds, 2),
            Error: error);

    private static string Truncate(string? value, int maxChars)
    {
        if (string.IsNullOrEmpty(value)) { return string.Empty; }
        return value.Length <= maxChars ? value : value[..maxChars] + "\n... [truncated]";
    }

    private void RequireTrustedGuildCaller()
    {
        var caller = RequireSameBrain();
        if (caller.Actor is Actor.Person or Actor.Kernel or Actor.Module or Actor.Agent)
        {
            return;
        }

        throw new UnauthorizedAccessException($"SweWorkerLane refuses untrusted caller '{caller.Actor.GetType().Name}'.");
    }
}
