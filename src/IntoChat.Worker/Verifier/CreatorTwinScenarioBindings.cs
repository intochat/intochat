using System.Globalization;
using DigitalBrain;
using IntoChat.SkillVerifier.Testing.Bdd;
using IntoChat.Modules.Google.Gmail;
using IntoChat.Modules.Microsoft.GitHub;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.SkillVerifier;

internal static class CreatorTwinScenarioBindings
{
    internal sealed partial record ScenarioTriggerPrOpened(string PrKey, string EventId) : Signal;
    internal sealed partial record ScenarioTriggerGmailWakeup(string Mailbox, string HistoryId) : Signal;

    internal static void RegisterDomainTwinSteps(
        InMemoryFeatureRunner runner,
        string scriptId,
        string csharpSource,
        ILogger? logger = null)
    {
        var log = logger ?? NullLogger.Instance;
        _ = runner.ConfigureTestOS(static options => options.Services = new ScenarioIsolatedServiceProvider(options.Services));
        RegisterGitHubSteps(runner, scriptId, csharpSource, log);
        RegisterGmailSteps(runner, scriptId, csharpSource);
    }

    private static void RegisterGitHubSteps(InMemoryFeatureRunner runner, string scriptId, string csharpSource, ILogger log)
    {
        runner.RegisterGiven(
            @"GitHub pull request ""(.*)"" exists titled ""(.*)"" with C# file ""(.*)"":?",
            async (ctx, args, token) =>
            {
                var fileCode = ctx.Items.TryGetValue("__last_docstring__", out var ds) && ds is string s ? s : string.Empty;
                await CreatorTwinSeeding.SeedPrAsync(ctx, scriptId, csharpSource, args[0].Trim(), args[1], args[2].Trim(), fileCode, log, token).ConfigureAwait(false);
            });

        runner.RegisterGiven(
            @"GitHub pull request ""(.*)"" exists titled ""(.*)"" with file ""(.*)"" containing ""(.*)""",
            (ctx, args, token) => CreatorTwinSeeding.SeedPrAsync(ctx, scriptId, csharpSource, args[0].Trim(), args[1], args[2].Trim(), args[3], log, token));

        runner.RegisterWhen(
            @"GitHub pull request ""(.*)"" is opened with event ""(.*)""",
            (ctx, args, token) => OpenPullRequestAsync(ctx, scriptId, csharpSource, args[0].Trim(), args[1].Trim(), token));

        runner.RegisterThen(
            @"GitHub pull request ""(.*)"" has review verdict ""(.*)"" containing ""(.*)""",
            (ctx, args, token) => AssertPullRequestReviewAsync(ctx, args[0].Trim(), Enum.Parse<GitHubReviewVerdict>(args[1].Trim(), true), args[2], token));
    }

    private static void RegisterGmailSteps(InMemoryFeatureRunner runner, string scriptId, string csharpSource)
    {
        runner.RegisterGiven(
            @"Gmail mailbox ""(.*)"" is connected",
            (ctx, args, token) => CreatorTwinSeeding.SeedGmailMailboxAsync(ctx, scriptId, csharpSource, args[0].Trim(), token));

        runner.RegisterWhen(
            @"Gmail mailbox ""(.*)"" receives mail wakeup ""(.*)""",
            (ctx, args, token) => WakeGmailMailboxAsync(ctx, scriptId, csharpSource, args[0].Trim().ToLowerInvariant(), args[1].Trim(), token));

        runner.RegisterThen(
            @"Gmail mailbox ""(.*)"" has (\d+) created drafts",
            (ctx, args, token) => AssertGmailDraftCountAsync(ctx, args[0].Trim().ToLowerInvariant(), int.Parse(args[1], CultureInfo.InvariantCulture), token));
    }

