using DigitalBrain.Kernel;
using DigitalBrain.Testing;
using DigitalBrain.Testing.Bdd;
using IntoChat.OS.Apps.Creator;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Flutter.Conversations;

namespace IntoChat.OS.SkillVerifier;

internal static class SkillScenarioAssertions
{
    public static void Register(
        InMemoryFeatureRunner runner,
        string scriptId,
        string csharpSource,
        BehaviorCapabilities capabilities)
    {
        _ = runner.RegisterThen(
            @"conversation ""(.*)"" has an assistant reply containing ""(.*)""",
            (ctx, args, token) => AssertConversationReplyAsync(ctx, args[0], args[1], token));
        _ = runner.RegisterThen(
            @"memory scope ""(.*)"" contains owner rule ""(.*)""",
            (ctx, args, token) => AssertOwnerRuleAsync(ctx, args[0], args[1], token));
        _ = runner.RegisterThen(
            @"signal ""(.*)"" is journaled",
            (ctx, args, token) => AssertSignalJournaledAsync(ctx, args[0], token));
        _ = runner.RegisterThen(
            @"memory contains episode ""(.*)""",
            (ctx, args, token) => AssertMemoryEpisodeAsync(ctx, args[0], token));
        _ = runner.RegisterThen(
            @"memory contains fact ""(.*)""",
            (ctx, args, token) => AssertMemoryFactAsync(ctx, args[0], token));
        RegisterScriptAssertions(runner, scriptId, csharpSource, capabilities);
    }

    private static void RegisterScriptAssertions(
        InMemoryFeatureRunner runner,
        string scriptId,
        string csharpSource,
        BehaviorCapabilities capabilities)
    {
        RegisterScriptValidityAssertions(runner, scriptId, capabilities);
        RegisterScriptUiAssertions(runner, scriptId, csharpSource);
    }

    private static void RegisterScriptValidityAssertions(InMemoryFeatureRunner runner, string scriptId, BehaviorCapabilities capabilities)
    {
        _ = runner.RegisterThen(@"script is valid", (_, _, _) =>
            !capabilities.IsValid ? throw new BddAssertionException(string.Join("; ", capabilities.ValidationErrors)) : Task.CompletedTask);

        _ = runner.RegisterThen(@"script subscribes to ""(.*)""", (_, args, _) =>
        {
            if (!capabilities.SubscribedSignals.Contains(args[0], StringComparer.OrdinalIgnoreCase))
            {
                throw new BddAssertionException($"Expected script '{scriptId}' to subscribe to \"{args[0]}\", but subscribed signals were [{string.Join(", ", capabilities.SubscribedSignals)}].");
            }

            return Task.CompletedTask;
        });
    }

    private static void RegisterScriptUiAssertions(InMemoryFeatureRunner runner, string scriptId, string csharpSource)
    {
        _ = runner.RegisterThen(@"script follows UI Kit conventions", (_, _, _) =>
        {
            var violations = CreatorBehaviorVerifier.InspectUiKitConventions(csharpSource);
            return violations.Length > 0 ? throw new BddAssertionException(string.Join(" ", violations)) : Task.CompletedTask;
        });

        _ = runner.RegisterThen(@"script uses UI Kit control ""(.*)""", (_, args, _) =>
        {
            var expected = args[0].Trim();
            var detected = CreatorBehaviorVerifier.DetectUiKitControls(csharpSource);
            if (!detected.Contains(expected, StringComparer.OrdinalIgnoreCase) && !csharpSource.Contains(expected, StringComparison.Ordinal))
            {
                throw new BddAssertionException($"Expected script '{scriptId}' to use UI Kit control \"{expected}\", but detected controls were [{string.Join(", ", detected)}].");
            }

            return Task.CompletedTask;
        });
    }

    private static async Task AssertOwnerRuleAsync(TestOsBddContext ctx, string scope, string expectedRule, CancellationToken token)
    {
        MemoryRecallPack? lastPack = null;
        var matched = await WaitUntilOrSettledAsync(ctx, async () =>
        {
            using (SkillScenarioSteps.EnterOwner(ctx))
            {
                lastPack = await ctx.Brain.Get<IMemory>().RecallPack("owner rules", activeScope: scope, limit: 10).ConfigureAwait(false);
            }

            return lastPack.OwnerRules.Any(r => r.Body.Contains(expectedRule, StringComparison.Ordinal));
        }, token).ConfigureAwait(false);

        if (!matched)
        {
            var bodies = lastPack is null || lastPack.OwnerRules.Length == 0 ? "(none)" : string.Join(", ", lastPack.OwnerRules.Select(static r => r.Body));
            throw new BddAssertionException($"Expected memory scope \"{scope}\" to contain owner rule \"{expectedRule}\", but owner rules were: [{bodies}].");
        }
    }

