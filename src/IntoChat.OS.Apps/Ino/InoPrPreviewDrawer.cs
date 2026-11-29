using System.Text;
using DigitalBrain;
using DigitalBrain.Capabilities.Connections.Catalog;
using DigitalBrain.Components;
using DigitalBrain.Confirmation;
using DigitalBrain.Contracts;
using DigitalBrain.Flows;
using DigitalBrain.Neurons;
using IntoChat.OS.Apps.Ino.Contracts;
using IntoChat.OS.Modules.Apps.Flows;
using IntoChat.OS.Modules.Microsoft.GitHub;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Apps.Ino;

public sealed record PrDrawerInspectResult(
    bool Succeeded,
    InoDrawerArtifact? Artifact = null,
    string? ErrorCode = null,
    string? ErrorMessage = null);

public sealed record PrApproveOutcome(
    bool Succeeded,
    InoDrawerArtifact? Artifact = null,
    string? Status = null,
    string? ErrorCode = null,
    string? ErrorMessage = null);

public sealed record PinArtifactOutcome(
    bool Succeeded,
    InoDrawerArtifact? Artifact = null,
    string? Status = null,
    string? ErrorMessage = null);

[Neuron("ino.pr-preview-drawer")]
internal sealed partial class InoPrPreviewDrawer : Neuron, IInoPrPreviewDrawer
{
    public const string DefaultKey = "ino/pr-preview-drawer";

    [Slot(Key = IEngineerRuns.DefaultKey, Required = false)] private partial IEngineerRuns? EngineerRuns { get; }
    [Slot(Key = IConfirmations.ConfirmationsNeuronKey, Required = false)] private partial IConfirmationRequests? ConfirmationRequests { get; }
    [Slot(Key = "main", Required = false)] private partial IConnectionCatalog? ConnectionCatalog { get; }
    [Slot(Required = false)] private partial SlotCollection<IRepository> Repositories { get; }
    [Slot(Required = false)] private partial SlotCollection<ICodeOrchestration> CodeOrchestrations { get; }

    private ILogger<InoPrPreviewDrawer>? Logger { get; }

    public InoPrPreviewDrawer() : this(null) { }

    [Microsoft.Extensions.DependencyInjection.ActivatorUtilitiesConstructor]
    public InoPrPreviewDrawer(ILogger<InoPrPreviewDrawer>? logger = null) => Logger = logger;

    public async Task<PrDrawerInspectResult> InspectEngineerRunAsync(string flowId)
    {
        if (EngineerRuns is not { } runs)
        {
            return new PrDrawerInspectResult(false, ErrorCode: "engineer_runs_unavailable", ErrorMessage: "Engineer runs service is not available.");
        }

        EngineerRunSummary? summary;
        try
        {
            summary = await runs.InspectEngineerRun(flowId);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            LogOptional(error, "engineer-run-inspect");
            return new PrDrawerInspectResult(false, ErrorCode: "engineer_run_inspect_failed", ErrorMessage: $"Could not inspect engineer run '{flowId}': {error.Message}");
        }

        if (summary is null || !summary.Ok || string.IsNullOrWhiteSpace(summary.FlowId))
        {
            var detail = !string.IsNullOrWhiteSpace(summary?.SummaryText)
                ? summary.SummaryText
                : $"Engineer run '{flowId}' was not found.";
            return new PrDrawerInspectResult(false, ErrorCode: "engineer_run_not_found", ErrorMessage: detail);
        }

        return new PrDrawerInspectResult(true, Artifact: InoCards.FromEngineerRunSummary(summary));
    }

    public async Task<InoDrawerArtifact?> TryRefreshEngineerRunAsync(string flowId)
    {
        if (EngineerRuns is not { } runs) { return null; }
        var summary = await ReadOptionalAsync<EngineerRunSummary?>("engineer-run-refresh", null, async () => await runs.InspectEngineerRun(flowId));
        return summary is { Ok: true } ? InoCards.FromEngineerRunSummary(summary) : null;
    }

