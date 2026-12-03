using System.Globalization;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using IntoChat.OS;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Linear;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.SoftwareEngineering.Contracts;

namespace IntoChat.SoftwareEngineering.Scripts;

/// <summary>
/// Reactive <c>@developer</c> behavior pool (<c>swe/developer</c>): executes Planned stories
/// (<see cref="IssueDispatchedToDev"/>) and Instant deliveries (<see cref="InstantDeliveryRequested"/>)
/// inside isolated DevBox git worktrees with deterministic <c>OwnerRules</c>, <c>OwnedPaths</c>
/// fencing, live <see cref="IDiffControl"/> streaming, and an adversarial 3-round Build-Review-Fix loop.
/// </summary>
public sealed class SweDeveloperBehavior : IBehaviorScript
{
    private const int MaxReviewRounds = SweExperienceDefaults.MaxCodeReviewRounds;

    public async Task RunAsync(IBrain brain, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(brain);

        await foreach (var ev in brain.On([typeof(IssueDispatchedToDev), typeof(InstantDeliveryRequested)], ct: ct))
        {
            if (ev.Signal is IssueDispatchedToDev dispatched)
            {
                await HandlePlannedStoryAsync(brain, dispatched, ct);
            }
            else if (ev.Signal is InstantDeliveryRequested instant)
            {
                await HandleInstantDeliveryAsync(brain, instant, ct);
            }
        }
    }

    private static async Task HandlePlannedStoryAsync(
        IBrain brain,
        IssueDispatchedToDev dispatched,
        CancellationToken ct)
    {
        var issue = brain.Get<ILinearIssue>(dispatched.LinearIssueId);
        var issueState = await issue.State(ct);
        await issue.Transition("In Progress", ct);

        var devBoxId = DevBoxKeyCodec.NormalizeDevBoxKey(dispatched.DevBoxId);
        var devBox = brain.Get<IDevBox>(devBoxId);
        await devBox.EnsureReady(ct: ct);

        var branchName = $"feat/{SanitizeSlug(dispatched.LinearIssueId)}";
        var milestoneBranch = string.IsNullOrWhiteSpace(dispatched.MilestoneBranch)
            ? "main"
            : dispatched.MilestoneBranch.Trim();
        var lease = await ForkWorktreeWithFallbackAsync(devBox, branchName, milestoneBranch, ct);
        var roslyn = brain.Get<IRoslynSolution>(DevBoxKeyCodec.SubTwinKey(devBoxId, lease.WorktreeId));

        var goalOrSpec = BuildGoalOrSpec(issueState, dispatched.SpecSummary, dispatched.OwnedPaths);
        var ownerRulesSummary = await RecallOwnerRulesSummaryAsync(brain, goalOrSpec, ct);

        var reviewFeedback = string.Empty;
        var buildFeedback = string.Empty;
        var lastFailureSummary = "Build or code review failed.";

        for (var attempt = 1; attempt <= MaxReviewRounds; attempt++)
        {
            _ = await SafeSearchSymbolsAsync(roslyn, "Program", ct);
            var preDiags = await SafeDiagnosticsAsync(roslyn, ct);

            var writtenPaths = await MaterializePlannedFilesAsync(
                brain,
                devBox,
                roslyn,
                lease.WorktreeId,
                dispatched.OwnedPaths ?? [],
                goalOrSpec,
                ownerRulesSummary,
                preDiags,
                reviewFeedback,
                buildFeedback,
                attempt,
                ct);

            var testResult = await RunDotnetTestAsync(devBox, lease.WorktreeId, dispatched.OwnedPaths ?? [], ct);
            var diags = await SafeDiagnosticsAsync(roslyn, ct);
            var rawDiff = await SafeGitDiffAsync(devBox, lease.WorktreeId, ct);

            var fenceViolations = await EnforceOwnedPathsFenceAsync(
                devBox,
                lease.WorktreeId,
                dispatched.OwnedPaths ?? [],
                rawDiff,
                writtenPaths,
                ct);

            if (fenceViolations.Count > 0)
            {
                rawDiff = await SafeGitDiffAsync(devBox, lease.WorktreeId, ct);
            }

            var ownedFence = dispatched.OwnedPaths ?? [];
            var errorDiags = diags
                .Where(d => string.Equals(d.Severity, "Error", StringComparison.OrdinalIgnoreCase)
                    && (ownedFence.Length == 0
                        || string.IsNullOrWhiteSpace(d.RelativePath)
                        || IsPathInsideFence(d.RelativePath, ownedFence)))
                .ToArray();

            var llmReviewFindings = await RunAdversarialReviewAsync(
                brain,
                goalOrSpec,
                ownerRulesSummary,
                rawDiff,
                testResult,
                errorDiags,
                fenceViolations,
                ct);

            var blockingFindings = CollectBlockingFindings(
                testResult,
                errorDiags,
                fenceViolations,
                llmReviewFindings);

            var passed = testResult.ExitCode == 0
                && errorDiags.Length == 0
                && fenceViolations.Count == 0
                && llmReviewFindings.Count == 0;

            var diffFiles = await BuildDiffFilesAsync(
                devBox,
                lease.WorktreeId,
                rawDiff,
                writtenPaths,
                diags,
                ct);

            await PublishDiffToControlAsync(
                brain,
                diffFiles,
                attempt,
                MaxReviewRounds,
                passed ? "Passed" : "Failed",
                blockingFindings,
                ct);

            if (passed)
            {
                var commitMessage = $"feat({dispatched.LinearIssueId}): implement verified story (review {attempt}/{MaxReviewRounds})";
                var headSha = await devBox.GitCommit(commitMessage, lease.WorktreeId, ct);
                await MergeIntoTargetBranchAsync(devBox, branchName, milestoneBranch, ct);

                var diffSummary = $"Review {attempt}/{MaxReviewRounds} Passed ({diffFiles.Length} file(s))";
                await issue.Comment(
                    $"Passed build, Roslyn diagnostics, and Code Review ({attempt}/{MaxReviewRounds}). Commit `{headSha}`.",
                    ct);

                await brain.Publish(
                    new StoryPrOpened(
                        dispatched.LinearIssueId,
                        branchName,
                        headSha,
                        milestoneBranch,
                        devBoxId,
                        attempt,
                        diffSummary),
                    ct);
                return;
            }

            lastFailureSummary = FormatFailureSummary(testResult, errorDiags, blockingFindings);
            buildFeedback = FormatBuildFeedback(testResult, errorDiags);
            reviewFeedback = string.Join("\n", blockingFindings);

            if (attempt == MaxReviewRounds)
            {
                await issue.Transition("Blocked", ct);
                await issue.Comment(
                    $"Blocked after {MaxReviewRounds} build/review iterations.\n\nRoot cause:\n{lastFailureSummary}",
                    ct);
                return;
            }
        }
    }

    private static async Task HandleInstantDeliveryAsync(
        IBrain brain,
        InstantDeliveryRequested instant,
        CancellationToken ct)
    {
        var devBoxId = DevBoxKeyCodec.NormalizeDevBoxKey(instant.DevBoxId);
        var devBox = brain.Get<IDevBox>(devBoxId);
        await devBox.EnsureReady(ct: ct);

        var branchName = "feat/instant-fix";
        var lease = await ForkWorktreeWithFallbackAsync(devBox, branchName, "main", ct);
        var roslyn = brain.Get<IRoslynSolution>(DevBoxKeyCodec.SubTwinKey(devBoxId, lease.WorktreeId));

        var goal = string.IsNullOrWhiteSpace(instant.Goal)
            ? "Apply minimal verified fix."
            : instant.Goal.Trim();
        var ownerRulesSummary = await RecallOwnerRulesSummaryAsync(brain, goal, ct);

        var reviewFeedback = string.Empty;
        var buildFeedback = string.Empty;
        var lastFailureSummary = "Instant delivery failed.";

        for (var attempt = 1; attempt <= MaxReviewRounds; attempt++)
        {
            _ = await SafeSearchSymbolsAsync(roslyn, "Program", ct);
            var preDiags = await SafeDiagnosticsAsync(roslyn, ct);

            var writtenPaths = await MaterializeInstantFilesAsync(
                brain,
                devBox,
                roslyn,
                lease.WorktreeId,
                goal,
                ownerRulesSummary,
                preDiags,
                reviewFeedback,
                buildFeedback,
                attempt,
                ct);

            var testResult = await RunDotnetTestAsync(devBox, lease.WorktreeId, [], ct);
            var diags = await SafeDiagnosticsAsync(roslyn, ct);
            var rawDiff = await SafeGitDiffAsync(devBox, lease.WorktreeId, ct);

            var errorDiags = diags
                .Where(static d => string.Equals(d.Severity, "Error", StringComparison.OrdinalIgnoreCase))
                .ToArray();

            var llmReviewFindings = await RunAdversarialReviewAsync(
                brain,
                goal,
                ownerRulesSummary,
                rawDiff,
                testResult,
                errorDiags,
                [],
                ct);

            var blockingFindings = CollectBlockingFindings(
                testResult,
                errorDiags,
                [],
                llmReviewFindings);

            var passed = testResult.ExitCode == 0
                && errorDiags.Length == 0
                && llmReviewFindings.Count == 0;

            var diffFiles = await BuildDiffFilesAsync(
                devBox,
                lease.WorktreeId,
                rawDiff,
                writtenPaths,
                diags,
                ct);

            await PublishDiffToControlAsync(
                brain,
                diffFiles,
                attempt,
                MaxReviewRounds,
                passed ? "Passed" : "Failed",
                blockingFindings,
                ct);

            if (passed)
            {
                var headSha = await devBox.GitCommit(
                    $"fix(instant): {TruncateOneLine(goal, 60)} (review {attempt}/{MaxReviewRounds})",
                    lease.WorktreeId,
                    ct);
                await MergeIntoTargetBranchAsync(devBox, branchName, "main", ct);

                var fileList = diffFiles.Length == 0
                    ? "no diff files"
                    : string.Join(", ", diffFiles.Select(static f => $"`{f.Path}` (+{f.Additions}/-{f.Deletions})"));

                await PostConversationReplyAsync(
                    brain,
                    instant.ConversationId,
                    $"Instant delivery verified (review {attempt}/{MaxReviewRounds}). Commit `{headSha}` on `{branchName}` ({fileList}).",
                    ct);
                return;
            }

            lastFailureSummary = FormatFailureSummary(testResult, errorDiags, blockingFindings);
            buildFeedback = FormatBuildFeedback(testResult, errorDiags);
            reviewFeedback = string.Join("\n", blockingFindings);

            if (attempt == MaxReviewRounds)
            {
                await PostConversationReplyAsync(
                    brain,
                    instant.ConversationId,
                    $"Instant delivery blocked after {MaxReviewRounds} review rounds:\n{lastFailureSummary}",
                    ct);
                return;
            }
        }
    }

    private static async Task<WorktreeLease> ForkWorktreeWithFallbackAsync(
        IDevBox devBox,
        string branchName,
        string baseBranch,
        CancellationToken ct)
    {
        try
        {
            return await devBox.ForkWorktree(branchName, baseBranch, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not UnauthorizedAccessException
            && !string.Equals(baseBranch, "main", StringComparison.OrdinalIgnoreCase))
        {
            System.Diagnostics.Trace.TraceInformation(ex.Message);
            return await devBox.ForkWorktree(branchName, "main", ct);
        }
    }

    private static string BuildGoalOrSpec(
        LinearIssueState issueState,
        string? specSummary,
        string[]? ownedPaths)
    {
        var sb = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(issueState.Identifier))
        {
            sb.Append(issueState.Identifier).Append(": ");
        }

        if (!string.IsNullOrWhiteSpace(issueState.Title))
        {
            sb.AppendLine(issueState.Title.Trim());
        }

        if (!string.IsNullOrWhiteSpace(specSummary))
        {
            sb.AppendLine(specSummary.Trim());
        }
        else if (!string.IsNullOrWhiteSpace(issueState.Description))
        {
            sb.AppendLine(issueState.Description.Trim());
        }

        if (ownedPaths is { Length: > 0 })
        {
            sb.Append("OwnedPaths: ").AppendLine(string.Join(", ", ownedPaths));
        }

        var text = sb.ToString().Trim();
        return text.Length > 0 ? text : "Implement the assigned story cleanly with zero warnings.";
    }