    private static async Task AssertConversationReplyAsync(TestOsBddContext ctx, string convName, string expectedText, CancellationToken token)
    {
        var convKey = SkillScenarioSteps.NormalizeConversationKey(convName);
        ConversationState? lastState = null;
        var matched = await WaitUntilOrSettledAsync(ctx, async () =>
        {
            using (SkillScenarioSteps.EnterOwner(ctx))
            {
                lastState = await ctx.Brain.Get<IConversation>(convKey).State(token).ConfigureAwait(false);
            }

            return lastState.Entries.OfType<Said>().Any(e => !e.Deleted && e.By is Participant.Assistant && e.Text.Contains(expectedText, StringComparison.Ordinal));
        }, token).ConfigureAwait(false);

        if (!matched)
        {
            var replies = lastState?.Entries.OfType<Said>().Where(e => e.By is Participant.Assistant).Select(e => e.Text).ToArray() ?? [];
            var actual = replies.Length == 0 ? "(none)" : string.Join(" | ", replies);
            throw new BddAssertionException($"Expected conversation \"{convName}\" to contain an assistant reply with \"{expectedText}\", but observed: [{actual}].");
        }
    }

    private static async Task AssertSignalJournaledAsync(TestOsBddContext ctx, string signalAlias, CancellationToken token)
    {
        IReadOnlyList<JournaledSignal> lastSignals = [];
        var matched = await WaitUntilOrSettledAsync(ctx, async () =>
        {
            lastSignals = await ctx.ReadJournaledSignalsAsync(ct: token).ConfigureAwait(false);
            return lastSignals.Any(entry => TestOsBddContext.SignalMatches(entry.Signal, signalAlias));
        }, token).ConfigureAwait(false);

        if (!matched)
        {
            var observed = lastSignals.Count == 0 ? "(none)" : string.Join(", ", lastSignals.Select(static s => TestOsBddContext.SignalAliasOf(s.Signal)).Distinct(StringComparer.Ordinal));
            throw new BddAssertionException($"Expected signal \"{signalAlias}\" to be journaled, but observed signals were: [{observed}].");
        }
    }

    private static async Task AssertMemoryEpisodeAsync(TestOsBddContext ctx, string expected, CancellationToken token)
    {
        MemorySnapshot? lastSnap = null;
        var matched = await WaitUntilOrSettledAsync(ctx, async () =>
        {
            using (SkillScenarioSteps.EnterOwner(ctx))
            {
                lastSnap = await ctx.Brain.Get<IMemory>().Read().ConfigureAwait(false);
            }

            return lastSnap.Episodes.Any(e => e.Summary.Contains(expected, StringComparison.Ordinal));
        }, token).ConfigureAwait(false);

        if (!matched)
        {
            var summaries = lastSnap is null || lastSnap.Episodes.Length == 0 ? "(none)" : string.Join(", ", lastSnap.Episodes.Select(static e => e.Summary));
            throw new BddAssertionException($"Expected memory to contain episode \"{expected}\", but episodes were: [{summaries}].");
        }
    }

    private static async Task AssertMemoryFactAsync(TestOsBddContext ctx, string expected, CancellationToken token)
    {
        MemorySnapshot? lastSnap = null;
        var matched = await WaitUntilOrSettledAsync(ctx, async () =>
        {
            using (SkillScenarioSteps.EnterOwner(ctx))
            {
                lastSnap = await ctx.Brain.Get<IMemory>().Read().ConfigureAwait(false);
            }

            return lastSnap.Facts.Any(f => f.Text.Contains(expected, StringComparison.Ordinal));
        }, token).ConfigureAwait(false);

        if (!matched)
        {
            var facts = lastSnap is null || lastSnap.Facts.Length == 0 ? "(none)" : string.Join(", ", lastSnap.Facts.Select(static f => f.Text));
            throw new BddAssertionException($"Expected memory to contain fact \"{expected}\", but facts were: [{facts}].");
        }
    }

    internal static Task<bool> WaitUntilOrSettledAsync(
        TestOsBddContext ctx,
        Func<Task<bool>> predicate,
        CancellationToken ct,
        TimeProvider? timeProvider = null)
        => SkillScenarioPoller.WaitUntilOrSettledAsync(ctx, predicate, ct, timeProvider);
}