    public async Task<PrApproveOutcome> ApproveEngineerPrAsync(string flowId, string expectedSha, string? requestedBaseBranch)
    {
        InoCallers.RequireInoScreen(Context.Caller, Id.Brain, "Approving an Engineer Draft PR");
        if (EngineerRuns is not { } runs)
        {
            return new PrApproveOutcome(false, ErrorCode: "engineer_runs_unavailable", ErrorMessage: "Engineer runs service is not available.");
        }

        EngineerRunSummary? liveSummary;
        try
        {
            liveSummary = await runs.InspectEngineerRun(flowId);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            LogOptional(error, "engineer-run-inspect-approve");
            return new PrApproveOutcome(false, ErrorCode: "engineer_run_inspect_failed", ErrorMessage: $"Could not inspect engineer run '{flowId}': {error.Message}");
        }

        if (liveSummary is null || !liveSummary.Ok || string.IsNullOrWhiteSpace(liveSummary.FlowId))
        {
            var detail = !string.IsNullOrWhiteSpace(liveSummary?.SummaryText) ? liveSummary.SummaryText : $"Engineer run '{flowId}' was not found.";
            return new PrApproveOutcome(false, ErrorCode: "engineer_run_not_found", ErrorMessage: detail);
        }

        var liveArtifact = InoCards.FromEngineerRunSummary(liveSummary);

        if (InoCards.TryNormalizeHttpsPullRequestUrl(liveArtifact.PullRequestUrl, out var existingPrUrl))
        {
            return new PrApproveOutcome(true, liveArtifact with { PullRequestUrl = existingPrUrl, ApprovalError = null, Status = "done" }, $"Draft PR ready: {existingPrUrl}");
        }

        if (liveSummary.Status != FlowStatus.Waiting)
        {
            return Reject(liveArtifact, "flow_not_waiting", $"Cannot approve Draft PR: engineer run is in status '{liveSummary.Status}' rather than awaiting approval.");
        }
        if (liveSummary.Receipt is not { } receipt)
        {
            return Reject(liveArtifact, "missing_receipt", "Cannot approve Draft PR: EngineerVerificationReceipt is missing.");
        }
        if (!receipt.BuildVerified)
        {
            return Reject(liveArtifact, "build_not_verified", "Cannot approve Draft PR: build verification gate did not pass.");
        }
        if (!receipt.LiveVerified)
        {
            return Reject(liveArtifact, "live_not_verified", "Cannot approve Draft PR: live verification gate did not pass.");
        }
        if (!receipt.SelfReviewPassed || liveSummary.SelfReview is { HasBlocking: true })
        {
            return Reject(liveArtifact, "self_review_failed", $"Cannot approve Draft PR: LocalSelfReview gate failed ({liveArtifact.SelfReviewSummary ?? "blocking findings present"}).");
        }

        var liveReceiptSha = receipt.CommitSha?.Trim();
        if (string.IsNullOrWhiteSpace(liveReceiptSha) || !string.Equals(liveReceiptSha, expectedSha, StringComparison.OrdinalIgnoreCase))
        {
            return Reject(liveArtifact, "sha_mismatch", $"Commit SHA mismatch: reviewed '{ShortSha(expectedSha)}' no longer matches live run '{ShortSha(liveReceiptSha)}'. Re-inspect the updated diff and re-confirm before approving.");
        }

        if (!string.IsNullOrWhiteSpace(liveSummary.ConfirmationPlanId))
        {
            return await VerifyConfirmationGateAsync(runs, flowId, liveSummary.ConfirmationPlanId.Trim(), liveArtifact);
        }

        return await CreateFallbackDraftPrAsync(liveSummary, liveArtifact, requestedBaseBranch);
    }