    private static async Task OpenPullRequestAsync(TestOsBddContext ctx, string scriptId, string csharpSource, string prKey, string eventId, CancellationToken token)
    {
        await SkillScenarioSteps.EnsureBehaviorsMountedAsync(ctx, scriptId, csharpSource, includeCompanionDefaults: false, token).ConfigureAwait(false);
        using (SkillScenarioSteps.EnterOwner(ctx))
        {
            _ = await ctx.Brain.Get<IGitHubPullRequest>(prKey).State(token).ConfigureAwait(false);
            await ctx.Brain.Publish(new ScenarioTriggerPrOpened(prKey, eventId), token).ConfigureAwait(false);
        }

        await ctx.IdleAsync().ConfigureAwait(false);
    }

    private static async Task AssertPullRequestReviewAsync(
        TestOsBddContext ctx,
        string prKey,
        GitHubReviewVerdict expectedVerdict,
        string expectedText,
        CancellationToken token)
    {
        GitHubPrState? lastState = null;
        var matched = await SkillScenarioAssertions.WaitUntilOrSettledAsync(ctx, async () =>
        {
            using (SkillScenarioSteps.EnterOwner(ctx))
            {
                lastState = await ctx.Brain.Get<IGitHubPullRequest>(prKey).State(token).ConfigureAwait(false);
            }

            var twinState = CreatorTwinSeeding.GetOrInitTwinScenarioState(ctx);
            var inlineMatch = twinState.InlineComments.TryGetValue(prKey, out var inlines)
                && inlines.Any(c => c.Body.Contains(expectedText, StringComparison.Ordinal));
            return lastState.Reviews.Any(r => r.Verdict == expectedVerdict && (r.Body.Contains(expectedText, StringComparison.Ordinal) || inlineMatch));
        }, token).ConfigureAwait(false);

        if (!matched)
        {
            throw new BddAssertionException(FormatReviewMismatch(ctx, prKey, expectedVerdict, expectedText, lastState));
        }
    }

    private static string FormatReviewMismatch(
        TestOsBddContext ctx,
        string prKey,
        GitHubReviewVerdict expectedVerdict,
        string expectedText,
        GitHubPrState? lastState)
    {
        var twinState = CreatorTwinSeeding.GetOrInitTwinScenarioState(ctx);
        var inlines = twinState.InlineComments.TryGetValue(prKey, out var inl) && inl.Length > 0
            ? string.Join(" ; ", inl.Select(static c => $"{c.Path}:{c.Line}={c.Body}"))
            : "(no inlines)";
        var observed = lastState is null || lastState.Reviews.Length == 0
            ? "(no reviews)"
            : string.Join(" | ", lastState.Reviews.Select(static r => $"{r.Verdict}: {r.Body}"));
        return $"Expected PR '{prKey}' to have '{expectedVerdict}' review containing \"{expectedText}\", but observed: [{observed}] inlines: [{inlines}].";
    }

    private static async Task WakeGmailMailboxAsync(
        TestOsBddContext ctx,
        string scriptId,
        string csharpSource,
        string mailbox,
        string historyId,
        CancellationToken token)
    {
        await SkillScenarioSteps.EnsureBehaviorsMountedAsync(ctx, scriptId, csharpSource, includeCompanionDefaults: false, token).ConfigureAwait(false);
        using (SkillScenarioSteps.EnterOwner(ctx))
        {
            _ = await ctx.Brain.Get<IGmail>(mailbox).Tools(token).ConfigureAwait(false);
            await ctx.Brain.Publish(new ScenarioTriggerGmailWakeup(mailbox, historyId), token).ConfigureAwait(false);
        }

        await ctx.IdleAsync().ConfigureAwait(false);
    }

    private static async Task AssertGmailDraftCountAsync(TestOsBddContext ctx, string mailbox, int expectedCount, CancellationToken token)
    {
        var twinState = CreatorTwinSeeding.GetOrInitTwinScenarioState(ctx);
        var matched = await SkillScenarioAssertions.WaitUntilOrSettledAsync(
            ctx,
            () => Task.FromResult(twinState.GetDraftCount(mailbox) == expectedCount),
            token).ConfigureAwait(false);
        if (!matched)
        {
            throw new BddAssertionException($"Expected Gmail mailbox '{mailbox}' to have {expectedCount} created drafts, but observed {twinState.GetDraftCount(mailbox)}.");
        }
    }
}
