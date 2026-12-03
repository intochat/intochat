using DigitalBrain;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using IntoChat.OS;
using IntoChat.OS.Host.Logging;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Linear;
using IntoChat.SoftwareEngineering.Contracts;
using Microsoft.Extensions.Logging;

namespace IntoChat.SoftwareEngineering;

/// <summary>Snapshot row describing a verified scenario or Aspire OpenTelemetry span.</summary>
public sealed record QaTelemetryRow(
    string Id,
    string Service,
    string Span,
    string Status,
    double DurationMs);

/// <summary>Result of asking <c>@qa</c> in the 1:1 QA &amp; Release workbench conversation.</summary>
public sealed record QaConversationReply(
    ThreadMessage[] Messages,
    string Summary);

/// <summary>Result of merging and optionally pushing an owner-approved release branch.</summary>
public sealed record QaReleaseMergeResult(
    bool Merged,
    bool Pushed,
    string Detail);

/// <summary>
/// Runtime bridge keeping <c>IntoChat.OS.Modules.Linear</c>, <c>DevBox</c>, and <c>IConversation</c>
/// twin interactions outside <c>Screens/</c> to satisfy <c>ComponentFacts.ScreenMayUse</c>.
/// </summary>
public static class QaReleaseSupport
{
    private static readonly ILogger Log = OsConsoleLog.For(typeof(QaReleaseSupport));

    public static string QaConversationId(string? milestoneSlug)
    {
        var clean = SanitizeSlug(milestoneSlug);
        return string.IsNullOrEmpty(clean) ? "swe-qa" : $"swe-qa-{clean}";
    }

    public static string QaConversationKey(string? milestoneSlug)
        => IConversation.KeyOf(ConversationId.Parse(QaConversationId(milestoneSlug)));

    public static async Task<QaTelemetryRow[]> ReadAspireTelemetryAsync(
        IBrain brain,
        INeuronContext context,
        string? devBoxId,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(brain);
        ArgumentNullException.ThrowIfNull(context);

        var key = DevBoxKeyCodec.NormalizeDevBoxKey(devBoxId);
        if (OptionalNeuron<IAspireHost>(brain, context, DevBoxKeyCodec.SubTwinKey(key)) is not { } aspire)
        {
            return [];
        }

        try
        {
            var traces = await aspire.Traces(limit: 50, errorsOnly: false, ct: ct);
            return
            [
                .. traces.Select(static s => new QaTelemetryRow(
                    string.IsNullOrWhiteSpace(s.SpanId) ? Guid.NewGuid().ToString("N") : s.SpanId,
                    string.IsNullOrWhiteSpace(s.ServiceName) ? "app" : s.ServiceName,
                    string.IsNullOrWhiteSpace(s.Name) ? "span" : s.Name,
                    s.IsError || s.HttpStatusCode is >= 500 ? "error" : "ok",
                    s.DurationMs)),
            ];
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Log.LogDebug(error, "Optional Aspire trace inspection skipped for DevBox '{DevBoxKey}'.", key);
            return [];
        }
    }