    public async Task<InoDrawerArtifact?> ReadCodeOrchestrationArtifactAsync(string flowId)
    {
        if (string.IsNullOrWhiteSpace(flowId) || Id.Brain.Value is not { Length: > 0 }) { return null; }
        var live = await ReadOptionalAsync<CodeOrchestrationView?>(
            "code-orchestration-read",
            null,
            () => CodeOrchestrations[ResolveCodeOrchestrationId(Id.Brain, flowId)].ReadAsync());
        return live is not null ? InoCards.FromCodeOrchestrationView(live) : null;
    }

    public async Task<PinArtifactOutcome> PinArtifactAsync(string flowId, string alias, string title, InoDrawerArtifact? existingArtifact)
    {
        InoCallers.RequireInoScreen(Context.Caller, Id.Brain, "Pinning an app");
        var baseArtifact = existingArtifact ?? new InoDrawerArtifact($"code-orch:{flowId}", title, "code-orchestration", "done", FlowId: flowId);
        try
        {
            var receipt = await CodeOrchestrations[ResolveCodeOrchestrationId(Id.Brain, flowId)].CrystallizeAsync(alias, title);
            if (!receipt.Succeeded)
            {
                return new PinArtifactOutcome(false, baseArtifact with { PinError = receipt.Error ?? "Could not pin app." }, ErrorMessage: receipt.Error ?? "Could not pin app.");
            }

            var updated = baseArtifact with
            {
                Title = string.IsNullOrWhiteSpace(receipt.Title) ? baseArtifact.Title : receipt.Title,
                PinnedAppAlias = receipt.Alias,
                LiveViewPath = string.IsNullOrWhiteSpace(receipt.LiveViewPath) ? baseArtifact.LiveViewPath : receipt.LiveViewPath,
                ScopedContracts = receipt.ScopedContracts ?? baseArtifact.ScopedContracts,
                PinError = null,
                ExecutionTarget = receipt.ExecutionTarget ?? baseArtifact.ExecutionTarget,
            };
            return new PinArtifactOutcome(true, updated, Status: $"Pinned '{updated.Title}' as app '{receipt.Alias}'");
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            LogOptional(error, "code-orchestration-crystallize");
            return new PinArtifactOutcome(false, existingArtifact is not null ? existingArtifact with { PinError = error.Message } : null, ErrorMessage: error.Message);
        }
    }

    private async Task<PrApproveOutcome> VerifyConfirmationGateAsync(
        IEngineerRuns runs, string flowId, string planId, InoDrawerArtifact liveArtifact)
    {
        if (ConfirmationRequests is not { } confirmationRequests)
        {
            return Reject(liveArtifact, "confirmations_unavailable", "Confirmation service is unavailable; cannot verify EngineerFlow approval gate.");
        }

        ConfirmationResult? outcome;
        try
        {
            outcome = await confirmationRequests.Outcome(planId);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            LogOptional(error, "engineer-pr-confirm-outcome");
            return Reject(liveArtifact, "confirmation_failed", $"Could not read Draft PR confirmation gate outcome: {error.Message}");
        }

        if (outcome is null)
        {
            return Reject(liveArtifact, "confirmation_required", $"Approve the SHA-locked confirmation card (plan '{planId}') in the drawer so EngineerFlow can push the branch and open the Draft PR.");
        }

        if (!outcome.Approved)
        {
            return Reject(liveArtifact, "confirmation_denied", $"Draft PR confirmation plan '{planId}' was denied ({outcome.Reason}).");
        }

        var refreshedSummary = await ReadOptionalAsync<EngineerRunSummary?>("engineer-run-reinspect", null, async () => await runs.InspectEngineerRun(flowId));
        var refreshedArtifact = refreshedSummary is { Ok: true } ? InoCards.FromEngineerRunSummary(refreshedSummary) : liveArtifact;

        if (InoCards.TryNormalizeHttpsPullRequestUrl(refreshedArtifact.PullRequestUrl, out var publishedPrUrl))
        {
            return new PrApproveOutcome(true, refreshedArtifact with { PullRequestUrl = publishedPrUrl, ApprovalError = null, Status = "done" }, $"Opened Draft PR: {publishedPrUrl}");
        }

        return new PrApproveOutcome(
            true,
            refreshedArtifact with { ApprovalError = null, Status = string.Equals(refreshedArtifact.Status, "waiting", StringComparison.Ordinal) ? "running" : refreshedArtifact.Status },
            "Approved Draft PR · pushing branch and creating PR...");
    }

