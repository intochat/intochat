using System.Text;
using IntoChat.OS.Access;
using IntoChat.OS.Contracts;
using IntoChat.OS.Invocation;
using IntoChat.OS.Neurons;
using IntoChat.CiRunners;
using IntoChat.OS.Modules.AI.Orchestration;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Session;
using IntoChat.OS.Modules.Linear;
using IntoChat.OS.Modules.Linear.Signals;
using IntoChat.SoftwareEngineering.Contracts;
using Microsoft.Extensions.Logging;

namespace IntoChat.SoftwareEngineering;

public sealed partial class EngineerScreen
{
    [On]
    public Task OnOrchestrationChanged(OrchestrationChanged? signal, CancellationToken ct = default)
        => signal is null ? Task.CompletedTask : RefreshWorkOnlyAsync(ct);

    private async Task RefreshWorkOnlyAsync(CancellationToken ct)
    {
        if (ResolveBrainId() is null) { return; }
        var next = await RefreshWorkAsync(State, ct);
        await Show(next);
    }

    [On]
    public Task OnLinearIssueCreated(LinearIssueCreated? signal, CancellationToken ct = default)
        => signal is null ? Task.CompletedTask : RefreshFromTwinsAsync(State, ct);

    [On]
    public Task OnLinearIssueTransitioned(LinearIssueTransitioned? signal, CancellationToken ct = default)
        => signal is null ? Task.CompletedTask : RefreshFromTwinsAsync(State, ct);

    [On]
    public Task OnCiPoolStateChanged(CiRunnerPoolStateChanged? signal, CancellationToken ct = default)
        => signal is null ? Task.CompletedTask : RefreshFromTwinsAsync(State, ct);

    [On]
    public Task OnCiJobStarted(CiJobStarted? signal, CancellationToken ct = default)
        => signal is null ? Task.CompletedTask : RefreshFromTwinsAsync(State, ct);

    [On]
    public Task OnCiJobCompleted(CiJobCompleted? signal, CancellationToken ct = default)
        => signal is null ? Task.CompletedTask : RefreshFromTwinsAsync(State, ct);

    [On]
    public async Task OnPauseCiRunners(EngineerPauseCiRunners command, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (TryResolveTwin<ICiRunnerPool>(ICiRunnerPool.DefaultKey) is { } pool)
        {
            var snap = await pool.Pause(command.Reason, ct);
            await Show(State with { CiRunnerSnapshot = snap, StatusBanner = "Paused self-hosted CI runner pool." });
            return;
        }
        await Show(State with { StatusBanner = "Self-hosted CI runner pool is not connected." });
    }

    [On]
    public async Task OnResumeCiRunners(EngineerResumeCiRunners command, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (TryResolveTwin<ICiRunnerPool>(ICiRunnerPool.DefaultKey) is { } pool)
        {
            var snap = await pool.Resume(ct);
            await Show(State with { CiRunnerSnapshot = snap, StatusBanner = "Resumed self-hosted CI runner pool." });
            return;
        }
        await Show(State with { StatusBanner = "Self-hosted CI runner pool is not connected." });
    }

    [On]
    public async Task OnUnlockCiRunners(EngineerUnlockCiRunners command, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (TryResolveTwin<ICiRunnerPool>(ICiRunnerPool.DefaultKey) is { } pool)
        {
            var unlocked = await pool.TriggerGuiUnlock(ct);
            await RefreshFromTwinsAsync(State with { StatusBanner = unlocked ? "Unlocked CI runner token via pin-vault." : "pin-vault GUI unlock did not complete." }, ct);
            return;
        }
        await Show(State with { StatusBanner = "Self-hosted CI runner pool is not connected." });
    }

    private async Task RefreshFromTwinsAsync(EngineerState seed, CancellationToken ct)
    {
        if (ResolveBrainId() is null) { await Show(seed); return; }
        var next = await RefreshLinearAsync(seed, ct);
        next = await RefreshWorkAsync(next, ct);
        next = await RefreshWorkspaceFilesAsync(next);
        next = await RefreshRepositoryAsync(next, ct);
        next = await RefreshCiPoolAsync(next, ct);
        await Show(next);
    }

    private async Task<EngineerState> RefreshLinearAsync(EngineerState next, CancellationToken ct)
    {
        if (TryResolveTwin<ILinearTeam>(SweExperienceDefaults.DefaultLinearTeam) is not { } team) { return next; }
        try
        {
            var teamState = await team.State(ct);
            if (teamState.Issues is not { Length: > 0 }) { return next; }
            var stories = teamState.Issues.Select(static i => new EngineerStoryItem(i.Identifier, i.Title, i.Status, i.Milestone, i.Assignee)).ToArray();
            var selected = stories.Any(s => string.Equals(s.Identifier, next.SelectedStoryId, StringComparison.OrdinalIgnoreCase)) ? next.SelectedStoryId : stories[0].Identifier;
            var milestone = !string.IsNullOrWhiteSpace(next.MilestoneSlug) ? next.MilestoneSlug : (stories.FirstOrDefault(s => !string.IsNullOrWhiteSpace(s.Milestone))?.Milestone ?? string.Empty);
            return next with { Stories = stories, SelectedStoryId = selected, MilestoneSlug = milestone };
        }
        catch (InvalidOperationException error)
        {
            _logger.LogDebug(error, "Linear team twin '{Team}' not populated in standalone host.", SweExperienceDefaults.DefaultLinearTeam);
            return next;
        }
    }