    public static async Task<QaReleaseMergeResult> MergeAndPushReleaseAsync(
        IBrain brain,
        INeuronContext context,
        string? devBoxId,
        string releaseBranch,
        string targetBranch,
        string? releaseCommitSha,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(brain);
        ArgumentNullException.ThrowIfNull(context);

        var key = DevBoxKeyCodec.NormalizeDevBoxKey(devBoxId);
        if (OptionalNeuron<IDevBox>(brain, context, key) is not { } devBox)
        {
            return new QaReleaseMergeResult(false, false, $"Approved {releaseBranch} -> {targetBranch} (DevBox twin offline).");
        }

        var merged = false;
        var pushed = false;
        var cleanTarget = string.IsNullOrWhiteSpace(targetBranch) ? "main" : targetBranch.Trim();

        try
        {
            var info = await devBox.EnsureReady(ct: ct);
            var targetWorktree = info.Worktrees?.FirstOrDefault(w =>
                string.Equals(w.BranchName, cleanTarget, StringComparison.OrdinalIgnoreCase));

            if (targetWorktree is not null)
            {
                var merge = await devBox.Exec(
                    "git",
                    ["merge", "--no-ff", releaseBranch, "-m", $"Release {releaseBranch}"],
                    worktreeId: targetWorktree.WorktreeId,
                    ct: ct);
                merged = merge.ExitCode == 0;
            }
            else
            {
                var checkoutOk = string.Equals(info.ActiveBranch, cleanTarget, StringComparison.OrdinalIgnoreCase);
                if (!checkoutOk)
                {
                    var checkout = await devBox.Exec("git", ["checkout", cleanTarget], ct: ct);
                    checkoutOk = checkout.ExitCode == 0;
                }

                var merge = await devBox.Exec("git", ["merge", "--no-ff", releaseBranch, "-m", $"Release {releaseBranch}"], ct: ct);
                merged = checkoutOk && merge.ExitCode == 0;
            }

            await RestoreWorkspaceProjectsAsync(devBox, targetWorktree?.WorktreeId, ct);

            if (!string.IsNullOrWhiteSpace(releaseCommitSha))
            {
                var remotes = await devBox.Exec("git", ["remote"], ct: ct);
                if (remotes.ExitCode == 0 && !string.IsNullOrWhiteSpace(remotes.Stdout))
                {
                    var headResult = await devBox.Exec("git", ["rev-parse", "HEAD"], ct: ct);
                    var pushSha = headResult.ExitCode == 0 && !string.IsNullOrWhiteSpace(headResult.Stdout)
                        ? headResult.Stdout.Trim()
                        : releaseCommitSha.Trim();
                    await devBox.GitPush(cleanTarget, pushSha, ct: ct);
                    pushed = true;
                }
            }

            return new QaReleaseMergeResult(
                merged,
                pushed,
                pushed
                    ? $"Merged and pushed {releaseBranch} -> {cleanTarget}."
                    : merged
                        ? $"Merged {releaseBranch} -> {cleanTarget} locally."
                        : $"Published release approval for {releaseBranch} -> {cleanTarget}.");
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Log.LogDebug(error, "Optional DevBox merge/push step completed with notice for '{ReleaseBranch}'.", releaseBranch);
            return new QaReleaseMergeResult(merged, pushed, $"Approved {releaseBranch} -> {cleanTarget}.");
        }
    }