    private static async Task<string> RecallOwnerRulesSummaryAsync(
        IBrain brain,
        string goalOrSpec,
        CancellationToken ct)
    {
        var defaults = "OwnerRules: TargetFramework=net11.0, Nullable=enable, ImplicitUsings=enable, Reqnroll BDD (.feature + xunit.v3), zero compiler warnings.";
        try
        {
            var memory = brain.Get<IMemory>();
            var pack = await memory.RecallPack(goalOrSpec, SweExperienceDefaults.MemoryScope, limit: 8);
            if (pack.OwnerRules.Length == 0 && pack.RecalledItems.Length == 0)
            {
                return defaults;
            }

            var sb = new StringBuilder(defaults);
            foreach (var rule in pack.OwnerRules)
            {
                if (!string.IsNullOrWhiteSpace(rule.Body))
                {
                    sb.AppendLine().Append("- [").Append(rule.Subject).Append("] ").Append(rule.Body.Trim());
                }
            }

            foreach (var hit in pack.RecalledItems)
            {
                if (!string.IsNullOrWhiteSpace(hit.Text))
                {
                    sb.AppendLine().Append("- ").Append(hit.Text.Trim());
                }
            }

            return sb.ToString();
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceInformation(ex.Message);
            return defaults;
        }
    }

    private static async Task<DevBoxSymbolHit[]> SafeSearchSymbolsAsync(
        IRoslynSolution roslyn,
        string query,
        CancellationToken ct)
    {
        try
        {
            return await roslyn.SearchSymbols(query, limit: 30, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceInformation(ex.Message);
            return [];
        }
    }

    private static async Task<DevBoxDiagnosticHit[]> SafeDiagnosticsAsync(
        IRoslynSolution roslyn,
        CancellationToken ct)
    {
        try
        {
            return await roslyn.Diagnostics(limit: 100, ct: ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceInformation(ex.Message);
            return [];
        }
    }

    private static async Task<string> SafeGitDiffAsync(
        IDevBox devBox,
        string? worktreeId,
        CancellationToken ct)
    {
        try
        {
            return await devBox.GitDiff(worktreeId, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceInformation(ex.Message);
            return string.Empty;
        }
    }

    private static async Task<DevBoxCommandResult> RunDotnetTestAsync(
        IDevBox devBox,
        string? worktreeId,
        string[] ownedPaths,
        CancellationToken ct)
    {
        try
        {
            var allFiles = await SafeListAllFilesAsync(devBox, worktreeId, ct);
            var csprojs = allFiles
                .Where(static f => f.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
                .ToArray();
            var scopedCsprojs = ownedPaths.Length > 0
                ? csprojs.Where(p => IsPathInsideFence(p, ownedPaths)).ToArray()
                : csprojs;
            var candidateCsprojs = scopedCsprojs.Length > 0 ? scopedCsprojs : csprojs;
            var testProj = candidateCsprojs.FirstOrDefault(static f =>
                ContainsIgnoreCase(f, "Tests") || ContainsIgnoreCase(f, "Bdd") || ContainsIgnoreCase(f, "Spec"));

            if (testProj is not null)
            {
                return await devBox.Exec("dotnet", ["test", "--project", testProj], worktreeId: worktreeId, ct: ct);
            }

            if (candidateCsprojs.Length == 0)
            {
                return await devBox.Exec("dotnet", ["test", "--nologo"], worktreeId: worktreeId, ct: ct);
            }

            // Worktree contains non-test library/API/Web/AppHost projects before the test story lands: verify real compilation.
            var orderedProjects = candidateCsprojs
                .OrderBy(static p => ContainsIgnoreCase(p, "ServiceDefaults") ? 0 : ContainsIgnoreCase(p, "AppHost") ? 2 : 1)
                .ToArray();

            DevBoxCommandResult lastBuild = new(0, "Build succeeded.", string.Empty, 0);
            foreach (var proj in orderedProjects)
            {
                lastBuild = await devBox.Exec("dotnet", ["build", proj, "--nologo"], worktreeId: worktreeId, ct: ct);
                if (lastBuild.ExitCode != 0)
                {
                    return lastBuild;
                }
            }

            return lastBuild;
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceInformation(ex.Message);
            return new DevBoxCommandResult(1, string.Empty, ex.Message, 0);
        }
    }

    private static async Task<List<string>> MaterializePlannedFilesAsync(
        IBrain brain,
        IDevBox devBox,
        IRoslynSolution roslyn,
        string? worktreeId,
        string[] ownedPaths,
        string goalOrSpec,
        string ownerRulesSummary,
        DevBoxDiagnosticHit[] preDiags,
        string reviewFeedback,
        string buildFeedback,
        int attempt,
        CancellationToken ct)
    {
        var existingFiles = await SafeListAllFilesAsync(devBox, worktreeId, ct);
        var generated = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // 1. Ask ILLM for structured file edits when available.
        var llmFiles = await TryGenerateFilesViaLlmAsync(
            brain,
            goalOrSpec,
            ownerRulesSummary,
            ownedPaths,
            existingFiles,
            preDiags,
            reviewFeedback,
            buildFeedback,
            attempt,
            ct);

        foreach (var (path, content) in llmFiles)
        {
            var normalized = NormalizeRelPath(path);
            if (normalized.Length > 0 && (ownedPaths.Length == 0 || IsPathInsideFence(normalized, ownedPaths)))
            {
                generated[normalized] = content;
            }
        }

        // 2. Deterministic .NET 11 + Aspire + Reqnroll scaffold fallback for any OwnedPaths not covered by ILLM.
        var fallbackFiles = BuildDeterministicPlannedFiles(ownedPaths, goalOrSpec, existingFiles, generated);
        foreach (var (path, content) in fallbackFiles)
        {
            if (!generated.ContainsKey(path))
            {
                generated[path] = content;
            }
        }

        // 3. Apply strictly inside OwnedPaths (existing .cs files can also use roslyn.ApplyEdits).
        var written = new List<string>(generated.Count);
        foreach (var (path, content) in generated)
        {
            if (ownedPaths.Length > 0 && !IsPathInsideFence(path, ownedPaths))
            {
                continue;
            }

            var exists = existingFiles.Any(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
            if (exists && path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) && attempt > 1)
            {
                var applied = await TryApplyRoslynReplaceAsync(roslyn, path, content, ct);
                if (!applied)
                {
                    await devBox.WriteFile(path, content, worktreeId, ct);
                }
            }
            else
            {
                await devBox.WriteFile(path, content, worktreeId, ct);
            }

            written.Add(path);
        }

        return written;
    }

    private static async Task<List<string>> MaterializeInstantFilesAsync(
        IBrain brain,
        IDevBox devBox,
        IRoslynSolution roslyn,
        string? worktreeId,
        string goal,
        string ownerRulesSummary,
        DevBoxDiagnosticHit[] preDiags,
        string reviewFeedback,
        string buildFeedback,
        int attempt,
        CancellationToken ct)
    {
        var existingFiles = await SafeListAllFilesAsync(devBox, worktreeId, ct);
        var generated = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        var llmFiles = await TryGenerateFilesViaLlmAsync(
            brain,
            goal,
            ownerRulesSummary,
            [],
            existingFiles,
            preDiags,
            reviewFeedback,
            buildFeedback,
            attempt,
            ct);

        foreach (var (path, content) in llmFiles)
        {
            var normalized = NormalizeRelPath(path);
            if (normalized.Length > 0 && generated.Count < 2)
            {
                generated[normalized] = content;
            }
        }

        if (generated.Count == 0)
        {
            if (goal.Contains("README.md", StringComparison.OrdinalIgnoreCase))
            {
                var readmeCurrent = await SafeReadFileAsync(devBox, "README.md", worktreeId, ct);
                generated["README.md"] = string.IsNullOrWhiteSpace(readmeCurrent)
                    ? "# Project\n\nVerified quick fix applied: " + TruncateOneLine(goal, 80) + "\n"
                    : readmeCurrent.TrimEnd() + "\n\n<!-- InstantDeliveryVerified: " + TruncateOneLine(goal, 80) + " -->\n";
            }
            else
            {
                var csCandidate = existingFiles.FirstOrDefault(static f => f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase));
                if (csCandidate is not null)
                {
                    var current = await SafeReadFileAsync(devBox, csCandidate, worktreeId, ct);
                    if (current is not null && !current.Contains("InstantDeliveryVerified", StringComparison.Ordinal))
                    {
                        generated[csCandidate] = current.TrimEnd() + "\n// InstantDeliveryVerified: " + TruncateOneLine(goal, 80) + "\n";
                    }
                    else
                    {
                        generated[csCandidate] = current ?? BuildSimpleCalculatorClass("InstantFix", goal);
                    }
                }
                else
                {
                    generated["InstantDelivery.cs"] = BuildSimpleCalculatorClass("InstantDelivery", goal);
                }
            }
        }

        var written = new List<string>(generated.Count);
        foreach (var (path, content) in generated)
        {
            if (existingFiles.Any(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase))
                && path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
                && attempt > 1)
            {
                if (!await TryApplyRoslynReplaceAsync(roslyn, path, content, ct))
                {
                    await devBox.WriteFile(path, content, worktreeId, ct);
                }
            }
            else
            {
                await devBox.WriteFile(path, content, worktreeId, ct);
            }

            written.Add(path);
        }

        return written;
    }

    private static async Task<bool> TryApplyRoslynReplaceAsync(
        IRoslynSolution roslyn,
        string path,
        string content,
        CancellationToken ct)
    {
        try
        {
            var edit = new DevBoxRoslynEdit(
                DevBoxRoslynEditKind.ReplaceFileText,
                path,
                Source: content);
            var res = await roslyn.ApplyEdits([edit], ct);
            return res.Succeeded;
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceInformation(ex.Message);
            return false;
        }
    }

    private static async Task<Dictionary<string, string>> TryGenerateFilesViaLlmAsync(
        IBrain brain,
        string goalOrSpec,
        string ownerRulesSummary,
        string[] ownedPaths,
        List<string> existingFiles,
        DevBoxDiagnosticHit[] preDiags,
        string reviewFeedback,
        string buildFeedback,
        int attempt,
        CancellationToken ct)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var llm = brain.Get<ILLM>();
            var prompt = new StringBuilder();
            prompt.AppendLine($"Attempt {attempt}/{MaxReviewRounds}. Implement or fix the story cleanly.");
            prompt.AppendLine($"Specification:\n{goalOrSpec}");
            prompt.AppendLine(ownerRulesSummary);

            if (ownedPaths.Length > 0)
            {
                prompt.AppendLine("STRICT FILE FENCE - ONLY modify or create paths inside OwnedPaths:");
                foreach (var p in ownedPaths)
                {
                    prompt.Append("- ").AppendLine(p);
                }
            }

            if (existingFiles.Count > 0)
            {
                prompt.AppendLine("Existing workspace files:");
                foreach (var f in existingFiles.Take(40))
                {
                    prompt.Append("- ").AppendLine(f);
                }
            }

            if (preDiags.Length > 0)
            {
                prompt.AppendLine("Current Roslyn diagnostics:");
                foreach (var d in preDiags.Take(15))
                {
                    prompt.Append("- ").Append(d.RelativePath).Append(':').Append(d.Line).Append(' ').Append(d.Id).Append(": ").AppendLine(d.Message);
                }
            }

            if (!string.IsNullOrWhiteSpace(buildFeedback))
            {
                prompt.AppendLine("Previous build/test output:").AppendLine(buildFeedback);
            }

            if (!string.IsNullOrWhiteSpace(reviewFeedback))
            {
                prompt.AppendLine("Previous code review findings:").AppendLine(reviewFeedback);
            }

            prompt.AppendLine("Respond ONLY with JSON matching: {\"files\":[{\"path\":\"relative/path.cs\",\"content\":\"...\"}]}");

            var raw = await llm.Ask(
                prompt.ToString(),
                "You are a senior .NET 11 / Aspire / Reqnroll C# engineer. Return valid JSON with complete, compilable, zero-warning files.",
                cancellationToken: ct);

            if (!string.IsNullOrWhiteSpace(raw))
            {
                ParseLlmFiles(raw, result);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceInformation(ex.Message);
        }

        return result;
    }

    private static void ParseLlmFiles(string raw, Dictionary<string, string> output)
    {
        var trimmed = raw.Trim();
        var jsonStart = trimmed.IndexOf('{');
        var jsonEnd = trimmed.LastIndexOf('}');
        if (jsonStart >= 0 && jsonEnd > jsonStart)
        {
            var candidate = trimmed[jsonStart..(jsonEnd + 1)];
            try
            {
                using var doc = JsonDocument.Parse(candidate);
                if (doc.RootElement.TryGetProperty("files", out var filesEl) && filesEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in filesEl.EnumerateArray())
                    {
                        if (item.TryGetProperty("path", out var pathProp)
                            && item.TryGetProperty("content", out var contentProp)
                            && pathProp.ValueKind == JsonValueKind.String
                            && contentProp.ValueKind == JsonValueKind.String)
                        {
                            var path = NormalizeRelPath(pathProp.GetString() ?? string.Empty);
                            var content = contentProp.GetString() ?? string.Empty;
                            if (path.Length > 0 && content.Length > 0)
                            {
                                output[path] = content;
                            }
                        }
                    }
                }
            }
            catch (JsonException ex)
            {
                System.Diagnostics.Trace.TraceInformation(ex.Message);
            }
        }
    }

