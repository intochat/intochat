using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DigitalBrain;
using DigitalBrain.UI;
using IntoChat.OS;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Linear;
using IntoChat.SoftwareEngineering.Contracts;

namespace IntoChat.SoftwareEngineering.Scripts;

/// <summary>
/// Behavior script (<c>swe/qa-release</c> — <c>@qa</c>) that verifies candidate milestones on isolated release
/// worktrees using live Aspire OTel telemetry and <c>dotnet test</c>, gates regressions back to <c>@scrum-master</c>,
/// and requests owner sign-off for verified releases.
/// </summary>
public sealed class SweQaReleaseBehavior : IBehaviorScript
{
    public async Task RunAsync(IBrain brain, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(brain);

        await foreach (var ev in brain.On([typeof(MilestoneReadyForRelease), typeof(ReleaseApproved)], ct: ct))
        {
            switch (ev.Signal)
            {
                case MilestoneReadyForRelease ready:
                    await HandleMilestoneReadyAsync(brain, ready, ct);
                    break;

                case ReleaseApproved approved:
                    await HandleReleaseApprovedAsync(brain, approved, ct);
                    break;
            }
        }
    }

    private static async Task HandleMilestoneReadyAsync(IBrain brain, MilestoneReadyForRelease ready, CancellationToken ct)
    {
        var devBoxKey = DevBoxKeyCodec.NormalizeDevBoxKey(ready.DevBoxId);
        var devBox = brain.Get<IDevBox>(devBoxKey);
        await devBox.EnsureReady(ct: ct);

        var releaseBranch = $"release/{ready.MilestoneSlug}";
        var lease = await devBox.ForkWorktree(releaseBranch, ready.MilestoneBranch, ct);

        var aspire = brain.Get<IAspireHost>(DevBoxKeyCodec.SubTwinKey(devBoxKey, lease.WorktreeId));
        var files = await devBox.ListFiles(".", lease.WorktreeId, ct);
        var appHostPath = DiscoverAppHostPath(files);

        _ = await aspire.Start(appHostPath, ct: ct);
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var resources = await aspire.Resources(ct);
            if (resources.Length > 0 && resources.All(static r => IsReadyResourceState(r.State)))
            {
                break;
            }

            if (attempt < 4)
            {
                await Task.Delay(50, ct);
            }
        }

        DevBoxCommandResult testRun;
        DevBoxAspireSpan[] traces;
        DevBoxAspireLogLine[] logs;
        try
        {
            testRun = await devBox.Exec("dotnet", ["test", "--nologo"], worktreeId: lease.WorktreeId, ct: ct);
            traces = await aspire.Traces(limit: 200, errorsOnly: false, ct: ct);
            logs = await aspire.Logs(tail: 200, ct: ct);
        }
        finally
        {
            await aspire.Stop(ct);
        }

        var errorSpans = traces.Where(static s => s.IsError || s.HttpStatusCode is >= 500).ToArray();
        var unhandledLogs = logs
            .Where(static l => l.Message.Contains("Unhandled exception", StringComparison.OrdinalIgnoreCase))
            .ToArray();

        var conversation = brain.Get<IConversation>(ResolveConversationKey(ready.ConversationId));

        if (testRun.ExitCode != 0 || errorSpans.Length > 0 || unhandledLogs.Length > 0)
        {
            var team = brain.Get<ILinearTeam>(SweExperienceDefaults.DefaultLinearTeam);
            var description = BuildFailureDescription(ready, releaseBranch, testRun, errorSpans, unhandledLogs);
            var bug = await team.CreateIssue(
                $"[QA Regression] {ready.MilestoneSlug}: {errorSpans.Length} error OTel span(s)",
                description: description,
                milestone: ready.MilestoneSlug,
                priority: 1,
                labels: ["bug", "qa"],
                ct: ct);

            var bugIssue = brain.Get<ILinearIssue>(LinearKeys.NormalizeIssueKey(bug.Identifier));
            await bugIssue.Transition("Todo", ct);

            await brain.Publish(
                new IssueRefined(bug.Identifier, ready.MilestoneSlug, ["*"], [], devBoxKey),
                ct);

            await conversation.PostReply(
                "qa",
                $"Blocked release sign-off for `{ready.MilestoneSlug}` on `{releaseBranch}`: test exit code {testRun.ExitCode}, {errorSpans.Length} error OTel span(s), {unhandledLogs.Length} unhandled exception log line(s). Filed `{bug.Identifier}` back to @scrum-master.",
                ct: ct);
            return;
        }