    private async Task<PrApproveOutcome> CreateFallbackDraftPrAsync(
        EngineerRunSummary liveSummary, InoDrawerArtifact liveArtifact, string? requestedBaseBranch)
    {
        if (string.IsNullOrWhiteSpace(liveArtifact.PushedRef))
        {
            return Reject(liveArtifact, "branch_not_pushed", "Cannot open Draft PR directly: no confirmation plan is active and the candidate branch has not been pushed yet.");
        }

        var baseBranch = !string.IsNullOrWhiteSpace(requestedBaseBranch) ? requestedBaseBranch.Trim() : liveArtifact.BaseBranch?.Trim();
        if (string.IsNullOrWhiteSpace(baseBranch))
        {
            return Reject(liveArtifact, "missing_base_branch", "Cannot open Draft PR directly without an explicit base branch when no confirmation plan is active.");
        }

        var repo = await TryResolveRepositoryAsync(liveArtifact.RepoSlug);
        if (repo is null)
        {
            return Reject(liveArtifact, "repository_unavailable", "No unambiguous connected native GitHub repository matched this run. Connect or disambiguate GitHub in Settings before opening a Draft PR.");
        }

        var headBranch = !string.IsNullOrWhiteSpace(liveArtifact.HeadBranch) ? liveArtifact.HeadBranch : $"ino/engineer-{liveSummary.RunId}";
        var prTitle = !string.IsNullOrWhiteSpace(liveSummary.Goal)
            ? (liveSummary.Goal.Trim().Length <= 120 ? liveSummary.Goal.Trim() : liveSummary.Goal.Trim()[..119] + "…")
            : liveArtifact.Title;
        var prBody = BuildEngineerDraftPrBody(liveSummary, liveArtifact);

        try
        {
            var created = await repo.CreatePullRequest(new CreatePullRequest(prTitle, headBranch, baseBranch, prBody, Draft: true));
            if (!InoCards.TryNormalizeHttpsPullRequestUrl(created.Url, out var validatedPrUrl))
            {
                return Reject(liveArtifact, "invalid_pr_url", "GitHub repository returned an invalid or non-HTTPS pull request URL.");
            }

            return new PrApproveOutcome(true, liveArtifact with { PullRequestUrl = validatedPrUrl, ApprovalError = null, Status = "done" }, $"Opened Draft PR: {validatedPrUrl}");
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            LogOptional(error, "engineer-pr-create");
            return Reject(liveArtifact, "pr_create_failed", $"Could not open Draft PR: {error.Message}");
        }
    }