    private static async Task RestoreWorkspaceProjectsAsync(IDevBox devBox, string? worktreeId, CancellationToken ct)
    {
        try
        {
            var rootEntries = await devBox.ListFiles(".", worktreeId, ct);
            var hasNugetConfig = rootEntries.Any(static f => string.Equals(f.Trim(), "NuGet.config", StringComparison.OrdinalIgnoreCase));
            foreach (var entry in rootEntries)
            {
                if (!entry.EndsWith('/'))
                {
                    continue;
                }

                var subDir = entry.TrimEnd('/');
                if (subDir.StartsWith('.') || string.Equals(subDir, "bin", StringComparison.OrdinalIgnoreCase) || string.Equals(subDir, "obj", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var subEntries = await devBox.ListFiles(subDir, worktreeId, ct);
                foreach (var subFile in subEntries)
                {
                    if (!subFile.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    string[] restoreArgs = hasNugetConfig
                        ? ["restore", subFile, "--configfile", "NuGet.config", "--nologo"]
                        : ["restore", subFile, "--nologo"];
                    _ = await devBox.Exec("dotnet", restoreArgs, worktreeId: worktreeId, ct: ct);
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogDebug(ex, "Workspace project restore after release merge skipped.");
        }
    }

    public static async Task<QaConversationReply> AskQaAgentAsync(
        IBrain brain,
        INeuronContext context,
        string? milestoneSlug,
        string? devBoxId,
        int passedScenarios,
        int errorSpans,
        string? releaseBranch,
        string prompt,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(brain);
        ArgumentNullException.ThrowIfNull(context);

        var trimmedPrompt = string.IsNullOrWhiteSpace(prompt)
            ? "Summarize current verification and OTel health."
            : prompt.Trim();

        var convId = ConversationId.Parse(QaConversationId(milestoneSlug));
        var convKey = IConversation.KeyOf(convId);
        var replyText = await BuildQaReplyTextAsync(brain, context, milestoneSlug, devBoxId, passedScenarios, errorSpans, releaseBranch, trimmedPrompt, ct);

        if (OptionalNeuron<IConversation>(brain, context, convKey) is { } conversation)
        {
            try
            {
                var userEntry = await conversation.PostUserMessage(trimmedPrompt, ct: ct);
                await conversation.PostReply("qa", replyText, ct: ct);
                await brain.Publish(new ExperienceRequestRouted(convId, userEntry.Id, "qa", trimmedPrompt), ct);
                var view = await conversation.Read();
                var projected = view.Entries
                    .OfType<Said>()
                    .Select(static s => new ThreadMessage(
                        s.Id.Value,
                        s.By is Participant.Human ? "user" : "assistant",
                        s.Text,
                        "completed")
                    {
                        Sender = s.By is Participant.Assistant a ? new SenderIdentity(a.AgentId, a.AgentId, SenderKind.Agent) : null,
                    })
                    .ToArray();
                return new QaConversationReply(projected, replyText);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                Log.LogDebug(error, "Falling back to direct thread projection for @qa chat.");
            }
        }

        var now = context.Time.GetUtcNow().ToUnixTimeMilliseconds();
        return new QaConversationReply(
            [
                new ThreadMessage($"qa-u-{now}", "user", trimmedPrompt, "completed"),
                new ThreadMessage($"qa-a-{now}", "assistant", replyText, "completed")
                {
                    Sender = new SenderIdentity("qa", "@qa", SenderKind.Agent),
                },
            ],
            replyText);
    }

    private static async Task<string> BuildQaReplyTextAsync(
        IBrain brain,
        INeuronContext context,
        string? milestoneSlug,
        string? devBoxId,
        int passedScenarios,
        int errorSpans,
        string? releaseBranch,
        string prompt,
        CancellationToken ct)
    {
        var scope = string.IsNullOrWhiteSpace(milestoneSlug) ? "active milestone" : milestoneSlug;
        var branchLabel = string.IsNullOrWhiteSpace(releaseBranch) ? "pending release branch" : releaseBranch;
        var liveTraces = await ReadAspireTelemetryAsync(brain, context, devBoxId, ct);
        var linearNote = string.Empty;

        if (OptionalNeuron<ILinearTeam>(brain, context, SweExperienceDefaults.DefaultLinearTeam) is { } team)
        {
            try
            {
                var teamState = await team.State(ct);
                var openQaBugs = teamState.Issues.Count(i =>
                    i.Labels.Contains("qa", StringComparer.OrdinalIgnoreCase)
                    && !string.Equals(i.Status, "Done", StringComparison.OrdinalIgnoreCase));
                if (openQaBugs > 0)
                {
                    linearNote = $" Open QA regression issues: {openQaBugs}.";
                }
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                Log.LogDebug(error, "Linear team state unavailable while summarizing @qa status.");
            }
        }

        var traceSummary = liveTraces.Length > 0
            ? $" Inspected {liveTraces.Length} live Aspire span(s)."
            : string.Empty;

        return $"@qa ({scope} · {branchLabel}): {passedScenarios} scenario(s) passed, {errorSpans} error OTel span(s).{traceSummary}{linearNote} Re: \"{prompt}\"";
    }

    private static T? OptionalNeuron<T>(IBrain brain, INeuronContext context, string key) where T : class
    {
        try
        {
            var type = DefaultNeuronTypeAttribute.Of(typeof(T));
            return type is not null && context.ClassOf(type) is not null ? brain.Get<T>(key) : null;
        }
        catch (InvalidOperationException error)
        {
            Log.LogDebug(error, "Optional neuron lookup skipped in unattached context.");
            return null;
        }
    }

    private static string SanitizeSlug(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        var chars = raw.Trim().ToLowerInvariant()
            .Select(static c => char.IsAsciiLetterOrDigit(c) ? c : '-')
            .ToArray();
        return new string(chars).Trim('-');
    }
}
