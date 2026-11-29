using DigitalBrain;
using DigitalBrain.Neurons;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.UI.Controls;
using CardMoved = DigitalBrain.UI.Commands.CardMoved;
using SelectionChanged = DigitalBrain.UI.Commands.SelectionChanged;

namespace IntoChat.OS.Apps.Ino;

public sealed partial class InoApp
{
    private async Task ActivateSquadControlsAsync()
    {
        await TryOptionalAsync("squad-plan-kanban", async () =>
        {
            await FollowChild<IKanbanControl, CardMoved>(InoSquads.KanbanKey);
            await FollowChild<IKanbanControl, SelectionChanged>(InoSquads.KanbanKey);
        });

        foreach (var task in State.ActiveTasks)
        {
            await EnsureSquadCheckFollowedAsync(task.TaskId);
        }
    }

    private async Task EnsureSquadCheckFollowedAsync(string taskId)
    {
        if (string.IsNullOrWhiteSpace(taskId)) { return; }
        await TryOptionalAsync("squad-plan-checkbox", () => FollowChild<ICheckBoxControl, Toggled>(InoSquads.CheckKey(taskId)));
    }

    private async Task SyncSquadCheckBoxesAsync(InoTaskSummary[] tasks)
    {
        foreach (var task in tasks)
        {
            await EnsureSquadCheckFollowedAsync(task.TaskId);
        }
    }

    [On]
    public async Task CreateSquad(InoCreateSquad request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var validation = InoSquads.PrepareCreate(request.Title, request.AgentIds, request.LeadAgentId, request.ExternalAccounts);
        if (!validation.Succeeded || validation.Plan is not { } plan)
        {
            var message = validation.Error ?? "Could not create Squad Room.";
            await Commit(State with { SquadError = message, Status = message });
            await RecordRejectionAsync(new Rejected("new-squad", ["invalid_squad"], [message]));
            return;
        }

        var settings = await ReadOptionalAsync<UserSettingsState?>("settings-read", null, ModelRuntime.ReadSettingsAsync)
            ?? new UserSettingsState();
        var runtime = await ReadRuntimeViewSafeAsync();
        var resolved = await ModelRuntime.ResolveModelForSettingsAsync(settings);

        var outcome = await Specialists.CreateAndSeatSquadAsync(plan, settings, resolved.EffectiveModel);
        if (!outcome.Succeeded || string.IsNullOrWhiteSpace(outcome.ConversationId))
        {
            var error = outcome.ErrorMessage ?? "Could not create Squad Room.";
            await Commit(State with { SquadError = error, Status = error });
            await RecordRejectionAsync(new Rejected("new-squad", [outcome.ErrorCode ?? "invalid_squad"], [error]));
            return;
        }

        var conversationId = outcome.ConversationId;
        await Messenger.RegisterSquadSessionAsync(conversationId, plan.Title);
        await FollowConversationAsync(conversationId);
        var recents = await ReadRecentsOrKeepAsync(State.RecentConversations);
        var nextState = ApplyRuntimeView(InoModel.SwitchConversation(State, conversationId, recents) with
        {
            Title = plan.Title,
            SquadError = null,
            ChattingAboutChoiceTaskId = null,
            ActiveThreadHeader = null,
            LastCompletedRunId = null,
        }, runtime);
        await Commit(nextState);
        await RefreshTasksAsync(commit: false);
        await RefreshConversationAsync();
    }

    [On]
    public async Task OpenSquadPlan(InoOpenSquadPlan request)
    {
        ArgumentNullException.ThrowIfNull(request);
        await RefreshTasksAsync(commit: false);
        var artifact = State.ActiveArtifact is { Kind: not InoDrawerArtifact.EngineerPrKind } existing
            ? existing
            : new InoDrawerArtifact(
                Id: $"squad-plan:{State.ConversationId}",
                Title: string.IsNullOrWhiteSpace(State.Title) ? "Squad Plan" : $"{State.Title} · Plan",
                Kind: "squad-plan",
                Status: "done");
        await Commit(State.OpenArtifactDrawer(artifact) with
        {
            DrawerTab = InoSquads.DrawerTabPlan,
            DrawerOpen = true,
        });
        await SyncSquadCheckBoxesAsync(State.ActiveTasks);
    }