    private async Task<EngineerState> RefreshWorkAsync(EngineerState next, CancellationToken ct)
    {
        if (TryResolveTwin<IOrchestrator>(IOrchestrator.IndexKey) is not { } orch) { return next; }
        try
        {
            var sweRuns = (await orch.Active(includeRecentTerminal: true, ct)).Where(static w => w.Owner.StartsWith("swe:", StringComparison.OrdinalIgnoreCase))
                .Select(static w => new EngineerWorkItem(w.Id, w.Owner, w.Key, w.Title, w.Phase.ToString().ToLowerInvariant(), w.DoneSteps, w.TotalSteps, w.Error)).ToArray();
            var qaRun = sweRuns.LastOrDefault(static r => string.Equals(r.Owner, "swe:qa", StringComparison.OrdinalIgnoreCase));
            var releaseBranch = qaRun is not null && string.Equals(qaRun.Phase, "completed", StringComparison.OrdinalIgnoreCase) ? $"release/{qaRun.Key}" : next.ReleaseBranch;
            var qaErrors = qaRun is not null && string.Equals(qaRun.Phase, "failed", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
            return next with { WorkRuns = sweRuns, MilestoneSlug = string.IsNullOrWhiteSpace(next.MilestoneSlug) && qaRun is not null ? qaRun.Key : next.MilestoneSlug, ReleaseBranch = releaseBranch, OTelErrorSpans = qaRun is not null ? qaErrors : next.OTelErrorSpans };
        }
        catch (InvalidOperationException error)
        {
            _logger.LogDebug(error, "IOrchestrator twin unavailable in standalone host.");
            return next;
        }
    }

    private async Task<EngineerState> RefreshWorkspaceFilesAsync(EngineerState next)
    {
        if (TryResolveTwin<IWorkspaceFiles>(WorkspaceFilesDefaults.Key) is not { } files) { return next; }
        try
        {
            if (!string.IsNullOrWhiteSpace(next.SelectedStoryId) && await files.Read($"/work/specs/{next.SelectedStoryId}.md") is { Length: > 0 } specBytes)
            {
                next = next with { SpecPreview = Encoding.UTF8.GetString(specBytes) };
            }
            if (!string.IsNullOrWhiteSpace(next.MilestoneSlug) && await files.Read($"/work/arch/{next.MilestoneSlug}.markdraw") is { Length: > 0 } archBytes)
            {
                next = next with { ArchitecturePreview = Encoding.UTF8.GetString(archBytes) };
            }
        }
        catch (InvalidOperationException error)
        {
            _logger.LogDebug(error, "WorkspaceFiles twin unavailable in standalone host.");
        }
        return next;
    }

    private async Task<EngineerState> RefreshRepositoryAsync(EngineerState next, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(next.Repository) || TryResolveTwin<ICodebaseSession>(ICodebaseSession.DefaultKey) is not { } codebase) { return next; }
        try
        {
            var info = await codebase.State(ct);
            return !string.IsNullOrWhiteSpace(info.Repository) ? next with { Repository = info.Repository } : next;
        }
        catch (Exception error) when (error is InvalidOperationException or BindingException)
        {
            _logger.LogDebug(error, "Codebase session twin unavailable in standalone host.");
            return next;
        }
    }

    private async Task<EngineerState> RefreshCiPoolAsync(EngineerState next, CancellationToken ct)
    {
        if (TryResolveTwin<ICiRunnerPool>(ICiRunnerPool.DefaultKey) is not { } ciPool) { return next; }
        try { return next with { CiRunnerSnapshot = await ciPool.Status(ct) }; }
        catch (Exception error) when (error is InvalidOperationException or BindingException)
        {
            _logger.LogDebug(error, "ICiRunnerPool twin unavailable in standalone host.");
            return next;
        }
    }

    private T? TryResolveTwin<T>(string key) where T : class
    {
        try
        {
            var type = DefaultNeuronTypeAttribute.Of(typeof(T));
            return type is not null && Context.ClassOf(type) is not null ? Get<T>(key) : null;
        }
        catch (InvalidOperationException error)
        {
            _logger.LogDebug(error, "Optional twin {Contract} ({Key}) unavailable.", typeof(T).Name, key);
            return null;
        }
    }

    private void RequirePersonCaller()
    {
        Caller? caller = null;
        try { caller = Context.Caller; }
        catch (InvalidOperationException error) { _logger.LogDebug(error, "Skipping caller check in detached ScreenBaseline preview."); }
        if (caller is { Actor: not Actor.Person }) { throw new UnauthorizedAccessException("Merging a release branch to main requires a signed-in person."); }
    }
}