        var passedScenarios = ParsePassedScenarios(testRun.Stdout, testRun.ExitCode);
        var verifiedReleaseDocs = await BuildVerifiedReleaseDocsAsync(devBox, lease.WorktreeId, ready, releaseBranch, passedScenarios, ct);
        await devBox.WriteFile("README.md", verifiedReleaseDocs, lease.WorktreeId, ct);
        var releaseSha = await devBox.GitCommit($"chore(release): verify {ready.MilestoneSlug} with 0 OTel errors", lease.WorktreeId, ct);

        foreach (var issueId in ready.IssueIds)
        {
            if (string.IsNullOrWhiteSpace(issueId))
            {
                continue;
            }

            var issue = brain.Get<ILinearIssue>(LinearKeys.NormalizeIssueKey(issueId));
            await issue.Transition("Done", ct);
        }

        var approvalCard = new ApprovalCardNode(
            Key: $"swe-release-{ready.MilestoneSlug}",
            Id: $"swe-release-{ready.MilestoneSlug}",
            Title: $"Release {ready.MilestoneSlug} Ready",
            Summary: $"Verified {passedScenarios} scenario(s) with 0 OTel error spans on {releaseBranch} ({releaseSha}). Owner sign-off required to merge into main.",
            Rows:
            [
                new ApprovalRowNode("Release Branch", ready.MilestoneBranch, releaseBranch),
                new ApprovalRowNode("Commit SHA", "", releaseSha),
                new ApprovalRowNode("Scenarios Passed", "", passedScenarios.ToString(CultureInfo.InvariantCulture)),
                new ApprovalRowNode("OTel Error Spans", "", "0"),
            ],
            ValueLabel: "Verified",
            SystemName: "QA & Release",
            Status: "pending",
            CapabilityLabel: "Release Sign-Off");

        var cardPayload = new UiCardPayload(
            "approvalCard",
            $"Release {ready.MilestoneSlug} Ready",
            JsonSerializer.Serialize<Node>(approvalCard, JsonSerializerOptions.Web),
            ScreenType: $"app.{SweExperienceDefaults.QaAppKey}",
            ScreenKey: "default");

        await conversation.PostReply(
            "qa",
            $"Release `{ready.MilestoneSlug}` verified on `{releaseBranch}` (`{releaseSha}`): {passedScenarios} scenario(s) passed, 0 error OTel spans, 0 unhandled exceptions. Ready for owner sign-off to merge into `main`.",
            cards: [cardPayload],
            ct: ct);