    [On]
    public async Task AddSquadTask(InoAddSquadTask request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.Title))
        {
            await RecordRejectionAsync(new Rejected("squad-add-task", ["invalid_task_title"], ["Task title is required."]));
            return;
        }

        var createdId = await Specialists.CreateSquadTaskAsync(
            State.ConversationId,
            request.Title.Trim(),
            request.Description?.Trim() ?? string.Empty,
            string.IsNullOrWhiteSpace(request.Tag) ? "Squad" : request.Tag.Trim());
        if (!string.IsNullOrWhiteSpace(createdId))
        {
            await EnsureSquadCheckFollowedAsync(createdId);
            await RefreshTasksAsync();
        }
    }

    [On]
    public async Task MoveSquadTask(InoMoveSquadTask request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.TaskId) || InoSquads.TryTaskStatusForColumn(request.ColumnId) is null)
        {
            await RecordRejectionAsync(new Rejected("squad-move-task", ["invalid_move"], ["Valid task id and Squad column (planned, in-progress, needs-you, waiting, done) are required."]));
            return;
        }

        var columnId = InoSquads.ColumnIdForSlug(request.ColumnId);
        var move = new MoveCard(request.TaskId.Trim(), columnId, Math.Max(0, request.Index));
        await Send(new Command(
            InoSquads.KanbanKey,
            "control.moveCard",
            DigitalBrain.Invocation.RuntimeProtocol.SerializeToElement(move, typeof(MoveCard))));
    }

    [On]
    public async Task ToggleSquadTask(InoToggleSquadTask request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.TaskId)) { return; }

        var taskId = request.TaskId.Trim();
        await EnsureSquadCheckFollowedAsync(taskId);
        var currentDone = State.ActiveTasks.FirstOrDefault(t => string.Equals(t.TaskId, taskId, StringComparison.Ordinal)) is { } existing
            && string.Equals(InoSquads.ColumnIdForSlug(existing.Status), "done", StringComparison.Ordinal);
        var targetDone = request.Checked ?? !currentDone;

        await Send(new Command(
            InoSquads.CheckKey(taskId),
            "control.setChecked",
            DigitalBrain.Invocation.RuntimeProtocol.SerializeToElement(new SetChecked(targetDone), typeof(SetChecked))));
    }

    [On]
    public async Task ChatAboutChoice(InoChatAboutChoice request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!request.Active)
        {
            await Commit(State with { ChattingAboutChoiceTaskId = null });
            return;
        }

        var targetTaskId = !string.IsNullOrWhiteSpace(request.TaskId)
            ? request.TaskId.Trim()
            : State.ActiveTasks.FirstOrDefault(static t =>
                string.Equals(t.Status, "needs-you", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(t.AskQuestion)
                && t.AskOptions is { Length: >= 2 })?.TaskId;

        if (!string.IsNullOrWhiteSpace(targetTaskId))
        {
            await Commit(State with { ChattingAboutChoiceTaskId = targetTaskId });
        }
    }

    [On]
    public async Task OnSquadCardMoved(CardMoved? moved)
    {
        if (moved is null || SignalChild != InoSquads.KanbanKey) { return; }
        if (InoSquads.TryTaskStatusForColumn(moved.ColumnId) is not { } targetStatus) { return; }
        await Specialists.TransitionTaskAsync(moved.CardId, targetStatus);
        await RefreshTasksAsync();
    }

    [On]
    public Task OnSquadCardSelected(SelectionChanged? changed)
        => changed is not null && SignalChild == InoSquads.KanbanKey
            ? Commit(State with { SelectedSquadTaskId = changed.Id })
            : Task.CompletedTask;

    [On]
    public async Task OnSquadCheckToggled(Toggled? toggled)
    {
        if (toggled is null || !InoSquads.TryTaskIdFromCheckKey(SignalChild, out var taskId)) { return; }
        await Specialists.ToggleTaskCheckAsync(taskId, toggled.IsOn);
        await RefreshTasksAsync();
    }
}
