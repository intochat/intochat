using System.Globalization;
using System.Text.Json;
using IntoChat.OS.Modules.Plugins;

namespace IntoChat.OS.Modules.Microsoft.GitHub;

internal sealed class GitHubChecksClient(GitHubHttpClient http)
{
    private const int MaximumCheckPages = 10;

    internal sealed record PageItems<T>(List<T> Items, bool Complete);
    internal sealed record CheckEvidence(GitHubCheck[] Checks, bool Complete, string SourceRevision);

    public async Task<CheckEvidence> ReadChecksAsync(GitHubRepository repository, string sha, CancellationToken token)
    {
        var runs = await PagesAsync<GitHubCheckRunsPageWire, GitHubCheckRunWire>(
            repository, $"{repository.RepositoryPath}/commits/{sha}/check-runs?filter=latest",
            static p => (p.CheckRuns ?? throw GitHubHttpClient.InvalidEvidence(), p.TotalCount), token).ConfigureAwait(false);
        var suites = await PagesAsync<GitHubCheckSuitesPageWire, GitHubCheckSuiteWire>(
            repository, $"{repository.RepositoryPath}/commits/{sha}/check-suites?",
            static p => (p.CheckSuites ?? throw GitHubHttpClient.InvalidEvidence(), p.TotalCount), token).ConfigureAwait(false);
        var statuses = await PagesAsync<GitHubCommitStatusWire[], GitHubCommitStatusWire>(
            repository, $"{repository.RepositoryPath}/commits/{sha}/statuses?",
            static arr => (arr, -1), token).ConfigureAwait(false);

        var suiteStates = suites.Items.ToDictionary(static suite => suite.Id, static suite => suite.Status);
        var checks = new List<GitHubCheck>();
        var complete = runs.Complete && suites.Complete && statuses.Complete;
        complete &= CollectRunChecks(runs.Items, sha, suiteStates, checks);
        CollectStatusChecks(statuses.Items, sha, checks);

        var latest = DeduplicateChecks(checks);
        var suiteItems = suites.Items
            .Select(static suite => new CheckSuiteEvidenceItem(suite.Id, suite.Status, suite.Conclusion))
            .OrderBy(static suite => suite.Id)
            .ToArray();
        var hash = GitHubHttpClient.Hash(JsonSerializer.Serialize(new CheckEvidencePayload(latest, suiteItems), PluginsPascalJsonContext.Default.CheckEvidencePayload));
        return new CheckEvidence(latest, complete, hash);
    }

    private static bool CollectRunChecks(
        List<GitHubCheckRunWire> runs, string sha, Dictionary<long, string?> suiteStates, List<GitHubCheck> checks)
    {
        var complete = true;
        foreach (var run in runs)
        {
            if (GitHubHttpClient.Sha(run.HeadSha) != sha) { complete = false; continue; }
            var (check, runComplete) = MapCheckRun(run, sha, suiteStates);
            complete &= runComplete;
            checks.Add(check);
        }

        return complete;
    }

    private static (GitHubCheck Check, bool Complete) MapCheckRun(
        GitHubCheckRunWire run, string sha, Dictionary<long, string?> suiteStates)
    {
        var state = GitHubHttpClient.Bounded(run.Status, 32);
        var conclusion = run.Conclusion;
        var complete = true;
        if (run.CheckSuite is null || !suiteStates.TryGetValue(run.CheckSuite.Id, out var suiteState)) { complete = false; }
        else if (suiteState != "completed") { state = suiteState ?? "pending"; conclusion = null; }

        return (new GitHubCheck(
            GitHubHttpClient.Bounded(run.Name, 512), (run.App ?? throw GitHubHttpClient.InvalidEvidence()).Id,
            "check", state, conclusion, sha, run.Id.ToString(CultureInfo.InvariantCulture),
            run.CompletedAt ?? run.StartedAt ?? DateTimeOffset.MinValue), complete);
    }

    private static void CollectStatusChecks(List<GitHubCommitStatusWire> statuses, string sha, List<GitHubCheck> checks)
    {
        foreach (var status in statuses)
        {
            var state = GitHubHttpClient.Bounded(status.State, 32);
            checks.Add(new GitHubCheck(
                GitHubHttpClient.Bounded(status.Context, 512), null, "status",
                state == "pending" ? "pending" : "completed", state == "pending" ? null : state,
                sha, status.Id.ToString(CultureInfo.InvariantCulture),
                status.UpdatedAt ?? status.CreatedAt ?? DateTimeOffset.MinValue));
        }
    }

    private static GitHubCheck[] DeduplicateChecks(List<GitHubCheck> checks) => checks
        .GroupBy(static check => (check.Kind, check.Name, check.AppId))
        .Select(static group => group.OrderByDescending(static check => long.Parse(check.AttemptId, CultureInfo.InvariantCulture)).First())
        .OrderBy(static check => check.Kind, StringComparer.Ordinal)
        .ThenBy(static check => check.Name, StringComparer.Ordinal)
        .ThenBy(static check => check.AppId)
        .ToArray();

    private async Task<PageItems<TItem>> PagesAsync<TPage, TItem>(
        GitHubRepository repository, string path, Func<TPage, (TItem[] Items, int TotalCount)> extract, CancellationToken token)
    {
        var items = new List<TItem>();
        var expected = -1;
        for (var index = 1; index <= MaximumCheckPages; index++)
        {
            var page = await http.GetAsync<TPage>(repository, $"{path}{(path.EndsWith('?') ? string.Empty : "&")}per_page=100&page={index}", token).ConfigureAwait(false);
            var (batch, count) = extract(page.Body);
            if (count >= 0)
            {
                if (expected >= 0 && expected != count) { return new PageItems<TItem>(items, false); }
                expected = count;
            }

            items.AddRange(batch);
            if (!page.HasNext) { return new PageItems<TItem>(items, expected < 0 || items.Count == expected); }
        }

        return new PageItems<TItem>(items, false);
    }

    public static string? ComputeCiStatus(GitHubCheck[] checks, bool checksComplete)
    {
        if (checks is not { Length: > 0 }) { return checksComplete ? null : "pending"; }
        if (checks.Any(static check => check.Conclusion?.ToLowerInvariant() is "failure" or "timed_out" or "cancelled" or "action_required" or "startup_failure"
            || check.State.Equals("failure", StringComparison.OrdinalIgnoreCase) || check.State.Equals("error", StringComparison.OrdinalIgnoreCase)))
        {
            return "failure";
        }

        return checksComplete && checks.All(static check => !check.State.Equals("pending", StringComparison.OrdinalIgnoreCase)
            && !check.State.Equals("queued", StringComparison.OrdinalIgnoreCase) && !check.State.Equals("in_progress", StringComparison.OrdinalIgnoreCase))
            ? "success"
            : "pending";
    }
}