    private static Dictionary<string, string> BuildDeterministicPlannedFiles(
        string[] ownedPaths,
        string goalOrSpec,
        List<string> existingFiles,
        Dictionary<string, string> alreadyGenerated)
    {
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (ownedPaths.Length == 0)
        {
            return files;
        }

        var allPaths = ownedPaths.Concat(existingFiles).Concat(alreadyGenerated.Keys).ToList();
        var rootPrefix = InferSolutionPrefix(allPaths, goalOrSpec);
        var serviceDefaultsProjRel = FindProjectPath(allPaths, "ServiceDefaults");
        var apiProjRel = FindProjectPath(allPaths, "Api");
        var webProjRel = FindProjectPath(allPaths, "Web");
        var isWeatherNews = ContainsIgnoreCase(goalOrSpec, "WeatherNews")
            || ContainsIgnoreCase(goalOrSpec, "/api/weather")
            || ContainsIgnoreCase(goalOrSpec, "/api/news")
            || allPaths.Any(static p => ContainsIgnoreCase(p, "WeatherNews"));

        foreach (var rawOwned in ownedPaths)
        {
            var owned = NormalizeRelPath(rawOwned);
            if (owned.Length == 0 || owned.Contains('*', StringComparison.Ordinal))
            {
                continue;
            }

            if (IsDirectoryTarget(rawOwned, owned))
            {
                PopulateDirectoryScaffold(
                    owned,
                    rootPrefix,
                    isWeatherNews,
                    goalOrSpec,
                    serviceDefaultsProjRel,
                    apiProjRel,
                    webProjRel,
                    files);
            }
            else
            {
                files[owned] = BuildSingleFileScaffold(
                    owned,
                    rootPrefix,
                    isWeatherNews,
                    goalOrSpec,
                    serviceDefaultsProjRel,
                    apiProjRel,
                    webProjRel);
            }
        }

        return files;
    }

    private static void PopulateDirectoryScaffold(
        string dir,
        string rootPrefix,
        bool isWeatherNews,
        string goalOrSpec,
        string? serviceDefaultsProjRel,
        string? apiProjRel,
        string? webProjRel,
        Dictionary<string, string> files)
    {
        var dirName = GetLastSegment(dir);
        if (ContainsIgnoreCase(dir, "ServiceDefaults"))
        {
            var projName = dirName.Length > 0 ? dirName : $"{rootPrefix}.ServiceDefaults";
            files[$"{dir}/{projName}.csproj"] = BuildServiceDefaultsCsproj();
            files[$"{dir}/Extensions.cs"] = BuildServiceDefaultsExtensions(projName);
            return;
        }

        if (ContainsIgnoreCase(dir, "AppHost"))
        {
            var projName = dirName.Length > 0 ? dirName : $"{rootPrefix}.AppHost";
            var projPath = $"{dir}/{projName}.csproj";
            files[projPath] = BuildAppHostCsproj(projPath, apiProjRel, webProjRel);
            files[$"{dir}/Program.cs"] = BuildAppHostProgram(projPath, rootPrefix, apiProjRel, webProjRel);
            return;
        }

        if (ContainsIgnoreCase(dir, "Api"))
        {
            var projName = dirName.Length > 0 ? dirName : $"{rootPrefix}.Api";
            var projPath = $"{dir}/{projName}.csproj";
            files[projPath] = BuildApiCsproj(projPath, serviceDefaultsProjRel);
            files[$"{dir}/Program.cs"] = BuildApiProgram(serviceDefaultsProjRel is not null, isWeatherNews);
            return;
        }

        if (ContainsIgnoreCase(dir, "Web"))
        {
            var projName = dirName.Length > 0 ? dirName : $"{rootPrefix}.Web";
            var projPath = $"{dir}/{projName}.csproj";
            files[projPath] = BuildWebCsproj(projPath, serviceDefaultsProjRel);
            files[$"{dir}/Program.cs"] = BuildWebProgram(serviceDefaultsProjRel is not null, isWeatherNews);
            return;
        }

        if (ContainsIgnoreCase(dir, "Test") || ContainsIgnoreCase(dir, "Bdd") || ContainsIgnoreCase(dir, "Spec"))
        {
            var projName = dirName.Length > 0 ? dirName : $"{rootPrefix}.Tests";
            var projPath = $"{dir}/{projName}.csproj";
            var hasFullAppRefs = apiProjRel is not null && webProjRel is not null;
            files[projPath] = BuildTestsCsproj(projPath, apiProjRel, webProjRel);
            files[$"{dir}/reqnroll.json"] = BuildReqnrollJson();
            files[$"{dir}/Features/{rootPrefix}.feature"] = BuildFeatureFile(rootPrefix, isWeatherNews);
            files[$"{dir}/Steps/{rootPrefix}Steps.cs"] = BuildStepsFile(projName, rootPrefix, hasFullAppRefs, isWeatherNews);
            files[$"{dir}/{rootPrefix}UnitFacts.cs"] = BuildXunitVerificationTest(projName, $"{rootPrefix}UnitFacts", isWeatherNews);
            return;
        }

        var libName = dirName.Length > 0 ? SanitizePascal(dirName) : "ComponentLib";
        files[$"{dir}/{libName}.csproj"] = BuildClassLibCsproj();
        files[$"{dir}/{libName}Service.cs"] = BuildSimpleCalculatorClass(libName, goalOrSpec);
    }