        await brain.Publish(
            new ReleaseSignOffRequested(
                ready.MilestoneSlug,
                releaseBranch,
                passedScenarios,
                0,
                devBoxKey,
                releaseSha,
                ready.ConversationId),
            ct);
    }

    private static async Task HandleReleaseApprovedAsync(IBrain brain, ReleaseApproved approved, CancellationToken ct)
    {
        var devBoxKey = DevBoxKeyCodec.NormalizeDevBoxKey(approved.DevBoxId);
        var devBox = brain.Get<IDevBox>(devBoxKey);
        await devBox.EnsureReady(ct: ct);

        var targetBranch = string.IsNullOrWhiteSpace(approved.TargetBranch) ? "main" : approved.TargetBranch.Trim();
        await devBox.Exec("git", ["checkout", targetBranch], ct: ct);
        await devBox.Exec("git", ["merge", "--no-ff", approved.ReleaseBranch, "-m", $"Release {approved.MilestoneSlug}"], ct: ct);
    }

    private static string? DiscoverAppHostPath(string[] files)
    {
        foreach (var file in files)
        {
            if (string.IsNullOrWhiteSpace(file))
            {
                continue;
            }

            var normalized = file.Replace('\\', '/').Trim();
            if (normalized.EndsWith(".AppHost.csproj", StringComparison.OrdinalIgnoreCase)
                || normalized.EndsWith("/AppHost.csproj", StringComparison.OrdinalIgnoreCase)
                || string.Equals(normalized, "AppHost.csproj", StringComparison.OrdinalIgnoreCase))
            {
                return normalized;
            }
        }

        return null;
    }

    private static bool IsReadyResourceState(string? state)
        => string.Equals(state, "Running", StringComparison.OrdinalIgnoreCase)
            || string.Equals(state, "Finished", StringComparison.OrdinalIgnoreCase)
            || string.Equals(state, "Healthy", StringComparison.OrdinalIgnoreCase);

    private static int ParsePassedScenarios(string? stdout, int exitCode)
    {
        if (!string.IsNullOrWhiteSpace(stdout))
        {
            var summaryMatch = Regex.Match(stdout, @"Passed:\s*(?<count>\d+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (summaryMatch.Success && int.TryParse(summaryMatch.Groups["count"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var count) && count > 0)
            {
                return count;
            }
        }

        return exitCode == 0 ? 1 : 0;
    }

    private static string ResolveConversationKey(string? conversationId)
    {
        if (string.IsNullOrWhiteSpace(conversationId))
        {
            return IConversation.KeyOf(ConversationId.Parse(IConversation.DefaultKey));
        }

        var trimmed = conversationId.Trim();
        if (trimmed.StartsWith("conversations/", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed["conversations/".Length..];
        }

        return ConversationId.TryParse(trimmed, out var parsed)
            ? IConversation.KeyOf(parsed)
            : IConversation.KeyOf(ConversationId.Parse(IConversation.DefaultKey));
    }

    private static string BuildFailureDescription(
        MilestoneReadyForRelease ready,
        string releaseBranch,
        DevBoxCommandResult testRun,
        DevBoxAspireSpan[] errorSpans,
        DevBoxAspireLogLine[] unhandledLogs)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Release candidate `{releaseBranch}` for milestone `{ready.MilestoneSlug}` failed QA verification.");
        sb.AppendLine();
        sb.AppendLine($"- Test ExitCode: {testRun.ExitCode}");
        sb.AppendLine($"- OTel Error Spans: {errorSpans.Length}");
        sb.AppendLine($"- Unhandled Exception Logs: {unhandledLogs.Length}");

        if (errorSpans.Length > 0)
        {
            sb.AppendLine();
            sb.AppendLine("### Error OTel Spans");
            foreach (var span in errorSpans.Take(10))
            {
                sb.AppendLine($"- `{span.ServiceName}` · `{span.Name}` (HTTP {span.HttpStatusCode?.ToString(CultureInfo.InvariantCulture) ?? "-"}): {span.StatusMessage ?? span.StatusCode}");
            }
        }

        if (unhandledLogs.Length > 0)
        {
            sb.AppendLine();
            sb.AppendLine("### Unhandled Exception Logs");
            foreach (var log in unhandledLogs.Take(10))
            {
                sb.AppendLine($"- `{log.Resource}`: {log.Message}");
            }
        }

        if (!string.IsNullOrWhiteSpace(testRun.Stderr) || !string.IsNullOrWhiteSpace(testRun.Stdout))
        {
            var excerpt = string.IsNullOrWhiteSpace(testRun.Stderr) ? testRun.Stdout : testRun.Stderr;
            if (excerpt.Length > 1000)
            {
                excerpt = excerpt[..1000];
            }

            sb.AppendLine();
            sb.AppendLine("### Test Output Excerpt");
            sb.AppendLine("```");
            sb.AppendLine(excerpt.Trim());
            sb.AppendLine("```");
        }

        return sb.ToString();
    }

    private static async Task<string> BuildVerifiedReleaseDocsAsync(
        IDevBox devBox,
        string worktreeId,
        MilestoneReadyForRelease ready,
        string releaseBranch,
        int passedScenarios,
        CancellationToken ct)
    {
        string existing = string.Empty;
        try
        {
            existing = await devBox.ReadFile("README.md", worktreeId, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            System.Diagnostics.Trace.TraceInformation(ex.Message);
            existing = string.Empty;
        }

        var releaseSection = $"""
            ## Verified Release: {ready.MilestoneSlug}

            - Branch: `{releaseBranch}` (from `{ready.MilestoneBranch}`)
            - Passed Scenarios: {passedScenarios.ToString(CultureInfo.InvariantCulture)}
            - Aspire OTel Error Spans: 0
            - Unhandled Exceptions: 0
            """;

        if (string.IsNullOrWhiteSpace(existing))
        {
            return $"# {ready.MilestoneSlug}\n\n{releaseSection}\n";
        }

        return existing.TrimEnd() + "\n\n" + releaseSection + "\n";
    }
}
