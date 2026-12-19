using DigitalBrain;
using DigitalBrain.Rules;
using DigitalBrain.Units;
using IntoChat.OS.Modules.Apps.Rules;
using IntoChat.OS.Modules.Apps.Signals;
using Microsoft.Extensions.Options;
using PresentationCollaborator = IntoChat.OS.Modules.Apps.Presentations.AppPresentation;

namespace IntoChat.OS.Modules.Apps;

internal sealed class AppBuildService(
    TimeProvider clock,
    IOptions<AppsOptions> options,
    Func<AppState> readState,
    Func<string> appName,
    Func<string> fullKey,
    Func<string, Rule[], Task> checkRules,
    Func<AppState, Task> persist,
    Func<AppState, Task> store,
    Func<AppState, Signal, Task> saveOne,
    Func<AppState, Signal, Signal, Task> saveTwo,
    Func<Signal, Task> publishEphemeral,
    Func<Task<AppSnapshot>> snapshot)
{
    private static readonly string[] LiveStates = ["working", "reading", "searching", "accepted"];

    public async Task<AppSnapshot> BeginBuildAsync(string? instruction)
    {
        var state = readState();
        await checkRules("BeginBuild", [new AppExists(appName(), state.Manifest), new BuilderIsIdle(state.Status, state.BuildStartedAt, TimeSpan.FromSeconds(options.Value.BuildFreshForSeconds), clock.GetUtcNow())]).ConfigureAwait(true);
        var next = state.Clone();
        next.Status = AppStatus.Building;
        next.BuildAttempt = Guid.NewGuid();
        next.BuildStartedAt = clock.GetUtcNow();
        next.BuildFlowId = $"{appName()}-{next.BuildAttempt:N}";
        next.Activity = string.IsNullOrWhiteSpace(instruction) ? ["build started"] : ["build started: " + instruction.Trim()];
        await persist(next).ConfigureAwait(true);
        return await snapshot().ConfigureAwait(true);
    }

    public Task InterruptAsync()
    {
        var state = readState();
        if (state.Manifest is null || state.LastActivity is not { State: var activityState } retained || !LiveStates.Contains(activityState, StringComparer.Ordinal))
        {
            return Task.CompletedTask;
        }
        var next = state.Clone();
        next.ActivitySequence++;
        var interrupted = retained with { State = "attention", Detail = "interrupted" };
        next.LastActivity = interrupted;
        var presentation = PresentationCollaborator.ApplyActivity(next, fullKey(), "attention");
        return presentation is null ? saveOne(next, interrupted) : saveTwo(next, interrupted, presentation);
    }

    public async Task ProgressAsync(string state, string detail)
    {
        var current = readState();
        if (current.Manifest is null) { return; }
        await checkRules("Progress", [new ActivityStateIsKnown(state ?? string.Empty)]).ConfigureAwait(true);
        var trimmed = (detail ?? string.Empty).Trim();
        var next = current.Clone();
        if (next.Status == AppStatus.Building && trimmed.Length > 0 && next.Activity.LastOrDefault() != trimmed)
        {
            next.Activity = [.. next.Activity.TakeLast(AppNeuron.MaxActivity - 1), trimmed];
        }
        var activity = new Signals.AppActivity(appName(), state!, trimmed);
        next.ActivitySequence++;
        next.LastActivity = activity;
        var presentation = PresentationCollaborator.ApplyActivity(next, fullKey(), state!);
        await store(next).ConfigureAwait(true);
        await publishEphemeral(activity).ConfigureAwait(true);
        if (presentation is not null) { await publishEphemeral(presentation).ConfigureAwait(true); }
    }

    public async Task<AppSnapshot> CompleteUnitBuildAsync(Guid attempt, string hash, InstallStatus status, string sentence)
    {
        var state = readState();
        if (state.Status != AppStatus.Building || attempt != state.BuildAttempt) { return await snapshot().ConfigureAwait(true); }
        var next = state.Clone();
        if (status is InstallStatus.Installed or InstallStatus.Updated or InstallStatus.Unchanged)
        {
            next.Status = AppStatus.Live;
            next.Refused = null;
            next.Activity = [.. next.Activity.TakeLast(AppNeuron.MaxActivity - 1), $"build finished: synapse unit {hash}"];
        }
        else
        {
            var line = $"waiting for approval: {sentence}";
            if (next.Activity.LastOrDefault() == line) { return await snapshot().ConfigureAwait(true); }
            next.Activity = [.. next.Activity.TakeLast(AppNeuron.MaxActivity - 1), line];
        }
        await persist(next).ConfigureAwait(true);
        return await snapshot().ConfigureAwait(true);
    }

    public async Task<AppSnapshot> CompleteBuildAsync(Guid attempt, Dictionary<string, string>? files, string? error, AppManifest? manifest)
    {
        _ = files;
        _ = manifest;
        var state = readState();
        if (state.Status != AppStatus.Building || attempt != state.BuildAttempt) { return await snapshot().ConfigureAwait(true); }
        var next = state.Clone();
        next.Status = AppStatus.Failed;
        next.Activity = [.. next.Activity.TakeLast(AppNeuron.MaxActivity - 1), "build failed: " + (error ?? "the legacy file builder is retired; units use CompleteUnitBuild")];
        await persist(next).ConfigureAwait(true);
        return await snapshot().ConfigureAwait(true);
    }
}