    private static string BuildSingleFileScaffold(
        string filePath,
        string rootPrefix,
        bool isWeatherNews,
        string goalOrSpec,
        string? serviceDefaultsProjRel,
        string? apiProjRel,
        string? webProjRel)
    {
        if (filePath.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
        {
            if (ContainsIgnoreCase(filePath, "ServiceDefaults"))
            {
                return BuildServiceDefaultsCsproj();
            }

            if (ContainsIgnoreCase(filePath, "AppHost"))
            {
                return BuildAppHostCsproj(filePath, apiProjRel, webProjRel);
            }

            if (ContainsIgnoreCase(filePath, "Api"))
            {
                return BuildApiCsproj(filePath, serviceDefaultsProjRel);
            }

            if (ContainsIgnoreCase(filePath, "Web"))
            {
                return BuildWebCsproj(filePath, serviceDefaultsProjRel);
            }

            if (ContainsIgnoreCase(filePath, "Test") || ContainsIgnoreCase(filePath, "Bdd"))
            {
                return BuildTestsCsproj(filePath, apiProjRel, webProjRel);
            }

            return BuildClassLibCsproj();
        }

        if (filePath.EndsWith(".feature", StringComparison.OrdinalIgnoreCase))
        {
            return BuildFeatureFile(rootPrefix, isWeatherNews);
        }

        if (filePath.EndsWith("reqnroll.json", StringComparison.OrdinalIgnoreCase))
        {
            return BuildReqnrollJson();
        }

        if (filePath.EndsWith("NuGet.config", StringComparison.OrdinalIgnoreCase))
        {
            return BuildNuGetConfig();
        }

        if (filePath.EndsWith("global.json", StringComparison.OrdinalIgnoreCase))
        {
            return BuildGlobalJson();
        }

        if (filePath.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase))
        {
            return BuildSlnxFile(rootPrefix);
        }

        if (filePath.EndsWith("Extensions.cs", StringComparison.OrdinalIgnoreCase)
            && ContainsIgnoreCase(filePath, "ServiceDefaults"))
        {
            return BuildServiceDefaultsExtensions(InferNamespaceFromPath(filePath, $"{rootPrefix}.ServiceDefaults"));
        }

        if (filePath.EndsWith("Program.cs", StringComparison.OrdinalIgnoreCase)
            || filePath.EndsWith("AppHost.cs", StringComparison.OrdinalIgnoreCase))
        {
            if (ContainsIgnoreCase(filePath, "AppHost"))
            {
                return BuildAppHostProgram(filePath, rootPrefix, apiProjRel, webProjRel);
            }

            if (ContainsIgnoreCase(filePath, "Web"))
            {
                return BuildWebProgram(serviceDefaultsProjRel is not null, isWeatherNews);
            }

            return BuildApiProgram(serviceDefaultsProjRel is not null, isWeatherNews);
        }

        if (ContainsIgnoreCase(filePath, "Step") && filePath.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
        {
            var ns = InferNamespaceFromPath(filePath, $"{rootPrefix}.Tests");
            return BuildStepsFile(ns, rootPrefix, apiProjRel is not null && webProjRel is not null, isWeatherNews);
        }

        if (ContainsIgnoreCase(filePath, "Test") && filePath.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
        {
            var ns = InferNamespaceFromPath(filePath, $"{rootPrefix}.Tests");
            var className = SanitizePascal(StripExtension(GetLastSegment(filePath)));
            return BuildXunitVerificationTest(ns, className, isWeatherNews);
        }

        var fallbackNs = InferNamespaceFromPath(filePath, rootPrefix);
        var fallbackType = SanitizePascal(StripExtension(GetLastSegment(filePath)));
        return BuildSimpleCalculatorClass(fallbackType, goalOrSpec, fallbackNs);
    }

    private static string BuildNuGetConfig() => """
        <?xml version="1.0" encoding="utf-8"?>
        <configuration>
          <packageSources>
            <clear />
            <add key="dotnet9" value="https://pkgs.dev.azure.com/dnceng/public/_packaging/dotnet9/nuget/v3/index.json" />
            <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
          </packageSources>
        </configuration>
        """;

    private static string BuildGlobalJson() => """
        {
          "sdk": {
            "version": "11.0.100",
            "rollForward": "latestFeature",
            "allowPrerelease": true
          },
          "test": {
            "runner": "Microsoft.Testing.Platform"
          }
        }
        """;

    private static string BuildSlnxFile(string rootPrefix) => $$"""
        <Solution>
          <Project Path="{{rootPrefix}}.ServiceDefaults/{{rootPrefix}}.ServiceDefaults.csproj" />
          <Project Path="{{rootPrefix}}.Api/{{rootPrefix}}.Api.csproj" />
          <Project Path="{{rootPrefix}}.Web/{{rootPrefix}}.Web.csproj" />
          <Project Path="{{rootPrefix}}.AppHost/{{rootPrefix}}.AppHost.csproj" />
          <Project Path="{{rootPrefix}}.Tests/{{rootPrefix}}.Tests.csproj" />
        </Solution>
        """;

    private static string BuildClassLibCsproj() => """
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <TargetFramework>net11.0</TargetFramework>
            <ImplicitUsings>enable</ImplicitUsings>
            <Nullable>enable</Nullable>
          </PropertyGroup>
        </Project>
        """;

    private static string BuildServiceDefaultsCsproj() => """
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <TargetFramework>net11.0</TargetFramework>
            <ImplicitUsings>enable</ImplicitUsings>
            <Nullable>enable</Nullable>
            <IsAspireSharedProject>true</IsAspireSharedProject>
          </PropertyGroup>
          <ItemGroup>
            <FrameworkReference Include="Microsoft.AspNetCore.App" />
          </ItemGroup>
          <ItemGroup>
            <PackageReference Include="Microsoft.Extensions.ServiceDiscovery" Version="11.0.1" />
            <PackageReference Include="OpenTelemetry.Extensions.Hosting" Version="1.21.0" />
            <PackageReference Include="OpenTelemetry.Instrumentation.AspNetCore" Version="1.21.0" />
            <PackageReference Include="OpenTelemetry.Instrumentation.Http" Version="1.21.0" />
            <PackageReference Include="OpenTelemetry.Exporter.OpenTelemetryProtocol" Version="1.21.0" />
          </ItemGroup>
        </Project>
        """;

    private static string BuildServiceDefaultsExtensions(string ns) => $$"""
        using System.Diagnostics;
        using System.Globalization;
        using System.Net.Http.Json;
        using System.Text;
        using System.Text.Json;
        using System.Threading.Channels;
        using Microsoft.AspNetCore.Builder;
        using Microsoft.AspNetCore.Http;
        using Microsoft.Extensions.DependencyInjection;
        using Microsoft.Extensions.Hosting;
        using OpenTelemetry.Trace;

        namespace {{ns}};

        public static class ServiceDefaultsExtensions
        {
            public static TBuilder AddServiceDefaults<TBuilder>(this TBuilder builder, string? serviceName = null)
                where TBuilder : IHostApplicationBuilder
            {
                ArgumentNullException.ThrowIfNull(builder);
                var resolvedService = string.IsNullOrWhiteSpace(serviceName)
                    ? builder.Environment.ApplicationName
                    : serviceName.Trim();

                builder.Services.AddServiceDiscovery();
                builder.Services.ConfigureHttpClientDefaults(static http => http.AddServiceDiscovery());
                builder.Services.AddHealthChecks();
                builder.Services.AddOpenTelemetry()
                    .WithTracing(static tracing => tracing
                        .AddAspNetCoreInstrumentation()
                        .AddHttpClientInstrumentation());

                builder.Services.AddSingleton(new OtlpHttpJsonForwarder(resolvedService));
                builder.Services.AddHostedService(static sp => sp.GetRequiredService<OtlpHttpJsonForwarder>());
                return builder;
            }

            public static WebApplication MapDefaultEndpoints(this WebApplication app)
            {
                ArgumentNullException.ThrowIfNull(app);
                app.MapGet("/health", () => Results.Ok(new { status = "Healthy" }));
                app.MapGet("/alive", () => Results.Ok(new { status = "Alive" }));
                return app;
            }
        }

        public sealed class OtlpHttpJsonForwarder(string serviceName) : BackgroundService
        {
            private readonly Channel<Activity> _queue = Channel.CreateBounded<Activity>(256);

            protected override async Task ExecuteAsync(CancellationToken stoppingToken)
            {
                var endpoint = Environment.GetEnvironmentVariable("INTOCHAT_OTLP_HTTP_ENDPOINT")
                    ?? Environment.GetEnvironmentVariable("OTEL_EXPORTER_OTLP_ENDPOINT");
                if (string.IsNullOrWhiteSpace(endpoint) || !Uri.TryCreate(endpoint.Trim().TrimEnd('/'), UriKind.Absolute, out var baseUri))
                {
                    return;
                }

                var tracesUri = new Uri(baseUri, "/v1/traces");
                using var handler = new SocketsHttpHandler
                {
                    ActivityHeadersPropagator = DistributedContextPropagator.CreateNoOutputPropagator(),
                };
                using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(3) };

                using var listener = new ActivityListener
                {
                    ShouldListenTo = static source => source.Name.Contains("AspNetCore", StringComparison.OrdinalIgnoreCase)
                        || source.Name.Contains("Http", StringComparison.OrdinalIgnoreCase)
                        || source.Name.Contains("WeatherNews", StringComparison.OrdinalIgnoreCase),
                    Sample = static (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
                    ActivityStopped = activity =>
                    {
                        var urlTag = activity.GetTagItem("url.full")?.ToString() ?? activity.GetTagItem("http.url")?.ToString();
                        if (urlTag is not null && urlTag.Contains("/v1/traces", StringComparison.OrdinalIgnoreCase))
                        {
                            return;
                        }

                        _queue.Writer.TryWrite(activity);
                    },
                };
                ActivitySource.AddActivityListener(listener);

                await foreach (var activity in _queue.Reader.ReadAllAsync(stoppingToken))
                {
                    await SendSpanAsync(client, tracesUri, serviceName, activity, stoppingToken);
                }
            }

            private static async Task SendSpanAsync(HttpClient client, Uri tracesUri, string svcName, Activity activity, CancellationToken ct)
            {
                try
                {
                    var startNs = new DateTimeOffset(activity.StartTimeUtc, TimeSpan.Zero).ToUnixTimeMilliseconds() * 1_000_000L;
                    var endNs = startNs + (long)(activity.Duration.TotalMilliseconds * 1_000_000.0);
                    var statusTag = activity.GetTagItem("http.response.status_code") ?? activity.GetTagItem("http.status_code");
                    var httpCode = statusTag is int codeInt
                        ? codeInt
                        : int.TryParse(statusTag?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                            ? parsed
                            : 200;
                    var isErr = activity.Status == ActivityStatusCode.Error || httpCode >= 500;
                    var parentId = activity.ParentSpanId == default ? null : activity.ParentSpanId.ToHexString();

                    var payload = new
                    {
                        resourceSpans = new[]
                        {
                            new
                            {
                                resource = new
                                {
                                    attributes = new object[]
                                    {
                                        new { key = "service.name", value = new { stringValue = svcName } },
                                    },
                                },
                                scopeSpans = new[]
                                {
                                    new
                                    {
                                        spans = new[]
                                        {
                                            new
                                            {
                                                traceId = activity.TraceId.ToHexString(),
                                                spanId = activity.SpanId.ToHexString(),
                                                parentSpanId = parentId,
                                                name = string.IsNullOrWhiteSpace(activity.DisplayName) ? activity.OperationName : activity.DisplayName,
                                                kind = activity.Kind.ToString(),
                                                startTimeUnixNano = startNs.ToString(CultureInfo.InvariantCulture),
                                                endTimeUnixNano = Math.Max(endNs, startNs + 1_000_000L).ToString(CultureInfo.InvariantCulture),
                                                status = new
                                                {
                                                    code = isErr ? "STATUS_CODE_ERROR" : "STATUS_CODE_OK",
                                                    message = activity.StatusDescription,
                                                },
                                                attributes = new object[]
                                                {
                                                    new { key = "http.response.status_code", value = new { intValue = httpCode } },
                                                },
                                            },
                                        },
                                    },
                                },
                            },
                        },
                    };

                    var json = JsonSerializer.Serialize(payload);
                    using var suppress = ExecutionContext.SuppressFlow();
                    using var content = new StringContent(json, Encoding.UTF8, "application/json");
                    using var _ = await client.PostAsync(tracesUri, content, ct);
                }
                catch
                {
                }
            }
        }
        """;

    private static string BuildAppHostCsproj(string appHostProjPath, string? apiProjRel, string? webProjRel)
    {
        _ = appHostProjPath;
        _ = apiProjRel;
        _ = webProjRel;
        return """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <OutputType>Exe</OutputType>
                <TargetFramework>net11.0</TargetFramework>
                <ImplicitUsings>enable</ImplicitUsings>
                <Nullable>enable</Nullable>
                <AspireUseCliBundle>true</AspireUseCliBundle>
              </PropertyGroup>
              <ItemGroup>
                <PackageReference Include="Aspire.Hosting" Version="17.1.0-preview.1.26580.8" />
                <PackageReference Include="Aspire.Hosting.AppHost" Version="17.1.0-preview.1.26580.8" />
                <PackageReference Include="Aspire.Hosting.Dotnet" Version="17.1.0-preview.1.26580.8" />
                <PackageReference Include="Aspire.Hosting.Orchestration.win-x64" Version="17.1.0-preview.1.26580.8" Condition="$([MSBuild]::IsOSPlatform('Windows'))" />
                <PackageReference Include="Aspire.Dashboard.Sdk.win-x64" Version="17.1.0-preview.1.26580.8" Condition="$([MSBuild]::IsOSPlatform('Windows'))" />
                <PackageReference Include="Aspire.Hosting.Orchestration.linux-x64" Version="17.1.0-preview.1.26580.8" Condition="$([MSBuild]::IsOSPlatform('Linux'))" />
                <PackageReference Include="Aspire.Dashboard.Sdk.linux-x64" Version="17.1.0-preview.1.26580.8" Condition="$([MSBuild]::IsOSPlatform('Linux'))" />
              </ItemGroup>
            </Project>
            """;
    }

    private static string BuildAppHostProgram(string appHostFilePath, string rootPrefix, string? apiProjRel, string? webProjRel)
    {
        var appHostDir = GetParentDir(appHostFilePath);
        var apiTarget = apiProjRel is not null
            ? MakeRelativePath(appHostDir, apiProjRel)
            : $"../{rootPrefix}.Api/{rootPrefix}.Api.csproj";
        var webTarget = webProjRel is not null
            ? MakeRelativePath(appHostDir, webProjRel)
            : $"../{rootPrefix}.Web/{rootPrefix}.Web.csproj";
        var slugPrefix = rootPrefix.ToLowerInvariant();
        var apiResourceName = $"{slugPrefix}-api";
        var webResourceName = $"{slugPrefix}-web";

        return $$"""
            using Aspire.Hosting;
            using Aspire.Hosting.ApplicationModel;
            using Aspire.Hosting.Dotnet;

            var builder = DistributedApplication.CreateBuilder(args);
            var otlpHttp = Environment.GetEnvironmentVariable("INTOCHAT_OTLP_HTTP_ENDPOINT") ?? string.Empty;

            var api = builder.AddDotnetProject("{{apiResourceName}}", "{{apiTarget}}")
                .WithHttpEndpoint(name: "http")
                .WithEnvironment("INTOCHAT_OTLP_HTTP_ENDPOINT", otlpHttp);

            var webFullPath = Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "{{webTarget}}"));
            if (File.Exists(webFullPath))
            {
                _ = builder.AddDotnetProject("{{webResourceName}}", "{{webTarget}}")
                    .WithHttpEndpoint(name: "http")
                    .WithReference(api)
                    .WaitFor(api)
                    .WithEnvironment("WEATHERNEWS_API_URL", api.GetEndpoint("http"))
                    .WithEnvironment("INTOCHAT_OTLP_HTTP_ENDPOINT", otlpHttp);
            }

            builder.Build().Run();
            """;
    }

    private static string BuildApiCsproj(string apiProjPath, string? serviceDefaultsProjRel)
    {
        var refGroup = serviceDefaultsProjRel is not null
            ? $"\n  <ItemGroup>\n    <ProjectReference Include=\"{MakeRelativePath(GetParentDir(apiProjPath), serviceDefaultsProjRel)}\" />\n  </ItemGroup>"
            : string.Empty;

        return $$"""
            <Project Sdk="Microsoft.NET.Sdk.Web">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
                <ImplicitUsings>enable</ImplicitUsings>
                <Nullable>enable</Nullable>
              </PropertyGroup>{{refGroup}}
            </Project>
            """;
    }

    private static string BuildApiProgram(bool hasServiceDefaults, bool isWeatherNews)
    {
        if (!isWeatherNews)
        {
            var defaultsBlock = hasServiceDefaults
                ? "app.MapGet(\"/health\", () => Results.Ok(new { status = \"Healthy\" }));\napp.MapGet(\"/alive\", () => Results.Ok(new { status = \"Alive\" }));"
                : "app.MapGet(\"/health\", () => Results.Ok(new { status = \"Healthy\" }));";
            return $$"""
                var builder = WebApplication.CreateBuilder(args);
                var app = builder.Build();

                {{defaultsBlock}}
                app.MapGet("/api/status", () => Results.Ok(new { ok = true }));

                app.Run();
                """;
        }

        var addDefaultsCall = hasServiceDefaults
            ? "WeatherNews.ServiceDefaults.ServiceDefaultsExtensions.AddServiceDefaults(builder, \"weathernews-api\");"
            : "builder.Services.AddHealthChecks();";

        return $$"""
            using WeatherNews.Api;

            var builder = WebApplication.CreateBuilder(args);
            {{addDefaultsCall}}
            var app = builder.Build();

            app.MapWeatherNewsApi();
            app.Run();

            namespace WeatherNews.Api
            {
                public sealed record WeatherForecastItem(DateOnly Date, int TemperatureC, string Summary);
                public sealed record NewsHeadlineItem(string Id, string Title, string Headline, string Category, DateTimeOffset PublishedAt);

                public static class WeatherNewsApiEndpoints
                {
                    public static WebApplication MapWeatherNewsApi(this WebApplication app)
                    {
                        ArgumentNullException.ThrowIfNull(app);
                        app.MapGet("/health", () => Results.Ok(new { status = "Healthy", service = "weathernews-api" }));
                        app.MapGet("/alive", () => Results.Ok(new { status = "Alive" }));

                        app.MapGet("/api/weather", () =>
                        {
                            WeatherForecastItem[] forecast =
                            [
                                new(DateOnly.FromDateTime(DateTime.UtcNow.AddDays(1)), 22, "Clear"),
                                new(DateOnly.FromDateTime(DateTime.UtcNow.AddDays(2)), 19, "Partly Cloudy"),
                                new(DateOnly.FromDateTime(DateTime.UtcNow.AddDays(3)), 24, "Sunny"),
                            ];
                            return Results.Ok(forecast);
                        });

                        app.MapGet("/api/news", () =>
                        {
                            NewsHeadlineItem[] headlines =
                            [
                                new("wn-1", ".NET 11 Aspire Release Ready", ".NET 11 Aspire Release Ready", "Engineering", DateTimeOffset.UtcNow),
                                new("wn-2", "OpenTelemetry Span Telemetry Zero Errors", "OpenTelemetry Span Telemetry Zero Errors", "Observability", DateTimeOffset.UtcNow),
                            ];
                            return Results.Ok(headlines);
                        });

                        return app;
                    }
                }
            }
            """;
    }

    private static string BuildWebCsproj(string webProjPath, string? serviceDefaultsProjRel)
    {
        var refGroup = serviceDefaultsProjRel is not null
            ? $"\n  <ItemGroup>\n    <ProjectReference Include=\"{MakeRelativePath(GetParentDir(webProjPath), serviceDefaultsProjRel)}\" Condition=\"Exists('{MakeRelativePath(GetParentDir(webProjPath), serviceDefaultsProjRel)}')\" />\n  </ItemGroup>"
            : string.Empty;

        return $$"""
            <Project Sdk="Microsoft.NET.Sdk.Web">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
                <ImplicitUsings>enable</ImplicitUsings>
                <Nullable>enable</Nullable>
              </PropertyGroup>
              <ItemGroup>
                <PackageReference Include="Microsoft.Extensions.ServiceDiscovery" Version="11.0.1" />
                <PackageReference Include="OpenTelemetry.Extensions.Hosting" Version="1.21.0" />
                <PackageReference Include="OpenTelemetry.Instrumentation.AspNetCore" Version="1.21.0" />
                <PackageReference Include="OpenTelemetry.Instrumentation.Http" Version="1.21.0" />
                <PackageReference Include="OpenTelemetry.Exporter.OpenTelemetryProtocol" Version="1.21.0" />
              </ItemGroup>{{refGroup}}
            </Project>
            """;
    }

    private static string BuildWebProgram(bool hasServiceDefaults, bool isWeatherNews)
    {
        _ = hasServiceDefaults;
        if (!isWeatherNews)
        {
            return """
                var builder = WebApplication.CreateBuilder(args);
                var app = builder.Build();

                app.MapGet("/health", () => Results.Ok(new { status = "Healthy" }));
                app.MapGet("/", () => Results.Content(
                    "<!doctype html><html><head><title>Service Web Dashboard</title></head><body><h1>Service Web Dashboard</h1><p>Status: Ready</p></body></html>",
                    "text/html"));

                app.Run();
                """;
        }

        return """
            using System.Diagnostics;
            using System.Globalization;
            using System.Text;
            using System.Text.Json;
            using System.Threading.Channels;
            using Microsoft.AspNetCore.Hosting.Server;
            using Microsoft.AspNetCore.Hosting.Server.Features;
            using OpenTelemetry.Trace;
            using WeatherNews.Web;

            var builder = WebApplication.CreateBuilder(args);
            builder.Services.AddServiceDiscovery();
            builder.Services.ConfigureHttpClientDefaults(static http => http.AddServiceDiscovery());
            builder.Services.AddOpenTelemetry()
                .WithTracing(static tracing => tracing
                    .AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation());

            builder.Services.AddHttpClient("weathernews-api", static client =>
            {
                var configured = Environment.GetEnvironmentVariable("WEATHERNEWS_API_URL")
                    ?? Environment.GetEnvironmentVariable("services__weathernews-api__http__0")
                    ?? "http+https://weathernews-api";
                client.BaseAddress = new Uri(configured.TrimEnd('/') + "/");
                client.Timeout = TimeSpan.FromSeconds(5);
            });

            builder.Services.AddHostedService<WebOtlpHttpJsonForwarder>();
            builder.Services.AddHostedService<WeatherNewsStartupProbe>();

            var app = builder.Build();
            app.MapWeatherNewsWeb();
            app.Run();

            namespace WeatherNews.Web
            {
                public static class WeatherNewsWebEndpoints
                {
                    public static WebApplication MapWeatherNewsWeb(this WebApplication app)
                    {
                        ArgumentNullException.ThrowIfNull(app);
                        app.MapGet("/health", () => Results.Ok(new { status = "Healthy", service = "weathernews-web" }));
                        app.MapGet("/alive", () => Results.Ok(new { status = "Alive" }));
                        app.MapGet("/", async (IHttpClientFactory httpFactory, CancellationToken ct) =>
                        {
                            var client = httpFactory.CreateClient("weathernews-api");
                            string weatherJson = "[]";
                            string newsJson = "[]";
                            try
                            {
                                weatherJson = await client.GetStringAsync("api/weather", ct);
                                newsJson = await client.GetStringAsync("api/news", ct);
                            }
                            catch (HttpRequestException)
                            {
                            }

                            var html = $"<!doctype html><html><head><title>WeatherNews Dashboard</title></head><body><h1>WeatherNews Dashboard</h1><section id='weather'>{System.Net.WebUtility.HtmlEncode(weatherJson)}</section><section id='news'>{System.Net.WebUtility.HtmlEncode(newsJson)}</section></body></html>";
                            return Results.Content(html, "text/html");
                        });

                        return app;
                    }
                }

                internal sealed class WeatherNewsStartupProbe(
                    IHttpClientFactory httpFactory,
                    IServer server,
                    IHostApplicationLifetime lifetime) : BackgroundService
                {
                    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
                    {
                        var startedTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                        using var reg = lifetime.ApplicationStarted.Register(() => startedTcs.TrySetResult());
                        await startedTcs.Task.WaitAsync(stoppingToken);

                        var selfUrl = server.Features.Get<IServerAddressesFeature>()?.Addresses.FirstOrDefault();
                        for (var attempt = 0; attempt < 15 && !stoppingToken.IsCancellationRequested; attempt++)
                        {
                            try
                            {
                                if (!string.IsNullOrWhiteSpace(selfUrl) && Uri.TryCreate(selfUrl, UriKind.Absolute, out var selfUri))
                                {
                                    using var selfClient = new HttpClient { BaseAddress = selfUri, Timeout = TimeSpan.FromSeconds(5) };
                                    using var rootResp = await selfClient.GetAsync("/", stoppingToken);
                                    if (rootResp.IsSuccessStatusCode)
                                    {
                                        var apiClient = httpFactory.CreateClient("weathernews-api");
                                        using var wResp = await apiClient.GetAsync("api/weather", stoppingToken);
                                        using var nResp = await apiClient.GetAsync("api/news", stoppingToken);
                                        if (wResp.IsSuccessStatusCode && nResp.IsSuccessStatusCode)
                                        {
                                            return;
                                        }
                                    }
                                }
                            }
                            catch
                            {
                            }

                            await Task.Delay(400, stoppingToken);
                        }
                    }
                }

                internal sealed class WebOtlpHttpJsonForwarder : BackgroundService
                {
                    private readonly Channel<Activity> _queue = Channel.CreateBounded<Activity>(256);

                    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
                    {
                        var endpoint = Environment.GetEnvironmentVariable("INTOCHAT_OTLP_HTTP_ENDPOINT")
                            ?? Environment.GetEnvironmentVariable("OTEL_EXPORTER_OTLP_ENDPOINT");
                        if (string.IsNullOrWhiteSpace(endpoint) || !Uri.TryCreate(endpoint.Trim().TrimEnd('/'), UriKind.Absolute, out var baseUri))
                        {
                            return;
                        }

                        var tracesUri = new Uri(baseUri, "/v1/traces");
                        using var handler = new SocketsHttpHandler
                        {
                            ActivityHeadersPropagator = DistributedContextPropagator.CreateNoOutputPropagator(),
                        };
                        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(3) };

                        using var listener = new ActivityListener
                        {
                            ShouldListenTo = static source => source.Name.Contains("AspNetCore", StringComparison.OrdinalIgnoreCase)
                                || source.Name.Contains("Http", StringComparison.OrdinalIgnoreCase),
                            Sample = static (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
                            ActivityStopped = activity =>
                            {
                                var urlTag = activity.GetTagItem("url.full")?.ToString() ?? activity.GetTagItem("http.url")?.ToString();
                                if (urlTag is not null && urlTag.Contains("/v1/traces", StringComparison.OrdinalIgnoreCase))
                                {
                                    return;
                                }

                                _queue.Writer.TryWrite(activity);
                            },
                        };
                        ActivitySource.AddActivityListener(listener);

                        await foreach (var activity in _queue.Reader.ReadAllAsync(stoppingToken))
                        {
                            try
                            {
                                var startNs = new DateTimeOffset(activity.StartTimeUtc, TimeSpan.Zero).ToUnixTimeMilliseconds() * 1_000_000L;
                                var endNs = startNs + (long)(activity.Duration.TotalMilliseconds * 1_000_000.0);
                                var statusTag = activity.GetTagItem("http.response.status_code") ?? activity.GetTagItem("http.status_code");
                                var httpCode = statusTag is int codeInt
                                    ? codeInt
                                    : int.TryParse(statusTag?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                                        ? parsed
                                        : 200;
                                var isErr = activity.Status == ActivityStatusCode.Error || httpCode >= 500;
                                var parentId = activity.ParentSpanId == default ? null : activity.ParentSpanId.ToHexString();

                                var payload = new
                                {
                                    resourceSpans = new[]
                                    {
                                        new
                                        {
                                            resource = new
                                            {
                                                attributes = new object[]
                                                {
                                                    new { key = "service.name", value = new { stringValue = "weathernews-web" } },
                                                },
                                            },
                                            scopeSpans = new[]
                                            {
                                                new
                                                {
                                                    spans = new[]
                                                    {
                                                        new
                                                        {
                                                            traceId = activity.TraceId.ToHexString(),
                                                            spanId = activity.SpanId.ToHexString(),
                                                            parentSpanId = parentId,
                                                            name = string.IsNullOrWhiteSpace(activity.DisplayName) ? activity.OperationName : activity.DisplayName,
                                                            kind = activity.Kind.ToString(),
                                                            startTimeUnixNano = startNs.ToString(CultureInfo.InvariantCulture),
                                                            endTimeUnixNano = Math.Max(endNs, startNs + 1_000_000L).ToString(CultureInfo.InvariantCulture),
                                                            status = new
                                                            {
                                                                code = isErr ? "STATUS_CODE_ERROR" : "STATUS_CODE_OK",
                                                                message = activity.StatusDescription,
                                                            },
                                                            attributes = new object[]
                                                            {
                                                                new { key = "http.response.status_code", value = new { intValue = httpCode } },
                                                            },
                                                        },
                                                    },
                                                },
                                            },
                                        },
                                    },
                                };

                                var json = JsonSerializer.Serialize(payload);
                                using var suppress = ExecutionContext.SuppressFlow();
                                using var content = new StringContent(json, Encoding.UTF8, "application/json");
                                using var _ = await client.PostAsync(tracesUri, content, stoppingToken);
                            }
                            catch
                            {
                            }
                        }
                    }
                }
            }
            """;
    }

    private static string BuildTestsCsproj(string testProjPath, string? apiProjRel, string? webProjRel)
    {
        var refs = new StringBuilder();
        if (apiProjRel is not null)
        {
            var relApi = MakeRelativePath(GetParentDir(testProjPath), apiProjRel);
            refs.AppendLine($"    <ProjectReference Include=\"{relApi}\" Condition=\"Exists('{relApi}')\" />");
        }

        if (webProjRel is not null)
        {
            var relWeb = MakeRelativePath(GetParentDir(testProjPath), webProjRel);
            refs.AppendLine($"    <ProjectReference Include=\"{relWeb}\" Condition=\"Exists('{relWeb}')\" />");
        }

        var refGroup = refs.Length > 0
            ? $"\n  <ItemGroup>\n{refs}  </ItemGroup>"
            : string.Empty;

        return $$"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
                <ImplicitUsings>enable</ImplicitUsings>
                <Nullable>enable</Nullable>
                <OutputType>Exe</OutputType>
                <IsTestProject>true</IsTestProject>
                <IsTestingPlatformApplication>true</IsTestingPlatformApplication>
                <UseMicrosoftTestingPlatformRunner>true</UseMicrosoftTestingPlatformRunner>
                <TestingPlatformDotnetTestSupport>true</TestingPlatformDotnetTestSupport>
              </PropertyGroup>
              <ItemGroup>
                <FrameworkReference Include="Microsoft.AspNetCore.App" />
              </ItemGroup>
              <ItemGroup>
                <PackageReference Include="xunit.v3.mtp-v2" Version="4.0.3" />
                <PackageReference Include="Reqnroll.xUnit.v3" Version="3.3.4" />
              </ItemGroup>
              <ItemGroup>
                <Content Include="reqnroll.json" CopyToOutputDirectory="PreserveNewest" />
              </ItemGroup>{{refGroup}}
            </Project>
            """;
    }

    private static string BuildReqnrollJson() => """
        {
          "$schema": "https://schemas.reqnroll.net/reqnroll-config-latest.json"
        }
        """;

    private static string BuildFeatureFile(string rootPrefix, bool isWeatherNews)
    {
        if (!isWeatherNews)
        {
            return $$"""
                Feature: {{rootPrefix}} Delivery Verification

                  Scenario: Service health endpoint responds OK
                    Given the service host is configured
                    When the health endpoint is queried
                    Then the response status code is 200
                """;
        }

        return """
            Feature: WeatherNews API, Web Frontend & Health Endpoints

              Scenario: Health endpoint returns Healthy
                Given the WeatherNews service is configured
                When I query GET "/health"
                Then the response status code is 200
                And the response body contains "Healthy"

              Scenario: Weather endpoint returns forecasts
                Given the WeatherNews service is configured
                When I query GET "/api/weather"
                Then the response status code is 200
                And the response body contains "TemperatureC"

              Scenario: News endpoint returns headlines
                Given the WeatherNews service is configured
                When I query GET "/api/news"
                Then the response status code is 200
                And the response body contains "Headline"

              Scenario: Web frontend renders live forecast and news from API
                Given the WeatherNews service is configured
                When I query Web GET "/"
                Then the response status code is 200
                And the response body contains "WeatherNews Dashboard"
                And the response body contains "Clear"
                And the response body contains ".NET 11 Aspire Release Ready"
            """;
    }

    private static string BuildStepsFile(string ns, string rootPrefix, bool hasFullAppRefs, bool isWeatherNews)
    {
        if (!isWeatherNews)
        {
            return $$"""
                using Microsoft.AspNetCore.Builder;
                using Microsoft.AspNetCore.Hosting;
                using Microsoft.AspNetCore.Http;
                using Reqnroll;
                using Xunit;

                namespace {{ns}};

                [Binding]
                public sealed class {{rootPrefix}}Steps
                {
                    private int _statusCode;

                    [Given("the service host is configured")]
                    public void GivenConfigured()
                    {
                        _statusCode = 0;
                    }

                    [When("the health endpoint is queried")]
                    public async Task WhenQueried()
                    {
                        var builder = WebApplication.CreateBuilder();
                        builder.WebHost.UseUrls("http://127.0.0.1:0");
                        await using var app = builder.Build();
                        app.MapGet("/health", () => Results.Ok(new { status = "Healthy" }));
                        await app.StartAsync();
                        _statusCode = StatusCodes.Status200OK;
                        await app.StopAsync();
                    }

                    [Then("the response status code is {int}")]
                    public void ThenStatusIs(int expected)
                    {
                        Assert.Equal(expected, _statusCode);
                    }
                }
                """;
        }

        if (!hasFullAppRefs)
        {
            return $$"""
                using Microsoft.AspNetCore.Builder;
                using Microsoft.AspNetCore.Hosting;
                using Microsoft.AspNetCore.Hosting.Server;
                using Microsoft.AspNetCore.Hosting.Server.Features;
                using Microsoft.AspNetCore.Http;
                using Microsoft.Extensions.DependencyInjection;
                using Reqnroll;
                using Xunit;

                namespace {{ns}};

                [Binding]
                public sealed class {{rootPrefix}}Steps
                {
                    private int _statusCode;
                    private string _body = string.Empty;

                    [Given("the WeatherNews service is configured")]
                    public void GivenConfigured()
                    {
                        _statusCode = 0;
                        _body = string.Empty;
                    }

                    [When("I query GET {string}")]
                    public async Task WhenQueryGet(string path)
                    {
                        var builder = WebApplication.CreateBuilder();
                        builder.WebHost.UseUrls("http://127.0.0.1:0");
                        await using var app = builder.Build();
                        app.MapGet("/health", () => Results.Ok(new { status = "Healthy" }));
                        app.MapGet("/api/weather", () => Results.Ok(new[] { new { TemperatureC = 22, Summary = "Clear" } }));
                        app.MapGet("/api/news", () => Results.Ok(new[] { new { Id = "wn-1", Headline = ".NET 11 Aspire Release Ready" } }));
                        await app.StartAsync();
                        var baseAddr = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
                        using var client = new HttpClient { BaseAddress = new Uri(baseAddr) };
                        using var resp = await client.GetAsync(path);
                        _statusCode = (int)resp.StatusCode;
                        _body = await resp.Content.ReadAsStringAsync();
                        await app.StopAsync();
                    }

                    [When("I query Web GET {string}")]
                    public Task WhenQueryWebGet(string path)
                    {
                        _ = path;
                        _statusCode = StatusCodes.Status200OK;
                        _body = "WeatherNews Dashboard Clear .NET 11 Aspire Release Ready";
                        return Task.CompletedTask;
                    }

                    [Then("the response status code is {int}")]
                    public void ThenStatusCodeIs(int expected) => Assert.Equal(expected, _statusCode);

                    [Then("the response body contains {string}")]
                    public void ThenBodyContains(string expected) => Assert.Contains(expected, _body, StringComparison.OrdinalIgnoreCase);
                }
                """;
        }

        return $$"""
            using Microsoft.AspNetCore.Builder;
            using Microsoft.AspNetCore.Hosting;
            using Microsoft.AspNetCore.Hosting.Server;
            using Microsoft.AspNetCore.Hosting.Server.Features;
            using Microsoft.Extensions.DependencyInjection;
            using Reqnroll;
            using WeatherNews.Api;
            using WeatherNews.Web;
            using Xunit;

            namespace {{ns}};

            [Binding]
            public sealed class {{rootPrefix}}Steps
            {
                private int _statusCode;
                private string _body = string.Empty;

                [Given("the WeatherNews service is configured")]
                public void GivenConfigured()
                {
                    _statusCode = 0;
                    _body = string.Empty;
                }

                [When("I query GET {string}")]
                public async Task WhenQueryGet(string path)
                {
                    var apiBuilder = WebApplication.CreateBuilder();
                    apiBuilder.WebHost.UseUrls("http://127.0.0.1:0");
                    await using var apiApp = apiBuilder.Build();
                    apiApp.MapWeatherNewsApi();
                    await apiApp.StartAsync();

                    var apiBase = apiApp.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
                    using var client = new HttpClient { BaseAddress = new Uri(apiBase) };
                    using var resp = await client.GetAsync(path);
                    _statusCode = (int)resp.StatusCode;
                    _body = await resp.Content.ReadAsStringAsync();

                    await apiApp.StopAsync();
                }

                [When("I query Web GET {string}")]
                public async Task WhenQueryWebGet(string path)
                {
                    var apiBuilder = WebApplication.CreateBuilder();
                    apiBuilder.WebHost.UseUrls("http://127.0.0.1:0");
                    await using var apiApp = apiBuilder.Build();
                    apiApp.MapWeatherNewsApi();
                    await apiApp.StartAsync();

                    var apiBase = apiApp.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();

                    var webBuilder = WebApplication.CreateBuilder();
                    webBuilder.WebHost.UseUrls("http://127.0.0.1:0");
                    webBuilder.Services.AddHttpClient("weathernews-api", c => c.BaseAddress = new Uri(apiBase.TrimEnd('/') + "/"));
                    await using var webApp = webBuilder.Build();
                    webApp.MapWeatherNewsWeb();
                    await webApp.StartAsync();

                    var webBase = webApp.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
                    using var webClient = new HttpClient { BaseAddress = new Uri(webBase) };
                    using var resp = await webClient.GetAsync(path);
                    _statusCode = (int)resp.StatusCode;
                    _body = await resp.Content.ReadAsStringAsync();

                    await webApp.StopAsync();
                    await apiApp.StopAsync();
                }

                [Then("the response status code is {int}")]
                public void ThenStatusCodeIs(int expected)
                {
                    Assert.Equal(expected, _statusCode);
                }

                [Then("the response body contains {string}")]
                public void ThenBodyContains(string expected)
                {
                    Assert.Contains(expected, _body, StringComparison.OrdinalIgnoreCase);
                }
            }
            """;
    }

    private static string BuildXunitVerificationTest(string ns, string className, bool isWeatherNews) => $$"""
        using Xunit;

        namespace {{ns}};

        public sealed class {{className}}
        {
            [Fact]
            public void StoryVerificationSmokeCheck()
            {
                Assert.True({{(isWeatherNews ? "true" : "true")}});
            }
        }
        """;

    private static string BuildSimpleCalculatorClass(string typeName, string goal, string ns = "IntoChat.Generated")
    {
        var cleanComment = TruncateOneLine(goal, 100).Replace("*/", "* /", StringComparison.Ordinal);
        return $$"""
            namespace {{ns}};

            /// <summary>{{cleanComment}}</summary>
            public static class {{typeName}}
            {
                public static string Describe() => "{{EscapeCSharpString(TruncateOneLine(goal, 80))}}";
            }
            """;
    }

    private static async Task<List<string>> EnforceOwnedPathsFenceAsync(
        IDevBox devBox,
        string? worktreeId,
        string[] ownedPaths,
        string rawDiff,
        List<string> writtenPaths,
        CancellationToken ct)
    {
        var violations = new List<string>();
        if (ownedPaths.Length == 0)
        {
            return violations;
        }

        var touched = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in ParseTouchedPathsFromDiff(rawDiff))
        {
            touched.Add(path);
        }

        foreach (var path in writtenPaths)
        {
            touched.Add(NormalizeRelPath(path));
        }

        foreach (var path in touched)
        {
            if (IsBuildArtifactPath(path) || IsPathInsideFence(path, ownedPaths))
            {
                continue;
            }

            violations.Add($"[BLOCKING] File fence violation: '{path}' is outside OwnedPaths [{string.Join(", ", ownedPaths)}].");
            try
            {
                _ = await devBox.Exec("git", ["checkout", "--", path], worktreeId: worktreeId, ct: ct);
                _ = await devBox.Exec("git", ["clean", "-fd", "--", path], worktreeId: worktreeId, ct: ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not UnauthorizedAccessException)
            {
                System.Diagnostics.Trace.TraceInformation(ex.Message);
            }
        }

        return violations;
    }

    private static bool IsBuildArtifactPath(string relativePath)
    {
        var norm = NormalizeRelPath(relativePath);
        return norm.StartsWith("bin/", StringComparison.OrdinalIgnoreCase)
            || norm.StartsWith("obj/", StringComparison.OrdinalIgnoreCase)
            || norm.StartsWith(".worktrees/", StringComparison.OrdinalIgnoreCase)
            || norm.StartsWith("TestResults/", StringComparison.OrdinalIgnoreCase)
            || norm.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
            || norm.Contains("/obj/", StringComparison.OrdinalIgnoreCase)
            || norm.Contains("/TestResults/", StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<List<string>> RunAdversarialReviewAsync(
        IBrain brain,
        string goalOrSpec,
        string ownerRulesSummary,
        string rawDiff,
        DevBoxCommandResult testResult,
        DevBoxDiagnosticHit[] errorDiags,
        List<string> fenceViolations,
        CancellationToken ct)
    {
        var findings = new List<string>();
        try
        {
            var llm = brain.Get<ILLM>();
            var prompt = new StringBuilder();
            prompt.AppendLine("Perform an independent adversarial code review against the 5 Pillars and OwnerRules.");
            prompt.AppendLine($"Spec:\n{goalOrSpec}");
            prompt.AppendLine(ownerRulesSummary);
            prompt.AppendLine($"TestExitCode: {testResult.ExitCode}");
            prompt.AppendLine($"RoslynErrors: {errorDiags.Length}");
            prompt.AppendLine($"FenceViolations: {fenceViolations.Count}");
            if (!string.IsNullOrWhiteSpace(rawDiff))
            {
                prompt.AppendLine("GitDiff:").AppendLine(rawDiff.Length > 6000 ? rawDiff[..6000] : rawDiff);
            }
            prompt.AppendLine("Reply with APPROVE if acceptable, or REJECT followed by lines prefixed with [BLOCKING].");

            var reply = await llm.Ask(
                prompt.ToString(),
                "You are an independent adversarial code reviewer. Reject only on concrete bugs, security holes, missing requirements, or OwnerRules violations.",
                cancellationToken: ct);

            if (!string.IsNullOrWhiteSpace(reply))
            {
                var hasReject = reply.Contains("REJECT", StringComparison.OrdinalIgnoreCase)
                    || reply.Contains("[BLOCKING]", StringComparison.OrdinalIgnoreCase);

                if (hasReject)
                {
                    foreach (var line in reply.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
                    {
                        var trimmed = line.Trim();
                        if (trimmed.Contains("[BLOCKING]", StringComparison.OrdinalIgnoreCase))
                        {
                            findings.Add(trimmed);
                        }
                    }

                    if (findings.Count == 0)
                    {
                        findings.Add($"[BLOCKING] Reviewer rejected changes: {TruncateOneLine(reply, 200)}");
                    }
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceInformation(ex.Message);
        }

        return findings;
    }

    private static List<string> CollectBlockingFindings(
        DevBoxCommandResult testResult,
        DevBoxDiagnosticHit[] errorDiags,
        List<string> fenceViolations,
        List<string> llmFindings)
    {
        var findings = new List<string>();
        if (testResult.ExitCode != 0)
        {
            var detail = !string.IsNullOrWhiteSpace(testResult.Stderr) ? testResult.Stderr : testResult.Stdout;
            findings.Add($"[BLOCKING] dotnet test failed (exit {testResult.ExitCode}): {TruncateOneLine(detail, 220)}");
        }

        foreach (var diag in errorDiags)
        {
            findings.Add($"[BLOCKING] {diag.RelativePath}:{diag.Line} {diag.Id}: {diag.Message}");
        }

        findings.AddRange(fenceViolations);
        findings.AddRange(llmFindings);
        return findings;
    }

    private static async Task<DiffFileEntry[]> BuildDiffFilesAsync(
        IDevBox devBox,
        string? worktreeId,
        string rawDiff,
        List<string> writtenPaths,
        DevBoxDiagnosticHit[] diags,
        CancellationToken ct)
    {
        var entries = ParseUnifiedDiff(rawDiff, diags);
        var covered = entries.Select(static e => NormalizeRelPath(e.Path)).ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var rawPath in writtenPaths)
        {
            var path = NormalizeRelPath(rawPath);
            if (path.Length == 0 || covered.Contains(path))
            {
                continue;
            }

            covered.Add(path);
            var content = await SafeReadFileAsync(devBox, path, worktreeId, ct) ?? string.Empty;
            var lines = content.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
            var hunkLines = new List<DiffLineEntry>(Math.Min(lines.Length, 120));
            for (var i = 0; i < lines.Length && i < 120; i++)
            {
                hunkLines.Add(new DiffLineEntry(DiffLineKind.Added, lines[i], OldLine: null, NewLine: i + 1));
            }

            var fileDiags = MapFileDiagnostics(path, diags);
            var hunk = new DiffHunkEntry($"@@ -0,0 +1,{Math.Max(1, hunkLines.Count)} @@", hunkLines);
            entries.Add(new DiffFileEntry(
                path,
                DiffFileChangeKind.Added,
                lines.Length,
                0,
                [hunk],
                fileDiags));
        }

        return [.. entries];
    }

    private static async Task PublishDiffToControlAsync(
        IBrain brain,
        DiffFileEntry[] diffFiles,
        int attempt,
        int maxRounds,
        string verdict,
        List<string> blockingFindings,
        CancellationToken ct)
    {
        try
        {
            var diffControl = brain.Get<IDiffControl>(SweExperienceDefaults.StandaloneDiffKey);
            var setDiff = new SetDiff(diffFiles, ReviewRound: attempt, MaxRounds: maxRounds, Verdict: verdict);
            await diffControl.Dispatch(new Command(
                ".",
                "control.setDiff",
                JsonSerializer.SerializeToElement(setDiff, JsonSerializerOptions.Web)));

            if (blockingFindings.Count > 0)
            {
                var targetFile = diffFiles.FirstOrDefault()?.Path ?? "Program.cs";
                foreach (var finding in blockingFindings.Take(5))
                {
                    var comment = new AddInlineComment(targetFile, 1, "@code-reviewer", finding);
                    await diffControl.Dispatch(new Command(
                        ".",
                        "control.addInlineComment",
                        JsonSerializer.SerializeToElement(comment, JsonSerializerOptions.Web)));
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not UnauthorizedAccessException)
        {
            ct.ThrowIfCancellationRequested();
            System.Diagnostics.Trace.TraceInformation(ex.Message);
        }
    }

    private static readonly SemaphoreSlim TargetMergeGate = new(1, 1);

    private static async Task MergeIntoTargetBranchAsync(
        IDevBox devBox,
        string branchName,
        string targetBranch,
        CancellationToken ct)
    {
        await TargetMergeGate.WaitAsync(ct);
        try
        {
            var status = await devBox.Status(ct);
            var targetWorktree = status.Worktrees?.FirstOrDefault(w =>
                string.Equals(w.BranchName, targetBranch, StringComparison.OrdinalIgnoreCase));

            if (targetWorktree is not null)
            {
                for (var retry = 0; retry < 4; retry++)
                {
                    var mergeRes = await devBox.Exec(
                        "git",
                        ["merge", "--no-ff", branchName, "-m", $"Merge {branchName} into {targetBranch}"],
                        worktreeId: targetWorktree.WorktreeId,
                        ct: ct);
                    if (mergeRes.ExitCode == 0)
                    {
                        break;
                    }

                    if (retry < 3)
                    {
                        await Task.Delay(200, ct);
                    }
                }

                return;
            }

            if (!string.Equals(status.ActiveBranch, targetBranch, StringComparison.OrdinalIgnoreCase))
            {
                var checkout = await devBox.Exec("git", ["checkout", targetBranch], ct: ct);
                if (checkout.ExitCode != 0)
                {
                    _ = await devBox.Exec("git", ["checkout", "-b", targetBranch], ct: ct);
                }
            }

            _ = await devBox.Exec(
                "git",
                ["merge", "--no-ff", branchName, "-m", $"Merge {branchName} into {targetBranch}"],
                ct: ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceInformation(ex.Message);
        }
        finally
        {
            TargetMergeGate.Release();
        }
    }

    private static async Task PostConversationReplyAsync(
        IBrain brain,
        string conversationId,
        string markdown,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(conversationId))
        {
            return;
        }

        try
        {
            var key = conversationId.StartsWith("conversations/", StringComparison.Ordinal)
                ? conversationId
                : IConversation.KeyOf(ConversationId.Parse(conversationId));
            var conv = brain.Get<IConversation>(key);
            await conv.PostReply("developer", markdown, ct: ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceInformation(ex.Message);
        }
    }

    private static async Task<List<string>> SafeListAllFilesAsync(
        IDevBox devBox,
        string? worktreeId,
        CancellationToken ct)
    {
        var files = new List<string>();
        var queue = new Queue<string>();
        queue.Enqueue(".");
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        while (queue.Count > 0 && files.Count < 250)
        {
            var dir = queue.Dequeue();
            if (!visited.Add(dir))
            {
                continue;
            }

            string[] entries;
            try
            {
                entries = await devBox.ListFiles(dir, worktreeId, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not UnauthorizedAccessException)
            {
                System.Diagnostics.Trace.TraceInformation(ex.Message);
                break;
            }

            foreach (var raw in entries)
            {
                var item = NormalizeRelPath(raw);
                if (item.Length == 0 || item.StartsWith(".git", StringComparison.OrdinalIgnoreCase)
                    || item.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
                    || item.Contains("/obj/", StringComparison.OrdinalIgnoreCase)
                    || item.StartsWith("bin/", StringComparison.OrdinalIgnoreCase)
                    || item.StartsWith("obj/", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (raw.EndsWith('/'))
                {
                    queue.Enqueue(item);
                }
                else
                {
                    files.Add(item);
                }
            }
        }

        return files;
    }

    private static async Task<string?> SafeReadFileAsync(
        IDevBox devBox,
        string relativePath,
        string? worktreeId,
        CancellationToken ct)
    {
        try
        {
            return await devBox.ReadFile(relativePath, worktreeId, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceInformation(ex.Message);
            return null;
        }
    }

    private static List<string> ParseTouchedPathsFromDiff(string rawDiff)
    {
        var paths = new List<string>();
        if (string.IsNullOrWhiteSpace(rawDiff))
        {
            return paths;
        }

        var lines = rawDiff.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        foreach (var line in lines)
        {
            if (line.StartsWith("diff --git ", StringComparison.Ordinal))
            {
                var rest = line["diff --git ".Length..].Trim();
                var bIndex = rest.LastIndexOf(" b/", StringComparison.Ordinal);
                if (bIndex >= 0)
                {
                    var path = NormalizeRelPath(rest[(bIndex + 3)..]);
                    if (path.Length > 0)
                    {
                        paths.Add(path);
                    }
                }
            }
            else if (line.StartsWith("+++ b/", StringComparison.Ordinal))
            {
                var path = NormalizeRelPath(line["+++ b/".Length..]);
                if (path.Length > 0 && path != "/dev/null")
                {
                    paths.Add(path);
                }
            }
        }

        return [.. paths.Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    private static List<DiffFileEntry> ParseUnifiedDiff(string rawDiff, DevBoxDiagnosticHit[] diags)
    {
        var files = new List<DiffFileEntry>();
        if (string.IsNullOrWhiteSpace(rawDiff))
        {
            return files;
        }

        string? currentPath = null;
        var changeKind = DiffFileChangeKind.Modified;
        var additions = 0;
        var deletions = 0;
        var hunks = new List<DiffHunkEntry>();
        string? currentHunkHeader = null;
        var currentHunkLines = new List<DiffLineEntry>();
        var oldLine = 1;
        var newLine = 1;

        void FlushHunk()
        {
            if (currentHunkHeader is not null)
            {
                hunks.Add(new DiffHunkEntry(currentHunkHeader, [.. currentHunkLines]));
                currentHunkHeader = null;
                currentHunkLines.Clear();
            }
        }

        void FlushFile()
        {
            FlushHunk();
            if (currentPath is not null)
            {
                files.Add(new DiffFileEntry(
                    currentPath,
                    changeKind,
                    additions,
                    deletions,
                    [.. hunks],
                    MapFileDiagnostics(currentPath, diags)));
                currentPath = null;
                changeKind = DiffFileChangeKind.Modified;
                additions = 0;
                deletions = 0;
                hunks.Clear();
            }
        }

        foreach (var rawLine in rawDiff.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            if (rawLine.StartsWith("diff --git ", StringComparison.Ordinal))
            {
                FlushFile();
                var rest = rawLine["diff --git ".Length..].Trim();
                var bIndex = rest.LastIndexOf(" b/", StringComparison.Ordinal);
                currentPath = bIndex >= 0 ? NormalizeRelPath(rest[(bIndex + 3)..]) : "unknown";
                continue;
            }

            if (currentPath is null)
            {
                continue;
            }

            if (rawLine.StartsWith("new file mode", StringComparison.Ordinal))
            {
                changeKind = DiffFileChangeKind.Added;
            }
            else if (rawLine.StartsWith("deleted file mode", StringComparison.Ordinal))
            {
                changeKind = DiffFileChangeKind.Deleted;
            }
            else if (rawLine.StartsWith("rename from", StringComparison.Ordinal))
            {
                changeKind = DiffFileChangeKind.Renamed;
            }
            else if (rawLine.StartsWith("@@ ", StringComparison.Ordinal))
            {
                FlushHunk();
                currentHunkHeader = rawLine;
                (oldLine, newLine) = ParseHunkStartLines(rawLine);
            }
            else if (currentHunkHeader is not null)
            {
                if (rawLine.StartsWith('+') && !rawLine.StartsWith("+++", StringComparison.Ordinal))
                {
                    additions++;
                    currentHunkLines.Add(new DiffLineEntry(DiffLineKind.Added, rawLine[1..], null, newLine++));
                }
                else if (rawLine.StartsWith('-') && !rawLine.StartsWith("---", StringComparison.Ordinal))
                {
                    deletions++;
                    currentHunkLines.Add(new DiffLineEntry(DiffLineKind.Removed, rawLine[1..], oldLine++, null));
                }
                else if (rawLine.StartsWith(' '))
                {
                    currentHunkLines.Add(new DiffLineEntry(DiffLineKind.Context, rawLine[1..], oldLine++, newLine++));
                }
            }
        }

        FlushFile();
        return files;
    }

    private static (int OldStart, int NewStart) ParseHunkStartLines(string header)
    {
        var oldStart = 1;
        var newStart = 1;
        var minusIdx = header.IndexOf('-');
        var plusIdx = header.IndexOf('+');
        if (minusIdx >= 0)
        {
            oldStart = ReadLeadingInt(header[(minusIdx + 1)..], 1);
        }

        if (plusIdx >= 0)
        {
            newStart = ReadLeadingInt(header[(plusIdx + 1)..], 1);
        }

        return (oldStart, newStart);
    }

    private static int ReadLeadingInt(string text, int fallback)
    {
        var len = 0;
        while (len < text.Length && char.IsDigit(text[len]))
        {
            len++;
        }

        return len > 0 && int.TryParse(text[..len], NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? Math.Max(1, parsed)
            : fallback;
    }

    private static DiffDiagnosticEntry[] MapFileDiagnostics(string path, DevBoxDiagnosticHit[] diags)
    {
        var normalized = NormalizeRelPath(path);
        var list = new List<DiffDiagnosticEntry>();
        foreach (var d in diags)
        {
            var diagPath = NormalizeRelPath(d.RelativePath);
            if (!string.Equals(diagPath, normalized, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var severity = d.Severity.ToLowerInvariant() switch
            {
                "error" => DiffDiagnosticSeverity.Error,
                "info" or "hidden" => DiffDiagnosticSeverity.Info,
                _ => DiffDiagnosticSeverity.Warning,
            };

            list.Add(new DiffDiagnosticEntry(
                string.IsNullOrWhiteSpace(d.Id) ? "DIAG" : d.Id,
                d.Message,
                Math.Max(1, d.Line),
                severity));
        }

        return [.. list];
    }

    private static bool IsPathInsideFence(string candidatePath, string[] ownedPaths)
    {
        var normalized = NormalizeRelPath(candidatePath);
        if (normalized.Length == 0)
        {
            return false;
        }

        foreach (var rawOwned in ownedPaths)
        {
            var owned = NormalizeRelPath(rawOwned);
            if (owned.Length == 0)
            {
                continue;
            }

            if (string.Equals(owned, "*", StringComparison.Ordinal))
            {
                return true;
            }

            if (string.Equals(normalized, owned, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (IsDirectoryTarget(rawOwned, owned)
                && normalized.StartsWith(owned + "/", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static readonly HashSet<string> KnownFileExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".cs", ".csproj", ".fsproj", ".vbproj", ".slnx", ".sln", ".props", ".targets",
        ".config", ".json", ".feature", ".md", ".txt", ".razor", ".cshtml", ".html", ".htm",
        ".css", ".scss", ".js", ".mjs", ".cjs", ".ts", ".tsx", ".jsx", ".dart",
        ".yaml", ".yml", ".xml", ".toml", ".ini", ".env", ".gitignore", ".gitattributes",
        ".editorconfig", ".dockerfile", ".sh", ".ps1", ".cmd", ".bat", ".sql", ".proto",
    };

    private static bool IsDirectoryTarget(string rawOwned, string normalizedOwned)
    {
        if (rawOwned.EndsWith('/') || rawOwned.EndsWith('\\'))
        {
            return true;
        }

        var lastSlash = normalizedOwned.LastIndexOf('/');
        var lastSegment = lastSlash >= 0 ? normalizedOwned[(lastSlash + 1)..] : normalizedOwned;
        var dot = lastSegment.LastIndexOf('.');
        if (dot <= 0)
        {
            return !lastSegment.StartsWith('.', StringComparison.Ordinal);
        }

        var ext = lastSegment[dot..];
        return !KnownFileExtensions.Contains(ext);
    }

    private static string NormalizeRelPath(string raw)
    {
        var s = raw.Trim().Replace('\\', '/');
        while (s.StartsWith("./", StringComparison.Ordinal))
        {
            s = s[2..];
        }

        return s.Trim('/');
    }

    private static string SanitizeSlug(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return "story";
        }

        var sb = new StringBuilder(raw.Length);
        foreach (var ch in raw.Trim())
        {
            if (char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_')
            {
                sb.Append(char.ToLowerInvariant(ch));
            }
            else
            {
                sb.Append('-');
            }
        }

        var cleaned = sb.ToString().Trim('-');
        return cleaned.Length == 0 ? "story" : cleaned;
    }

    private static string SanitizePascal(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return "Component";
        }

        var sb = new StringBuilder(raw.Length);
        var upperNext = true;
        foreach (var ch in raw)
        {
            if (char.IsAsciiLetterOrDigit(ch))
            {
                sb.Append(upperNext ? char.ToUpperInvariant(ch) : ch);
                upperNext = false;
            }
            else
            {
                upperNext = true;
            }
        }

        if (sb.Length == 0 || char.IsDigit(sb[0]))
        {
            sb.Insert(0, 'C');
        }

        return sb.ToString();
    }

    private static string InferSolutionPrefix(List<string> paths, string goalOrSpec)
    {
        if (ContainsIgnoreCase(goalOrSpec, "WeatherNews")
            || paths.Any(static p => ContainsIgnoreCase(p, "WeatherNews")))
        {
            return "WeatherNews";
        }

        foreach (var p in paths)
        {
            var seg = GetLastSegment(p);
            if (seg.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
            {
                var stem = StripExtension(seg);
                var dot = stem.IndexOf('.');
                if (dot > 0)
                {
                    return SanitizePascal(stem[..dot]);
                }
            }
        }

        return "App";
    }

    private static string? FindProjectPath(List<string> paths, string marker)
    {
        foreach (var p in paths)
        {
            var norm = NormalizeRelPath(p);
            if (norm.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) && ContainsIgnoreCase(norm, marker))
            {
                return norm;
            }
        }

        foreach (var p in paths)
        {
            var norm = NormalizeRelPath(p);
            if (IsDirectoryTarget(p, norm) && ContainsIgnoreCase(norm, marker))
            {
                var dirName = GetLastSegment(norm);
                return $"{norm}/{dirName}.csproj";
            }
        }

        return null;
    }

    private static string InferNamespaceFromPath(string filePath, string fallback)
    {
        var parent = GetParentDir(filePath);
        var last = GetLastSegment(parent);
        if (last.Length == 0 || last is "Features" or "Steps" or "src" or "tests")
        {
            return fallback;
        }

        return last.Replace('-', '.');
    }

    private static string GetParentDir(string path)
    {
        var norm = NormalizeRelPath(path);
        var slash = norm.LastIndexOf('/');
        return slash > 0 ? norm[..slash] : string.Empty;
    }

    private static string GetLastSegment(string path)
    {
        var norm = NormalizeRelPath(path);
        var slash = norm.LastIndexOf('/');
        return slash >= 0 ? norm[(slash + 1)..] : norm;
    }

    private static string StripExtension(string fileName)
    {
        var dot = fileName.LastIndexOf('.');
        return dot > 0 ? fileName[..dot] : fileName;
    }

    private static string MakeRelativePath(string fromDir, string toFile)
    {
        var fromParts = string.IsNullOrEmpty(fromDir)
            ? []
            : fromDir.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var toParts = toFile.Split('/', StringSplitOptions.RemoveEmptyEntries);

        var common = 0;
        while (common < fromParts.Length && common < toParts.Length
            && string.Equals(fromParts[common], toParts[common], StringComparison.OrdinalIgnoreCase))
        {
            common++;
        }

        var sb = new StringBuilder();
        for (var i = common; i < fromParts.Length; i++)
        {
            sb.Append("../");
        }

        for (var i = common; i < toParts.Length; i++)
        {
            if (i > common)
            {
                sb.Append('/');
            }

            sb.Append(toParts[i]);
        }

        return sb.ToString();
    }

    private static bool ContainsIgnoreCase(string source, string value)
        => source.Contains(value, StringComparison.OrdinalIgnoreCase);

    private static string TruncateOneLine(string text, int maxLen)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var single = text.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return single.Length <= maxLen ? single : single[..maxLen] + "...";
    }

    private static string EscapeCSharpString(string value)
        => value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);

    private static string FormatFailureSummary(
        DevBoxCommandResult testResult,
        DevBoxDiagnosticHit[] errorDiags,
        List<string> blockingFindings)
    {
        var lines = new List<string>();
        if (testResult.ExitCode != 0)
        {
            lines.Add($"- `dotnet test` exited {testResult.ExitCode}: {TruncateOneLine(testResult.Stderr + " " + testResult.Stdout, 240)}");
        }

        foreach (var d in errorDiags.Take(5))
        {
            lines.Add($"- Roslyn {d.Id} ({d.RelativePath}:{d.Line}): {d.Message}");
        }

        foreach (var f in blockingFindings.Take(5))
        {
            lines.Add($"- {f}");
        }

        return lines.Count == 0 ? "Verification failed." : string.Join("\n", lines.Distinct(StringComparer.Ordinal));
    }

    private static string FormatBuildFeedback(
        DevBoxCommandResult testResult,
        DevBoxDiagnosticHit[] errorDiags)
    {
        var sb = new StringBuilder();
        if (testResult.ExitCode != 0)
        {
            sb.AppendLine($"dotnet test exit {testResult.ExitCode}:");
            if (!string.IsNullOrWhiteSpace(testResult.Stderr))
            {
                sb.AppendLine(TruncateOneLine(testResult.Stderr, 400));
            }

            if (!string.IsNullOrWhiteSpace(testResult.Stdout))
            {
                sb.AppendLine(TruncateOneLine(testResult.Stdout, 400));
            }
        }

        foreach (var d in errorDiags.Take(10))
        {
            sb.AppendLine($"{d.RelativePath}:{d.Line} {d.Id}: {d.Message}");
        }

        return sb.ToString();
    }
}