    private async Task<IRepository?> TryResolveRepositoryAsync(string? repoSlug)
    {
        if (Id.Brain.Value is not { Length: > 0 } || string.IsNullOrWhiteSpace(repoSlug)) { return null; }
        var normalizedSlug = repoSlug.Trim();
        var isOwnerRepoSlug = normalizedSlug.Contains('/', StringComparison.Ordinal);

        var candidateKeys = new List<string>(6) { $"connection/github/{normalizedSlug}" };
        if (isOwnerRepoSlug)
        {
            var slash = normalizedSlug.IndexOf('/', StringComparison.Ordinal);
            if (slash > 0 && slash + 1 < normalizedSlug.Length) { candidateKeys.Add($"connection/github/{normalizedSlug[(slash + 1)..]}"); }
        }

        if (ConnectionCatalog is { } catalog)
        {
            await TryOptionalAsync("connection-catalog", async () =>
            {
                var view = await catalog.Read();
                foreach (var row in view.Rows)
                {
                    if (string.Equals(row.ConnectorId, "github", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(row.ConnectionId))
                    {
                        candidateKeys.Add($"connection/github/{Uri.EscapeDataString(row.ConnectionId.Trim())}");
                    }
                }
            });
        }

        candidateKeys.Add("connection/github/main");
        var matched = new List<(IRepository Repo, string CanonicalRepo)>(2);
        foreach (var key in candidateKeys.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var candidate = Repositories[new NeuronId(Id.Brain, "github", key)];
                var repoView = await candidate.Read();
                if (!repoView.Connected || string.IsNullOrWhiteSpace(repoView.Repository)) { continue; }
                var canonicalRepo = repoView.Repository.Trim();
                bool isMatch;
                if (isOwnerRepoSlug)
                {
                    isMatch = string.Equals(canonicalRepo, normalizedSlug, StringComparison.OrdinalIgnoreCase);
                }
                else
                {
                    var repoSlash = canonicalRepo.LastIndexOf('/');
                    var repoNameSegment = repoSlash >= 0 && repoSlash + 1 < canonicalRepo.Length ? canonicalRepo[(repoSlash + 1)..] : canonicalRepo;
                    isMatch = string.Equals(repoView.ConnectionId?.Trim(), normalizedSlug, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(repoNameSegment, normalizedSlug, StringComparison.OrdinalIgnoreCase);
                }

                if (isMatch && !matched.Any(m => string.Equals(m.CanonicalRepo, canonicalRepo, StringComparison.OrdinalIgnoreCase)))
                {
                    matched.Add((candidate, canonicalRepo));
                }
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                LogOptional(error, $"github-repository:{key}");
            }
        }

        return matched.Count == 1 ? matched[0].Repo : null;
    }

    private static PrApproveOutcome Reject(InoDrawerArtifact artifact, string code, string message)
        => new(false, artifact with { ApprovalError = message }, ErrorCode: code, ErrorMessage: message);

    private static NeuronId ResolveCodeOrchestrationId(BrainId brain, string flowId)
        => NeuronId.TryParse(flowId, out var parsed) && parsed.Brain == brain && string.Equals(parsed.Type, "flow.code-orchestration", StringComparison.Ordinal)
            ? parsed
            : new NeuronId(brain, "flow.code-orchestration", flowId);

    private static string BuildEngineerDraftPrBody(EngineerRunSummary summary, InoDrawerArtifact artifact)
    {
        var sb = new StringBuilder();
        sb.Append("## Goal\n").AppendLine(string.IsNullOrWhiteSpace(summary.Goal) ? artifact.Title : summary.Goal.Trim());
        sb.AppendLine();
        sb.Append("- **Flow ID**: `").Append(summary.FlowId).AppendLine("`");
        sb.Append("- **Reviewed Commit SHA**: `").Append(artifact.CandidateSha).AppendLine("`");
        sb.Append("- **Local Self-Review**: ").AppendLine(artifact.SelfReviewSummary ?? "passed");
        if (!string.IsNullOrWhiteSpace(artifact.VerificationSummary))
        {
            sb.Append("- **Verification**: ").AppendLine(artifact.VerificationSummary);
        }
        return sb.ToString().Trim();
    }

    private static string ShortSha(string? sha)
        => string.IsNullOrWhiteSpace(sha) ? "none" : (sha.Trim().Length <= 8 ? sha.Trim() : sha.Trim()[..8]);

    private async Task TryOptionalAsync(string target, Func<Task> action)
    {
        try { await action(); }
        catch (Exception error) when (error is not OperationCanceledException) { LogOptional(error, target); }
    }

    private async Task<T> ReadOptionalAsync<T>(string target, T fallback, Func<Task<T>> action)
    {
        try { return await action(); }
        catch (Exception error) when (error is not OperationCanceledException) { LogOptional(error, target); return fallback; }
    }

    private void LogOptional(Exception error, string target)
    {
        if (Logger is { } log) { InoLog.LogOptionalUnavailable(log, error, target); }
    }
}
