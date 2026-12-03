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
    private readonly Dictionary<string, string[]> _milestoneIssues = new(StringComparer.OrdinalIgnoreCase);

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

    private async Task HandleMilestoneReadyAsync(IBrain brain, MilestoneReadyForRelease ready, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(ready.MilestoneSlug) && ready.IssueIds is { Length: > 0 })
        {
            _milestoneIssues[ready.MilestoneSlug.Trim()] = ready.IssueIds;
        }

        var devBoxKey = DevBoxKeyCodec.NormalizeDevBoxKey(ready.DevBoxId);
        var devBox = brain.Get<IDevBox>(devBoxKey);
        await devBox.EnsureReady(ct: ct);

        var releaseBranch = $"release/{ready.MilestoneSlug}";
        var lease = await devBox.ForkWorktree(releaseBranch, ready.MilestoneBranch, ct);

        var aspire = brain.Get<IAspireHost>(DevBoxKeyCodec.SubTwinKey(devBoxKey, lease.WorktreeId));
        var allFiles = await ListAllFilesBoundedAsync(devBox, lease.WorktreeId, ct);
        var appHostPath = DiscoverAppHostPath(allFiles);
        var testProjectPath = DiscoverTestProjectPath(allFiles);

        _ = await aspire.Start(appHostPath, ct: ct);
        var maxWaitIterations = appHostPath is not null ? 90 : 5;
        var pollDelayMs = appHostPath is not null ? 500 : 50;
        for (var attempt = 0; attempt < maxWaitIterations; attempt++)
        {
            var resources = await aspire.Resources(ct);
            var currentTraces = await aspire.Traces(limit: 50, errorsOnly: false, ct: ct);
            var resourcesReady = resources.Length > 0 && resources.All(static r => IsReadyResourceState(r.State));
            var hasCrossServiceTraces = currentTraces.Any(static s => s.ServiceName.Contains("web", StringComparison.OrdinalIgnoreCase))
                && currentTraces.Any(static s => s.ServiceName.Contains("api", StringComparison.OrdinalIgnoreCase));

            if (appHostPath is null && resourcesReady)
            {
                break;
            }

            if (appHostPath is not null && resourcesReady && (hasCrossServiceTraces || (currentTraces.Length > 0 && attempt >= 4)))
            {
                break;
            }

            if (attempt < maxWaitIterations - 1)
            {
                await Task.Delay(pollDelayMs, ct);
            }
        }

        DevBoxCommandResult testRun;
        DevBoxAspireSpan[] traces;
        DevBoxAspireLogLine[] logs;
        try
        {
            string[] testArgs = testProjectPath is not null
                ? ["test", "--project", testProjectPath]
                : ["test", "--nologo"];
            testRun = await devBox.Exec("dotnet", testArgs, worktreeId: lease.WorktreeId, ct: ct);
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

    private async Task HandleReleaseApprovedAsync(IBrain brain, ReleaseApproved approved, CancellationToken ct)
    {
        var devBoxKey = DevBoxKeyCodec.NormalizeDevBoxKey(approved.DevBoxId);
        var devBox = brain.Get<IDevBox>(devBoxKey);
        var info = await devBox.EnsureReady(ct: ct);

        var targetBranch = string.IsNullOrWhiteSpace(approved.TargetBranch) ? "main" : approved.TargetBranch.Trim();
        var targetWorktree = info.Worktrees?.FirstOrDefault(w =>
            string.Equals(w.BranchName, targetBranch, StringComparison.OrdinalIgnoreCase));

        if (targetWorktree is not null)
        {
            var ancestor = await devBox.Exec("git", ["merge-base", "--is-ancestor", approved.ReleaseBranch, "HEAD"], worktreeId: targetWorktree.WorktreeId, ct: ct);
            if (ancestor.ExitCode != 0)
            {
                await devBox.Exec(
                    "git",
                    ["merge", "--no-ff", approved.ReleaseBranch, "-m", $"Release {approved.MilestoneSlug}"],
                    worktreeId: targetWorktree.WorktreeId,
                    ct: ct);
            }
        }
        else
        {
            if (!string.Equals(info.ActiveBranch, targetBranch, StringComparison.OrdinalIgnoreCase))
            {
                await devBox.Exec("git", ["checkout", targetBranch], ct: ct);
            }

            var ancestor = await devBox.Exec("git", ["merge-base", "--is-ancestor", approved.ReleaseBranch, "HEAD"], ct: ct);
            if (ancestor.ExitCode != 0)
            {
                await devBox.Exec("git", ["merge", "--no-ff", approved.ReleaseBranch, "-m", $"Release {approved.MilestoneSlug}"], ct: ct);
            }
        }

        var mergedFiles = await ListAllFilesBoundedAsync(devBox, targetWorktree?.WorktreeId, ct);
        var hasNugetConfig = mergedFiles.Any(static f => string.Equals(f, "NuGet.config", StringComparison.OrdinalIgnoreCase));
        var csprojFiles = mergedFiles
            .Where(static f => f.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (csprojFiles.Length > 0)
        {
            foreach (var csproj in csprojFiles)
            {
                string[] restoreArgs = hasNugetConfig
                    ? ["restore", csproj, "--configfile", "NuGet.config", "--nologo"]
                    : ["restore", csproj, "--nologo"];
                _ = await devBox.Exec("dotnet", restoreArgs, worktreeId: targetWorktree?.WorktreeId, ct: ct);
            }
        }
        else
        {
            _ = await devBox.Exec("dotnet", ["restore", "--nologo"], worktreeId: targetWorktree?.WorktreeId, ct: ct);
        }

        if (!string.IsNullOrWhiteSpace(approved.MilestoneSlug)
            && _milestoneIssues.TryGetValue(approved.MilestoneSlug.Trim(), out var issueIds))
        {
            foreach (var issueId in issueIds)
            {
                try
                {
                    var issue = brain.Get<ILinearIssue>(LinearKeys.NormalizeIssueKey(issueId));
                    await issue.Transition("Done", ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    System.Diagnostics.Trace.TraceInformation(ex.Message);
                }
            }
        }
    }

    private static async Task<string[]> ListAllFilesBoundedAsync(IDevBox devBox, string worktreeId, CancellationToken ct)
    {
        var result = new List<string>();
        var queue = new Queue<string>();
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        queue.Enqueue(".");

        while (queue.Count > 0 && result.Count < 200)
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
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                System.Diagnostics.Trace.TraceInformation(ex.Message);
                break;
            }

            foreach (var raw in entries)
            {
                var item = raw.Trim().Replace('\\', '/').TrimStart('.', '/');
                if (item.Length == 0
                    || item.StartsWith(".git", StringComparison.OrdinalIgnoreCase)
                    || item.StartsWith(".worktrees", StringComparison.OrdinalIgnoreCase)
                    || item.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
                    || item.Contains("/obj/", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (raw.EndsWith('/'))
                {
                    queue.Enqueue(item.TrimEnd('/'));
                }
                else
                {
                    result.Add(item);
                }
            }
        }

        return [.. result];
    }

    private static string? DiscoverTestProjectPath(string[] files)
    {
        foreach (var file in files)
        {
            var normalized = file.Replace('\\', '/').Trim();
            if (normalized.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)
                && (normalized.Contains("Tests", StringComparison.OrdinalIgnoreCase)
                    || normalized.Contains("Bdd", StringComparison.OrdinalIgnoreCase)))
            {
                return normalized;
            }
        }

        return null;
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
            var summaryMatch = Regex.Match(stdout, @"(?:Passed|succeeded):\s*(?<count>\d+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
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
