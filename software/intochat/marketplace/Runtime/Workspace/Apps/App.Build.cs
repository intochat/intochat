using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Sandbox.Signals;
using IntoChat.Software.Marketplace.Runtime.Workspace.Apps;
using IntoChat.Sdk.Sandbox.Host;
using IntoChat.Sdk.Sandbox.Install;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Signals;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Apps;

internal sealed partial class App
{
    private static readonly string[] LiveBuildStates = ["working", "reading", "searching", "accepted"];

    public Task<Guid> CurrentBuildAttempt() => Task.FromResult(State.BuildAttempt);
    internal string BuildFlowKey(Guid attempt) => $"{Name()}-{attempt:N}";
    internal Task<string?> BuildFlow() => Task.FromResult(State.BuildFlowId);

    public async Task<AppSnapshot> BeginBuild(string? instruction)
    {
        await this.Check("BeginBuild",
            new AppExists(Name(), State.Manifest),
            new BuilderIsIdle(State.Status, State.BuildStartedAt, TimeSpan.FromSeconds(options.Value.BuildFreshForSeconds), clock.GetUtcNow())).ConfigureAwait(true);
        var next = State.Clone();
        next.Status = AppStatus.Building;
        next.BuildAttempt = Guid.NewGuid();
        next.BuildStartedAt = clock.GetUtcNow();
        next.BuildFlowId = $"{Name()}-{next.BuildAttempt:N}";
        next.Activity = string.IsNullOrWhiteSpace(instruction) ? ["build started"] : ["build started: " + instruction.Trim()];
        await Persist(next).ConfigureAwait(true);
        return await Snapshot().ConfigureAwait(true);
    }

    private Task InterruptAsync()
    {
        if (State.Manifest is null || State.LastActivity is not { State: var activityState } retained || !LiveBuildStates.Contains(activityState, StringComparer.Ordinal))
        {
            return Task.CompletedTask;
        }
        var next = State.Clone();
        next.ActivitySequence++;
        var interrupted = retained with { State = "attention", Detail = "interrupted" };
        next.LastActivity = interrupted;
        var presentation = ApplyActivity(next, Key, "attention");
        return presentation is null ? Save(next, interrupted) : Save(next, interrupted, presentation);
    }

    internal async Task Progress(string state, string detail)
    {
        if (State.Manifest is null) { return; }
        await this.Check("Progress", new ActivityStateIsKnown(state ?? string.Empty)).ConfigureAwait(true);
        var trimmed = (detail ?? string.Empty).Trim();
        var next = State.Clone();
        if (next.Status == AppStatus.Building && trimmed.Length > 0 && next.Activity.LastOrDefault() != trimmed)
        {
            next.Activity = [.. next.Activity.TakeLast(MaxActivity - 1), trimmed];
        }
        var activity = new IntoChat.Sdk.Sandbox.Signals.AppActivity(Name(), state!, trimmed);
        next.ActivitySequence++;
        next.LastActivity = activity;
        var presentation = ApplyActivity(next, Key, state!);
        await Store(next).ConfigureAwait(true);
        await EmitEphemeral(activity).ConfigureAwait(true);
        if (presentation is not null) { await EmitEphemeral(presentation).ConfigureAwait(true); }
    }

    public async Task<AppSnapshot> CompleteUnitBuild(Guid attempt, string hash, InstallStatus status, string sentence)
    {
        if (State.Status != AppStatus.Building || attempt != State.BuildAttempt) { return await Snapshot().ConfigureAwait(true); }
        var next = State.Clone();
        if (status is InstallStatus.Installed or InstallStatus.Updated or InstallStatus.Unchanged)
        {
            next.Status = AppStatus.Live;
            next.Refused = null;
            next.Activity = [.. next.Activity.TakeLast(MaxActivity - 1), $"build finished: synapse unit {hash}"];
        }
        else
        {
            var line = $"waiting for approval: {sentence}";
            if (next.Activity.LastOrDefault() == line) { return await Snapshot().ConfigureAwait(true); }
            next.Activity = [.. next.Activity.TakeLast(MaxActivity - 1), line];
        }
        await Persist(next).ConfigureAwait(true);
        return await Snapshot().ConfigureAwait(true);
    }

    private static PresentationChanged? ApplyActivity(AppState next, string key, string state)
    {
        var running = state is "working" or "reading" or "searching" or "listening" ? "true" : "false";
        var attention = state == "attention" ? "true" : "false";
        var current = next.Presentation ?? new(next.ProgramRevision, 0, null, null, new(StringComparer.Ordinal));
        var board = new Dictionary<string, string>(current.Blackboard, StringComparer.Ordinal)
        {
            ["running"] = running,
            ["attention"] = attention,
        };
        if (board.Count == current.Blackboard.Count && board.All(pair => current.Blackboard.TryGetValue(pair.Key, out var held) && held == pair.Value))
        {
            return null;
        }
        next.Presentation = current with { Revision = checked(current.Revision + 1), Blackboard = board };
        return new(key, next.ProgramRevision, next.Presentation.Revision);
    }
}
