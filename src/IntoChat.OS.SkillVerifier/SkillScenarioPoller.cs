using System.Diagnostics;
using DigitalBrain.Testing;
using DigitalBrain.Testing.Bdd;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Scripts;

namespace IntoChat.OS.SkillVerifier;

internal static class SkillScenarioPoller
{
    internal static async Task<bool> WaitUntilOrSettledAsync(TestOsBddContext ctx, Func<Task<bool>> predicate, CancellationToken ct, TimeProvider? timeProvider = null)
    {
        var totalWatch = Stopwatch.StartNew();
        var quietWatch = Stopwatch.StartNew();
        var state = (-1, -1L);
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(15), timeProvider ?? TimeProvider.System);
        while (totalWatch.Elapsed < TimeSpan.FromSeconds(10))
        {
            if (await PollStepAsync(ctx, predicate).ConfigureAwait(false))
            {
                return true;
            }

            if (await AdvanceOrThrowIfSettledAsync(ctx, state, quietWatch, ct).ConfigureAwait(false) is not { } next)
            {
                return false;
            }

            state = next;
            if (!await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
            {
                break;
            }
        }

        return await PollStepAsync(ctx, predicate).ConfigureAwait(false);
    }

    private static async Task<bool> PollStepAsync(TestOsBddContext ctx, Func<Task<bool>> predicate)
    {
        await ctx.IdleAsync().ConfigureAwait(false);
        return await predicate().ConfigureAwait(false);
    }

    private static async Task<(int Signals, long Processed)?> AdvanceOrThrowIfSettledAsync(
        TestOsBddContext ctx,
        (int Signals, long Processed) previous,
        Stopwatch quietWatch,
        CancellationToken ct)
    {
        var current = await InspectBehaviorsAsync(ctx, ct).ConfigureAwait(false);
        if (current != previous)
        {
            quietWatch.Restart();
            return current;
        }

        return quietWatch.Elapsed >= TimeSpan.FromMilliseconds(5000) ? null : current;
    }

    private static async Task<(int Signals, long Processed)> InspectBehaviorsAsync(TestOsBddContext ctx, CancellationToken ct)
    {
        BehaviorScriptManifest[] mounted;
        using (SkillScenarioSteps.EnterOwner(ctx))
        {
            mounted = await ctx.Brain.Get<IBehaviorHost>(IBehaviorHost.DefaultKey).ListMounted(ct).ConfigureAwait(false);
        }

        var faulted = mounted.FirstOrDefault(static m => m.Status == BehaviorMountStatus.Faulted);
        if (faulted is not null)
        {
            throw new BddAssertionException($"Mounted behavior '{faulted.ScriptId}' faulted: {faulted.LastError ?? "unknown error"}");
        }

        var signalCount = (await ctx.ReadJournaledSignalsAsync(ct: ct).ConfigureAwait(false)).Count;
        return (signalCount, mounted.Sum(static m => m.ProcessedCount));
    }
}
