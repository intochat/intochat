/*
# Ino
Role: Shell
Shipped: true
Operations: open, send, retry, stop, smart, use-local, choose-model, save-provider, connect-db, query-db, new, new-conversation, switch-conversation, chats, toggle-devui, make, link, open-drawer, close-drawer, drawer-tab, pin-artifact, approve-engineer-pr, clear-context, answer-task-ask, new-specialist, import-skill, open-specialist, specialist-panel, new-squad, open-squad-plan, squad-add-task, squad-move-task, squad-toggle-task, chat-about-choice, toggle-sidebar, toggle-new-menu, toggle-history, toggle-favourite, toggle-pin, set-folder, archive-thread, restore-thread, clear-today, create-room, open-pinned-apps
Note: approve-engineer-pr is a [PersonOnly] UI-only drawer command and is intentionally omitted from InoModelSetup.BuildBundle.
*/
using DigitalBrain;
using DigitalBrain.Components;
using DigitalBrain.Confirmation;
using DigitalBrain.Identity.Local.Machine;
using DigitalBrain.Neurons;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using DigitalBrain.UI.Controls;
using IntoChat.OS.Apps.AgentApp;
using IntoChat.OS.Apps.Ino.Contracts;
using IntoChat.OS.Host.Apps;
using IntoChat.OS.Host.Surface;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Approvals;
using IntoChat.OS.Modules.Apps.Flows;
using IntoChat.OS.Modules.Apps.Tasks;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Identity.Contracts.Grants;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.UI;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Apps.Ino;

[Neuron("app.ino")]
// Chat: IntoChat's messenger for friends, DMs, encrypted rooms, squads and agents. Its screen id stays `app.ino` (alias `ino`) so
// deep links keep working; @Ino, the universal OS agent, is pinned first inside it.
[Screen("app.ino", Title = "Chat", Icon = Icons.MessageSquare, Category = "Social", Dock = 1)]
public sealed partial class InoApp : AggregateScreen<InoAppState>, INavigatedTo<InoNavArgs>, INavigatedFrom
{
    [Slot(Key = InoMessengerStore.DefaultKey)] private partial IInoMessengerStore Messenger { get; }
    [Slot(Key = InoModelRuntime.DefaultKey)] private partial IInoModelRuntime ModelRuntime { get; }
    [Slot(Key = InoSpecialistsSquads.DefaultKey)] private partial IInoSpecialistsSquads Specialists { get; }
    [Slot(Key = InoPrPreviewDrawer.DefaultKey)] private partial IInoPrPreviewDrawer PrPreviewDrawer { get; }
    [Slot(Key = InoWorkspaceTools.DefaultKey)] private partial IInoWorkspaceTools WorkspaceTools { get; }
    // The two callees that accept a relayed person only through app.ino itself (TasksNeuron.AnswerAsk, CodeOrchestration
    // CrystallizeAsync): the one owner-approved exception to the five-slot rule, see InoThinScreenFacts.
    [Slot(Key = ITasks.DefaultKey, Required = false)] private partial ITasks? Tasks { get; }
    [Slot(Required = false)] private partial SlotCollection<ICodeOrchestration> CodeOrchestrations { get; }

    private ILogger<InoApp>? Logger { get; }
    private TimeProvider? Clock { get; }
    private MachineId? ThisMachine { get; }

    /// <summary>What the person reads when Ino could not write its conversation thread.</summary>
    public const string ThreadFailure = "The conversation could not be updated. Ino will try again with the next change.";

    public InoApp() : this(null, null, null) { }

    [Microsoft.Extensions.DependencyInjection.ActivatorUtilitiesConstructor]
    public InoApp(ILogger<InoApp>? logger = null, TimeProvider? time = null, MachineId? thisMachine = null)
    {
        Logger = logger;
        Clock = time;
        ThisMachine = thisMachine;
    }

    public VoiceAbilities Voice => State.RuntimeVoice;
    public const string AppName = "ino";
    public static AppBundle Bundle => InoModelSetup.BuildBundle(typeof(InoApp));

    public new InoAppState State => base.State;
    public View Render() => PreviewView(State);

    internal ThreadShelf? CurrentShelf => State.Shelf;
    internal ThreadPage? CurrentSessions => State.Shelf is { } shelf ? new ThreadPage(shelf.Entries, shelf.Entries.Length) : null;
    internal ThreadPage? CurrentArchivedSessions => State.ArchivedSessions;

    protected override Node Render(InoAppState state)
        => InoView.ScreenNode(
            state,
            state.RuntimeVoice,
            props => Child<IChatThreadControl, ChatThreadProps>(InoView.ConversationKey, props),
            view: null,
            sessions: null,
            threadFailure: state.ThreadFailureText,
            departureRejection: base.LastRejection,
            cards: null,
            availability: null,
            device: null,
            kanban: Child<IKanbanControl, KanbanProps>,
            checkBox: Child<ICheckBoxControl, CheckBoxProps>,
            shelf: state.Shelf,
            archivedSessions: state.ArchivedSessions,
            hostBrainId: ActiveThreadHostBrainId(state));

    internal string? ActiveThreadHostBrainId(InoAppState state)
    {
        var activeId = InoModel.ConversationIdOf(state.ConversationId);
        var entry = state.Shelf?.Entries.FirstOrDefault(e =>
            string.Equals(e.Id, activeId, StringComparison.Ordinal)
            || (e.Thread is { } thread && string.Equals(thread.Key, $"conversations/{activeId}", StringComparison.Ordinal)));
        return entry?.Thread is { } activeThread && !string.IsNullOrWhiteSpace(activeThread.Brain.Value)
            ? activeThread.Brain.Value
            : CurrentBrain.Value;
    }

    public Rule CanNavigateFrom(NavigationDeparture departure)
    {
        ArgumentNullException.ThrowIfNull(departure);
        return State.CanDepart(departure.Force);
    }

    public async Task OnNavigatedFrom(NavigationDeparture departure, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(departure);
        if (CurrentBrain.Value is { Length: > 0 } && State.HasUnsavedProviderDraft)
        {
            await Commit(State with { HasUnsavedProviderDraft = false });
        }
    }

    public async Task OnNavigatedTo(NavigationArrival<InoNavArgs> arrival, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(arrival);
        ActiveTransition = ViewTransition.Normalize(arrival.Transition);

        var attached = CurrentBrain.Value is { Length: > 0 };
        var args = arrival.Args ?? new InoNavArgs();
        if (!string.IsNullOrWhiteSpace(args.ConversationId))
        {
            var targetConversationId = InoModel.ConversationIdOf(args.ConversationId);
            if (!string.Equals(targetConversationId, State.ConversationId, StringComparison.Ordinal))
            {
                if (attached)
                {
                    await SwitchConversationAsync(targetConversationId, allowSameThreadRefresh: true);
                    var withArgs = State.ApplyNavigation(args);
                    if (!Equals(withArgs, State))
                    {
                        await Commit(withArgs);
                    }
                }
                return;
            }
        }

        var next = State.ApplyNavigation(args);
        if (attached)
        {
            await Commit(next);
        }
    }

    private Task RecordRejectionAsync(Rejected rejection)
        => ApplyDecisionAsync(Decision.Refuse<InoAppState>(rejection));

    private async Task Commit(
        InoAppState next,
        ConversationView? liveView = null,
        IReadOnlyDictionary<string, AppManifest?>? appManifests = null,
        string? linksJson = null)
        => await CommitRead(await WithThreadListsAsync(next), liveView, appManifests, linksJson);

    // The shelf and the open history page are read from ino.messenger for each save and drawn from render-only inputs that are never
    // serialized; a read that fails keeps the last drawn list rather than blanking the sidebar.
    private async Task<InoAppState> WithThreadListsAsync(InoAppState next)
    {
        var shelf = await Messenger.ReadShelfAsync();
        if (shelf is null && string.Equals(next.ActiveSection, "chats", StringComparison.Ordinal) && await Messenger.ReadSessionsAsync() is { } page)
        {
            shelf = new ThreadShelf([], [], [], page.Entries, 0);
        }

        var archived = next.HistoryOpen ? await Messenger.ReadArchivedSessionsAsync() ?? next.ArchivedSessions : null;
        return next with { Shelf = shelf ?? next.Shelf, ArchivedSessions = archived };
    }

    private async Task CommitRead(
        InoAppState next,
        ConversationView? liveView = null,
        IReadOnlyDictionary<string, AppManifest?>? appManifests = null,
        string? linksJson = null)
    {
        var previous = State;
        var clean = next with { Messages = null };
        await ApplyDecisionAsync(Decision.Accept(clean));
        if (liveView is null)
        {
            // The thread takes its composer, stop and retry from the props routed with an import, so a change to what the state
            // draws there (a pending bubble, a failed start) writes the thread again from the conversation, read now.
            if (!ThreadInputsChanged(previous, clean)) { return; }
            (liveView, linksJson, appManifests) = await ReadThreadInputsAsync(clean.ConversationId);
        }

        var thread = InoView.Thread(clean, liveView, appManifests, linksJson);
        var viewKnown = liveView is not null;
        if (!viewKnown && thread.Count == 0) { return; }

        try
        {
            await SendToThread(new ImportMessages(thread, Replace: viewKnown));
            if (clean.ThreadFailureText is not null)
            {
                await ApplyDecisionAsync(Decision.Accept(clean with { ThreadFailureText = null }));
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            LogOptional(error, "conversation-thread");
            if (clean.ThreadFailureText is null)
            {
                await ApplyDecisionAsync(Decision.Accept(clean with { ThreadFailureText = ThreadFailure }));
            }
        }
    }

    // Compared as wire JSON: the messages and props hold lists, which records compare by reference.
    private static bool ThreadInputsChanged(InoAppState previous, InoAppState next)
        => !string.Equals(previous.ConversationId, next.ConversationId, StringComparison.Ordinal)
            || !string.Equals(ThreadInputsWire(previous), ThreadInputsWire(next), StringComparison.Ordinal);

    private static string ThreadInputsWire(InoAppState s)
        => DigitalBrain.Invocation.RuntimeProtocol.SerializeToElement(InoView.Thread(s, null), typeof(IReadOnlyList<ThreadMessage>)).GetRawText()
            + DigitalBrain.Invocation.RuntimeProtocol.SerializeToElement(InoView.ThreadProps(s, null, s.RuntimeVoice, s.ThreadFailureText), typeof(ChatThreadProps)).GetRawText();

    private async Task<(ConversationView? View, string? LinksJson, IReadOnlyDictionary<string, AppManifest?> AppManifests)> ReadThreadInputsAsync(string conversationId)
    {
        var view = await Messenger.ReadConversationAsync(conversationId);
        if (view is null || !string.Equals(view.Id.Value, conversationId, StringComparison.Ordinal))
        {
            return (null, null, new Dictionary<string, AppManifest?>(StringComparer.Ordinal));
        }

        var linksJson = InoThread.HasLinkPosts(view) ? await Messenger.ReadLinksJsonAsync() : null;
        var referenced = InoThread.ReferencedAppNames(view, linksJson);
        IReadOnlyDictionary<string, AppManifest?> appManifests = referenced.Count > 0
            ? await Specialists.ReadAppManifestsAsync([.. referenced])
            : new Dictionary<string, AppManifest?>(StringComparer.Ordinal);
        return (view, linksJson, appManifests);
    }

    private Task SendToThread(ImportMessages command)
        => Send(new Command(InoView.ConversationKey, "control.importMessages",
            DigitalBrain.Invocation.RuntimeProtocol.SerializeToElement(command, typeof(ImportMessages))));

    [On]
    public Task OnThreadRetry(RetryRequested? requested)
        => requested is not null && SignalChild == InoView.ConversationKey ? RetryTurnAsync(requested.Id) : Task.CompletedTask;

    [On]
    public Task OnThreadSubmitted(Submitted? submitted)
        => submitted is not null && SignalChild == InoView.ConversationKey && submitted.Values.TryGetValue("text", out var text)
            ? Send(new InoSend(Message: text)) : Task.CompletedTask;

    [On]
    public Task OnThreadStop(StopRequested? requested)
        => requested is not null && SignalChild == InoView.ConversationKey ? Stop(new InoStop()) : Task.CompletedTask;

    [On]
    public Task OnThreadModelSelected(ChatModelSelected? selected)
        => selected is not null && SignalChild == InoView.ConversationKey
            ? ChooseModel(new InoChooseModel(Model: selected.ModelId, MakeDefault: selected.MakeDefault))
            : Task.CompletedTask;

    [On]
    public Task OnThreadContextCleared(ContextCleared? cleared)
        => cleared is not null && SignalChild == InoView.ConversationKey
            ? ClearContext(new InoClearContext())
            : Task.CompletedTask;

    [On]
    public Task OnConversationChanged(ConversationChanged? changed)
        => IsCurrentConversation(changed) ? RefreshConversationAsync() : Task.CompletedTask;

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        AppActivationScope.Notify(this);
        await base.OnActivate(cancellationToken);
        await TryOptionalAsync("conversation-thread", async () =>
        {
            await FollowChild<IChatThreadControl, RetryRequested>(InoView.ConversationKey);
            await FollowChild<IChatThreadControl, Submitted>(InoView.ConversationKey);
            await FollowChild<IChatThreadControl, StopRequested>(InoView.ConversationKey);
            await FollowChild<IChatThreadControl, ChatModelSelected>(InoView.ConversationKey);
            await FollowChild<IChatThreadControl, ContextCleared>(InoView.ConversationKey);
        });
        await ActivateSquadControlsAsync();
        await TryOptionalAsync("settings", () => Follow<IUserSettings, UserSettingsChanged>("settings"));
        if (ThisMachine is { Value.Length: > 0 } machine)
        {
            await TryOptionalAsync("device-installs", () => Follow<IDevice, InstallChanged>($"devices/{machine.Value}"));
        }
        await TryOptionalAsync("confirmations-synapses", () => Context.Wires.EnsureBrainWide([typeof(ConfirmationRequested), typeof(ConfirmationResolved), typeof(FlowsChanged), typeof(TasksChanged), typeof(TaskAsked)]));

        var settings = await ReadOptionalAsync<UserSettingsState?>("settings-read", null, ModelRuntime.ReadSettingsAsync);
        var runtime = await ReadRuntimeViewSafeAsync(settings);
        var initialized = ApplyRuntimeView(State, runtime);
        if (string.IsNullOrWhiteSpace(initialized.SelectedModel) && settings is not null && runtime.ResolvedModel is { } resolved)
        {
            initialized = initialized with
            {
                SelectedModel = resolved.DisplayModel,
                Smart = InoModelSetup.IsSmart(settings),
                Approvals = await ReadApprovalsOrKeepAsync(initialized.Approvals),
                GrantSummaries = await ReadGrantsOrKeepAsync(initialized.GrantSummaries),
                RecentConversations = await ReadRecentsOrKeepAsync(initialized.RecentConversations),
            };
        }

        if (!Equals(initialized, State))
        {
            await Show(initialized with { Messages = null });
        }

        await Messenger.OpenSessionAsync(State.ConversationId);
        await FollowConversationAsync(State.ConversationId);
        await EnsureSeatedFromSettingsAsync(State.ConversationId, settings, runtime.ResolvedModel);
        await RefreshTasksAsync(commit: false);
        await RefreshConversationAsync();
        await ActivateArcSidebarAsync();
    }

    [On]
    public async Task Open(InoOpen request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var settings = await ModelRuntime.ReadRequiredSettingsAsync();
        var runtime = await ReadRuntimeViewSafeAsync();
        var resolved = await ModelRuntime.ResolveModelForSettingsAsync(settings);
        var (nextState, migrate) = InoModel.DecideOpen(
            ApplyRuntimeView(State, runtime),
            request.Mode,
            settings.DisplayName,
            resolved.DisplayModel,
            InoModelSetup.IsSmart(settings),
            await ReadApprovalsOrKeepAsync(State.Approvals),
            await ReadGrantsOrKeepAsync(State.GrantSummaries));

        var recents = await ReadRecentsOrKeepAsync(State.RecentConversations);
        var devUi = string.Equals(request.Mode, "devui", StringComparison.OrdinalIgnoreCase) || State.DevUiMode;
        await Commit(nextState with { RecentConversations = recents, DevUiMode = devUi });

        await TryOptionalAsync("conversation", async () =>
        {
            await ModelRuntime.EnsureProfileContextAsync();
            if (migrate)
            {
                await Messenger.PostAsync(State.ConversationId, InoModel.MigrationNote, InoModel.MigrationId);
                await Commit(State with { AgentKey = InoModel.AgentKeyOf(State.ConversationId) });
            }
            await EnsureSeatedAsync(State.ConversationId, settings, resolved.EffectiveModel);
            await Messenger.OpenSessionAsync(State.ConversationId);
            await FollowConversationAsync(State.ConversationId);
        });
        await RefreshConversationAsync();
        // Reading an idle thread resolves to Ready; a greeting open keeps its greeting until the thread says otherwise.
        if (string.Equals(request.Mode, "greet", StringComparison.Ordinal) && string.Equals(State.Status, InoModel.Ready, StringComparison.Ordinal))
        {
            await Commit(State with { Status = nextState.Status });
        }
    }

    [On]
    public async Task ShowChats(InoShowChats request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var opening = !string.Equals(State.ActiveSection, "chats", StringComparison.Ordinal);
        await Commit(State with { ActiveSection = opening ? "chats" : "chat" });
    }

    [On] public Task ToggleDevUi(InoToggleDevUi request) { ArgumentNullException.ThrowIfNull(request); return Commit(State.ToggleDevUi()); }
    [On] public async Task OnGrantsChanged(GrantsChanged? changed) { if (changed is not null) { await Commit(State with { GrantSummaries = await ReadGrantsOrKeepAsync(State.GrantSummaries) }); } }
    [On] public Task DismissDraft(InoDismissDraft request) { ArgumentNullException.ThrowIfNull(request); return Commit(State.DismissNavigationSeed()); }
    [On] public Task New(InoNew request) { ArgumentNullException.ThrowIfNull(request); return StartConversationAsync(); }
    [On] public Task NewConversation(InoNewConversation request) { ArgumentNullException.ThrowIfNull(request); return StartConversationAsync(); }
    [On] public Task SwitchConversation(InoSwitchConversation request) { ArgumentNullException.ThrowIfNull(request); return SwitchConversationAsync(request.ConversationId); }
    [On] public Task OnConfirmationRequested(ConfirmationRequested? requested) => requested is { PlanId.Length: > 0 } ? RefreshApprovalsAsync() : Task.CompletedTask;

    [On]
    public async Task OnConfirmationResolved(ConfirmationResolved? resolved)
    {
        if (resolved is not { PlanId.Length: > 0 }) { return; }
        await RefreshApprovalsAsync();
        await RefreshActiveEngineerDrawerIfMatchingAsync(planId: resolved.PlanId, flowId: null);
    }

    [On]
    public async Task OnFlowsChanged(FlowsChanged? changed)
    {
        if (changed is not { FlowId.Length: > 0 }) { return; }
        await RefreshApprovalsAsync(skipWhenBothEmpty: true);
        await RefreshActiveEngineerDrawerIfMatchingAsync(planId: null, flowId: changed.FlowId);
    }

    [On] public Task OnTasksChanged(TasksChanged? changed) => changed is { TaskId.Length: > 0 } ? RefreshTasksAsync() : Task.CompletedTask;
    [On] public Task OnTaskAsked(TaskAsked? asked) => asked is { TaskId.Length: > 0 } ? RefreshTasksAsync() : Task.CompletedTask;

    [On]
    public Task ToggleSpecialistPanel(InoToggleSpecialistPanel request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var mode = string.IsNullOrWhiteSpace(request.Mode) ? null : request.Mode.Trim().ToLowerInvariant();
        var nextMode = mode is "new" or "import"
            ? (string.Equals(State.SpecialistPanelMode, mode, StringComparison.Ordinal) ? null : mode)
            : null;
        return Commit(State with { SpecialistPanelMode = nextMode, SpecialistError = null });
    }

    [On]
    public async Task CreateSpecialist(InoCreateSpecialist request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var outcome = await Specialists.CreateSpecialistAsync(request);
        await ApplySpecialistAuthoringOutcomeAsync(outcome, panelMode: "new");
    }

    [On]
    public async Task ImportSkill(InoImportSkill request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var outcome = await Specialists.ImportSkillAsync(request);
        await ApplySpecialistAuthoringOutcomeAsync(outcome, panelMode: "import");
    }

    [On]
    public Task OpenSpecialist(InoOpenSpecialist request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.AppId))
        {
            return RecordRejectionAsync(new Rejected("open-specialist", ["invalid_specialist"], ["Specify a specialist app id to open."]));
        }

        string conversationId;
        try { conversationId = AgentAppPolicy.ConversationOf(request.AppId.Trim()).Value; }
        catch (ArgumentException error) { return RecordRejectionAsync(new Rejected("open-specialist", ["invalid_specialist"], [error.Message])); }

        return SwitchConversationAsync(conversationId, allowSameThreadRefresh: true);
    }

    private async Task ApplySpecialistAuthoringOutcomeAsync(SpecialistAuthoringOutcome outcome, string panelMode)
    {
        if (!outcome.Succeeded || string.IsNullOrWhiteSpace(outcome.ConversationId))
        {
            var message = outcome.ErrorMessage ?? "Could not validate specialist configuration.";
            await Commit(State with { SpecialistPanelMode = panelMode, SpecialistError = message, Status = message });
            await RecordRejectionAsync(new Rejected("specialist-authoring", [outcome.ErrorCode ?? "invalid_specialist"], [message]));
            return;
        }

        await Messenger.OpenSessionAsync(outcome.ConversationId, outcome.Title);
        await Commit(State with { SpecialistPanelMode = null, SpecialistError = null });
        await SwitchConversationAsync(outcome.ConversationId, allowSameThreadRefresh: true);
    }

    [On]
    public async Task AnswerTaskAsk(InoAnswerTaskAsk request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var taskId = request.TaskId?.Trim();
        if (string.IsNullOrWhiteSpace(taskId)) { return; }

        var option = request.Option?.Trim();
        if (string.IsNullOrWhiteSpace(option)
            && request.OptionIndex is { } idx
            && State.ActiveTasks.FirstOrDefault(t => string.Equals(t.TaskId, taskId, StringComparison.Ordinal)) is { AskOptions: var opts }
            && idx >= 0 && idx < opts.Length)
        {
            option = opts[idx];
        }
        if (string.IsNullOrWhiteSpace(option)) { return; }

        if (Context.Caller is not null && !Answerer.Of(Context.Caller, CurrentBrain).IsPerson)
        {
            throw new UnauthorizedAccessException("Only a signed-in person may answer a task question.");
        }

        if (Tasks is { } tasks)
        {
            await tasks.AnswerAsk(taskId, option);
            await RefreshTasksAsync();
        }
    }

    private async Task RefreshTasksAsync(bool commit = true)
    {
        var isSquad = State.ActiveThreadHeader is { Kind: ThreadKind.Squad } || State.ConversationId.StartsWith("squad-", StringComparison.Ordinal);
        var projection = await Specialists.ReadTasksAndRunsAsync(State.ConversationId, isSquad, State.SquadEngineerRuns);
        if (!projection.HasTasksService) { return; }

        var clearChatAbout = !string.IsNullOrWhiteSpace(State.ChattingAboutChoiceTaskId)
            && !projection.Tasks.Any(t => string.Equals(t.TaskId, State.ChattingAboutChoiceTaskId, StringComparison.Ordinal)
                && string.Equals(t.Status, "needs-you", StringComparison.OrdinalIgnoreCase));

        var updated = State with
        {
            ActiveTasks = projection.Tasks,
            SquadEngineerRuns = projection.EngineerRuns,
            ChattingAboutChoiceTaskId = clearChatAbout ? null : State.ChattingAboutChoiceTaskId,
        };

        if (updated.DrawerOpen && string.Equals(updated.DrawerTab, InoSquads.DrawerTabPlan, StringComparison.Ordinal))
        {
            await SyncSquadCheckBoxesAsync(projection.Tasks);
        }

        if (!commit)
        {
            if (projection.Tasks.Length > 0 || projection.EngineerRuns.Length > 0)
            {
                await Show(updated with { Messages = null });
            }
        }
        else
        {
            await Commit(updated);
        }
    }

    [On]
    public async Task OpenDrawer(InoOpenDrawer request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var explicitEngineerPr = string.Equals(request.Kind, InoDrawerArtifact.EngineerPrKind, StringComparison.OrdinalIgnoreCase);
        var flowId = string.IsNullOrWhiteSpace(request.FlowId) ? null : request.FlowId.Trim();

        if (explicitEngineerPr || InoCards.IsEngineerFlowId(flowId))
        {
            if (string.IsNullOrWhiteSpace(flowId))
            {
                await RecordRejectionAsync(new Rejected("open-drawer", ["invalid_engineer_flow"], ["A valid engineer run flowId is required to open the Engineer PR drawer."]));
                return;
            }

            var inspected = await PrPreviewDrawer.InspectEngineerRunAsync(flowId);
            if (!inspected.Succeeded || inspected.Artifact is null)
            {
                await RecordRejectionAsync(new Rejected("open-drawer", [inspected.ErrorCode ?? "engineer_run_not_found"], [inspected.ErrorMessage ?? $"Engineer run '{flowId}' was not found."]));
                return;
            }

            await Commit(State.OpenArtifactDrawer(inspected.Artifact) with { DrawerTab = "preview" });
            return;
        }

        InoDrawerArtifact? artifact = !string.IsNullOrWhiteSpace(flowId)
            ? await PrPreviewDrawer.ReadCodeOrchestrationArtifactAsync(flowId)
            : null;

        artifact ??= State.ActiveArtifact is { } current
            && ((!string.IsNullOrWhiteSpace(request.ArtifactId) && string.Equals(current.Id, request.ArtifactId, StringComparison.Ordinal))
                || (!string.IsNullOrWhiteSpace(flowId) && string.Equals(current.FlowId, flowId, StringComparison.Ordinal)))
            ? current
            : new InoDrawerArtifact(
                Id: !string.IsNullOrWhiteSpace(request.ArtifactId) ? request.ArtifactId.Trim() : (flowId ?? "artifact"),
                Title: !string.IsNullOrWhiteSpace(request.Title) ? request.Title.Trim() : (flowId ?? "Live Artifact"),
                Kind: !string.IsNullOrWhiteSpace(request.Kind) ? request.Kind.Trim() : "artifact",
                Status: "done",
                FlowId: flowId,
                LiveViewPath: string.IsNullOrWhiteSpace(request.LiveViewPath) ? null : request.LiveViewPath.Trim());

        await Commit(State.OpenArtifactDrawer(artifact));
    }

    [On]
    [PersonOnly("Approving an Engineer Draft PR publishes a SHA-locked candidate pull request on behalf of the brain owner.")]
    public async Task ApproveEngineerPr(InoApproveEngineerPr request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Context.Caller is null || !Answerer.Of(Context.Caller, CurrentBrain).IsPerson)
        {
            throw new UnauthorizedAccessException("ApproveEngineerPr is [PersonOnly] and may only be invoked directly by the brain owner.");
        }

        var flowId = !string.IsNullOrWhiteSpace(request.FlowId)
            ? request.FlowId.Trim()
            : State.ActiveArtifact is { Kind: InoDrawerArtifact.EngineerPrKind } activeFlow ? activeFlow.FlowId?.Trim() : null;
        if (string.IsNullOrWhiteSpace(flowId))
        {
            await RejectEngineerApprovalAsync("invalid_engineer_flow", "A valid engineer run flowId is required to approve a Draft PR.");
            return;
        }

        var expectedSha = request.ExpectedCommitSha?.Trim();
        if (string.IsNullOrWhiteSpace(expectedSha))
        {
            await RejectEngineerApprovalAsync("missing_commit_sha", "An explicit reviewed candidate commit SHA is required before approving a Draft PR.");
            return;
        }

        var outcome = await PrPreviewDrawer.ApproveEngineerPrAsync(flowId, expectedSha, request.BaseBranch);
        if (outcome.Succeeded && outcome.Artifact is not null)
        {
            await Commit(State.OpenArtifactDrawer(outcome.Artifact) with { Status = outcome.Status ?? State.Status });
            return;
        }

        if (outcome.Artifact is not null)
        {
            await Commit(State.OpenArtifactDrawer(outcome.Artifact));
        }
        else if (State.ActiveArtifact is { Kind: InoDrawerArtifact.EngineerPrKind } active && outcome.ErrorMessage is not null)
        {
            await Commit(State with { ActiveArtifact = active with { ApprovalError = outcome.ErrorMessage } });
        }

        await RecordRejectionAsync(new Rejected("approve-engineer-pr", [outcome.ErrorCode ?? "approval_failed"], [outcome.ErrorMessage ?? "Could not approve Draft PR."]));
    }

    private async Task RefreshActiveEngineerDrawerIfMatchingAsync(string? planId, string? flowId)
    {
        if (!State.DrawerOpen || State.ActiveArtifact is not { Kind: InoDrawerArtifact.EngineerPrKind, FlowId.Length: > 0 } active) { return; }
        if (!string.IsNullOrWhiteSpace(flowId) && !string.Equals(active.FlowId, flowId, StringComparison.Ordinal)) { return; }
        if (!string.IsNullOrWhiteSpace(planId) && !string.IsNullOrWhiteSpace(active.ConfirmationPlanId)
            && !string.Equals(active.ConfirmationPlanId, planId, StringComparison.Ordinal)) { return; }

        if (await PrPreviewDrawer.TryRefreshEngineerRunAsync(active.FlowId) is { } refreshed && !active.Equals(refreshed))
        {
            await Commit(State.OpenArtifactDrawer(refreshed));
        }
    }

    private async Task RejectEngineerApprovalAsync(string code, string message)
    {
        if (State.ActiveArtifact is { Kind: InoDrawerArtifact.EngineerPrKind } active)
        {
            await Commit(State with { ActiveArtifact = active with { ApprovalError = message } });
        }
        await RecordRejectionAsync(new Rejected("approve-engineer-pr", [code], [message]));
    }

    [On] public Task CloseDrawer(InoCloseDrawer request) { ArgumentNullException.ThrowIfNull(request); return Commit(State.CloseArtifactDrawer()); }

    [On]
    public async Task SelectDrawerTab(InoSelectDrawerTab request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var decision = State.SelectDrawerTab(request.Tab ?? string.Empty);
        if (decision.IsRefused) { await RecordRejectionAsync(decision.Rejection); return; }
        await Commit(decision.Next);
    }

    [On] public Task ClearContext(InoClearContext request) { ArgumentNullException.ThrowIfNull(request); return Commit(State.ClearActiveContext()); }

    [On]
    public async Task PinArtifact(InoPinArtifact request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var flowId = !string.IsNullOrWhiteSpace(request.FlowId) ? request.FlowId.Trim() : State.ActiveArtifact?.FlowId;
        if (string.IsNullOrWhiteSpace(flowId))
        {
            if (State.ActiveArtifact is { } missingFlow)
            {
                await Commit(State with { ActiveArtifact = missingFlow with { PinError = "No active code orchestration flow to pin." } });
            }
            return;
        }

        if (Context.Caller is not null && !Answerer.Of(Context.Caller, CurrentBrain).IsPerson)
        {
            throw new UnauthorizedAccessException("PinArtifact is [PersonOnly] and may only be invoked directly by the brain owner.");
        }

        var title = !string.IsNullOrWhiteSpace(request.Title) ? request.Title.Trim() : State.ActiveArtifact?.Title ?? flowId;
        var alias = InoModel.SlugifyAlias(request.Alias ?? title, "pinned-app");
        var baseArtifact = State.ActiveArtifact ?? new InoDrawerArtifact($"code-orch:{flowId}", title, "code-orchestration", "done", FlowId: flowId);
        try
        {
            var receipt = await CodeOrchestrations[InoPrPreviewDrawer.ResolveCodeOrchestrationId(CurrentBrain, flowId)].CrystallizeAsync(alias, title);
            if (!receipt.Succeeded)
            {
                await Commit(State with { ActiveArtifact = baseArtifact with { PinError = receipt.Error ?? "Could not pin app." } });
                return;
            }

            var updated = baseArtifact with
            {
                Title = string.IsNullOrWhiteSpace(receipt.Title) ? baseArtifact.Title : receipt.Title,
                PinnedAppAlias = receipt.Alias,
                LiveViewPath = string.IsNullOrWhiteSpace(receipt.LiveViewPath) ? baseArtifact.LiveViewPath : receipt.LiveViewPath,
                ScopedContracts = receipt.ScopedContracts ?? baseArtifact.ScopedContracts,
                PinError = null,
                ExecutionTarget = receipt.ExecutionTarget ?? baseArtifact.ExecutionTarget,
            };
            await Commit(State.OpenArtifactDrawer(updated) with { Status = $"Pinned '{updated.Title}' as app '{receipt.Alias}'" });
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            LogOptional(error, "code-orchestration-crystallize");
            if (State.ActiveArtifact is { } current)
            {
                await Commit(State with { ActiveArtifact = current with { PinError = error.Message } });
            }
        }
    }

    [On]
    public async Task Link(InoPasteLink request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Request == Guid.Empty || !InoLinkCard.IsAppName(request.App)) { return; }
        var input = request.Input ?? string.Empty;
        if (input.Length > InoLinkCard.MaxInput) { throw new ArgumentException("The link input is too long."); }
        await Messenger.PasteLinkAsync(State.ConversationId, request.Request, request.App!, input, request.Text ?? string.Empty);
    }

    [On]
    public async Task Send(InoSend request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (ExtractSendText(request) is not { } text)
        {
            var emptyCheck = InoModel.DecideSend(State, request.EffectiveMessage, "empty", NowUtc());
            if (emptyCheck.IsRefused) { await RecordRejectionAsync(emptyCheck.Rejection); }
            return;
        }

        var settings = await ModelRuntime.ReadRequiredSettingsAsync();
        if (text.StartsWith('/')) { await HandleSlashCommandAsync(text, settings); return; }
        if (await ModelRuntime.IsBudgetExceededAsync())
        {
            await Commit(InoModel.BudgetExceeded(State));
            return;
        }

        var decision = InoModel.DecideSend(State, text, Guid.NewGuid().ToString("N"), NowUtc());
        if (decision.IsRefused) { await RecordRejectionAsync(decision.Rejection); return; }
        if (decision.Next.Pending is not { } pending) { return; }

        await Commit(decision.Next with { DraftPrompt = null });
        await ExecuteTurnAsync(settings, pending);
    }

    [On] public Task Retry(InoRetry request) { ArgumentNullException.ThrowIfNull(request); return RetryTurnAsync(null); }

    [On]
    public async Task UseLocalModel(InoUseLocalModel request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var explicitModel = !string.IsNullOrWhiteSpace(request.Model) ? request.Model : request.Value;
        if (request.Model is not null || request.Value is not null)
        {
            if (Decision.Check("use-local", InoAppState.ValidModelRule(explicitModel)) is { } refused)
            {
                await RecordRejectionAsync(refused.Rejection);
                return;
            }
        }

        var selected = await ModelRuntime.ApplyLocalModelAsync(explicitModel);
        await ReseatConversationAsync(selected, State.ConversationId);
        var shouldRetry = State.Error?.Code is "no-provider" or "provider-rejected-key";
        await Commit(InoModel.ModelSelected(State, selected, $"Switched model to {selected}"));
        if (shouldRetry) { await Retry(new InoRetry()); }
    }

    [On]
    public async Task ChooseModel(InoChooseModel request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Decision.Check("choose-model", InoAppState.ValidModelRule(request.Model)) is { } refused)
        {
            await RecordRejectionAsync(refused.Rejection);
            return;
        }

        var result = await ModelRuntime.ChooseModelAsync(request.Model!, request.MakeDefault);
        if (result.Installed)
        {
            var runtime = await ReadRuntimeViewSafeAsync();
            var next = ApplyRuntimeView(State, runtime) with
            {
                Error = result.ClearError ? null : State.Error,
                Status = result.Status,
            };
            await Commit(next);
            return;
        }

        if (result.SelectedModel is { } modelId)
        {
            await ReseatConversationAsync(modelId, State.ConversationId);
            await Messenger.SetSessionModelAsync(State.ConversationId, modelId);
            var runtime = await ReadRuntimeViewSafeAsync();
            await Commit(ApplyRuntimeView(InoModel.ModelSelected(State, modelId, result.Status), runtime));
        }
    }

    [On]
    public async Task OnInstallChanged(InstallChanged? changed)
    {
        if (changed is null) { return; }
        var runtime = await ReadRuntimeViewSafeAsync();
        await Commit(ApplyRuntimeView(State, runtime));
    }

    [On]
    public async Task SaveProvider(InoSaveProvider request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Decision.Check("save-provider", InoAppState.OptionalProviderRule(request.Provider), InoAppState.ValidCredentialRule(request.Value)) is { } refused)
        {
            await RecordRejectionAsync(refused.Rejection);
            return;
        }

        var result = await ModelRuntime.SaveProviderCredentialAsync(request.Provider, request.Value!.Trim());
        var runtime = await ReadRuntimeViewSafeAsync();
        if (!result.Saved || result.SelectedModel is null)
        {
            await Commit(ApplyRuntimeView(State with { Error = new InoError("unknown"), Status = InoModel.Failed }, runtime));
            return;
        }

        await ReseatConversationAsync(result.SelectedModel, State.ConversationId);
        var shouldRetry = State.Error?.Code is "no-provider" or "provider-rejected-key";
        await Commit(ApplyRuntimeView(InoModel.ModelSelected(State, result.SelectedModel, result.Status), runtime) with { HasUnsavedProviderDraft = false });
        if (shouldRetry) { await Retry(new InoRetry()); }
    }

    [On] public Task Stop(InoStop request) { ArgumentNullException.ThrowIfNull(request); return Messenger.StopAsync(State.ConversationId); }

    [On]
    public async Task Smart(InoSmart request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var isSmart = await ModelRuntime.SetSmartAsync(request.On);
        await Commit(State with { Smart = isSmart });
    }

    [On]
    public async Task ConnectDb(InoConnectDb request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var outcome = await WorkspaceTools.ConnectDbAsync(request.ConnectionString ?? string.Empty);
        await Commit(outcome.Succeeded
            ? InoModel.DecideConnectDb(State, outcome.ConnectedDatabase, outcome.ResultText ?? string.Empty, outcome.Card)
            : State with { Status = $"Could not connect: {outcome.ErrorMessage}" });
    }

    [On]
    public async Task QueryDb(InoQueryDb request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var sql = string.IsNullOrWhiteSpace(request.Sql) ? InoDataCards.DefaultSql : request.Sql.Trim();
        var database = string.IsNullOrWhiteSpace(State.ConnectedDatabase) ? InoDataCards.DefaultDatabase : State.ConnectedDatabase;
        var outcome = await WorkspaceTools.QueryDbAsync(sql, database);
        await Commit(outcome.Succeeded && outcome.Result is not null
            ? InoModel.DecideQueryDbSuccess(State, outcome.Result, database)
            : State with { Status = $"Could not run the query: {outcome.ErrorMessage}" });
    }

    [On]
    public async Task Make(InoMake request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var sentence = string.IsNullOrWhiteSpace(request.Sentence) ? "Update focused app" : request.Sentence.Trim();
        var defaultTarget = request.Focus is { Length: > 0 } ? request.Focus[0] : "scratch";
        var target = await WorkspaceTools.MakeAsync(sentence, defaultTarget);
        await Commit(InoModel.DecideMake(State, target, sentence, CurrentBrain.Value));
    }

    [On]
    public async Task OnSettingsChanged(UserSettingsChanged? changed)
    {
        if (changed is null || (string.IsNullOrEmpty(changed.DisplayName) && string.IsNullOrEmpty(changed.DefaultModel))) { return; }
        var runtime = await ReadRuntimeViewSafeAsync();
        var settings = await ModelRuntime.ReadRequiredSettingsAsync();
        var resolved = await ModelRuntime.ResolveModelForSettingsAsync(settings);
        await ModelRuntime.EnsureProfileContextAsync();
        await EnsureSeatedAsync(State.ConversationId, settings, resolved.EffectiveModel);
        var synced = InoModel.SyncedSettings(ApplyRuntimeView(State, runtime), InoModelSetup.IsSmart(settings), resolved.DisplayModel, changed.DisplayName, resolved.DisplayModel);
        await Commit(synced);
    }

    private async Task RetryTurnAsync(string? id)
    {
        var liveView = await Messenger.ReadConversationAsync(State.ConversationId);
        var latestRun = liveView?.Runs.LastOrDefault(static r => !r.Posted);
        if (!string.IsNullOrEmpty(id))
        {
            var entryId = new EntryId(id);
            if (latestRun is not null && entryId == EntryIds.Reply(latestRun.RunId)) { await RegenerateLatestAsync(entryId); return; }
            if (InoModel.PromptOf(liveView, id) is { } prompt) { await Send(new InoSend(Message: prompt)); return; }
            if (EntryIds.RunOf(entryId) is { Length: > 0 } runId && entryId == EntryIds.Reply(runId)) { await RegenerateLatestAsync(entryId); }
            return;
        }

        if (latestRun is not null) { await RegenerateLatestAsync(EntryIds.Reply(latestRun.RunId)); return; }

        var retryDecision = InoModel.DecideRetryPrompt(State, liveView);
        if (retryDecision.IsRefused) { await RecordRejectionAsync(retryDecision.Rejection); return; }
        await Send(new InoSend(Message: retryDecision.Next));
    }

    private async Task RegenerateLatestAsync(EntryId reply)
    {
        var conversationKey = InoModel.ConversationKeyOf(State.ConversationId);
        try
        {
            await FollowConversationAsync(State.ConversationId);
            await Messenger.RegenerateAsync(State.ConversationId, reply);
            await RefreshConversationAsync();
        }
        catch (InvalidOperationException error) when (error.Message.StartsWith(InoModel.BlockedPrefix, StringComparison.Ordinal))
        {
            await Commit(InoModel.StartFailed(State, new InoError("paused", error.Message[InoModel.BlockedPrefix.Length..])));
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            if (Logger is { } log) { InoLog.LogTurnStartFailed(log, error, conversationKey); }
            var code = AgentFailures.CodeOf(AgentFailures.Classify(error));
            if (code == "provider-unavailable" && await ModelRuntime.IsMissingLocalOllamaAsync()) { code = "no-provider"; }
            await Commit(InoModel.StartFailed(State, new InoError(code)));
        }
    }

    private async Task ExecuteTurnAsync(UserSettingsState settings, InoPending pending)
    {
        var conversationId = State.ConversationId;
        var conversationKey = InoModel.ConversationKeyOf(conversationId);
        var resolved = await ModelRuntime.ResolveModelForSettingsAsync(settings);
        var selectedTrimmed = string.IsNullOrWhiteSpace(State.SelectedModel) ? null : State.SelectedModel.Trim();
        var hasOverride = selectedTrimmed is not null && !string.Equals(selectedTrimmed, resolved.DisplayModel, StringComparison.Ordinal);
        var effectiveModel = hasOverride ? selectedTrimmed : resolved.EffectiveModel;
        var displayModel = hasOverride ? selectedTrimmed! : resolved.DisplayModel;

        try
        {
            await ModelRuntime.EnsureProfileContextAsync();
            await EnsureSeatedAsync(conversationId, settings, effectiveModel);
            await Messenger.OpenSessionAsync(conversationId);
            await FollowConversationAsync(conversationId);

            ModelId? turnModel = string.IsNullOrWhiteSpace(effectiveModel) ? null : new ModelId(effectiveModel);
            await Messenger.SayAsync(conversationId, InoModel.AttachActiveContext(pending.Text, State), turnModel);
            if (!string.Equals(State.SelectedModel, displayModel, StringComparison.Ordinal))
            {
                await Commit(State with { SelectedModel = displayModel });
            }
            await RefreshConversationAsync();
        }
        catch (InvalidOperationException error) when (error.Message.StartsWith(InoModel.BlockedPrefix, StringComparison.Ordinal))
        {
            await Commit(InoModel.StartFailed(State, new InoError("paused", error.Message[InoModel.BlockedPrefix.Length..])));
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            if (Logger is { } log) { InoLog.LogTurnStartFailed(log, error, conversationKey); }
            var code = AgentFailures.CodeOf(AgentFailures.Classify(error));
            if (code == "provider-unavailable" && await ModelRuntime.IsMissingLocalOllamaAsync()) { code = "no-provider"; }
            await Commit(InoModel.StartFailed(State, new InoError(code)));
        }
    }

    private async Task HandleSlashCommandAsync(string rawCommand, UserSettingsState settings)
    {
        var parts = rawCommand[1..].Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var cmd = parts.Length > 0 ? parts[0].ToLowerInvariant() : "help";
        var arg = parts.Length > 1 ? parts[1] : string.Empty;

        switch (cmd)
        {
            case "new" or "clear":
                await StartConversationAsync();
                return;

            case "compact":
                try
                {
                    await EnsureSeatedAsync(State.ConversationId, settings, State.SelectedModel);
                    await FollowConversationAsync(State.ConversationId);
                    await Messenger.SayAsync(State.ConversationId, rawCommand.Trim());
                    await RefreshConversationAsync();
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    LogOptional(error, "conversation-compact");
                    await Commit(State with { Status = "Could not compact conversation." });
                }
                return;

            case "pin":
                await Commit(InoModel.DecideSlashPin(State));
                return;

            case "rename":
                var renamed = InoModel.DecideSlashRename(State, arg);
                await Messenger.RenameSessionAsync(State.ConversationId, renamed.Title);
                await Commit(renamed);
                return;

            case "model":
                var nextModel = string.IsNullOrWhiteSpace(arg) ? KnownModels.Defaults.Device[ModelRole.Chat].Value : arg.Trim();
                var result = await ModelRuntime.ChooseModelAsync(nextModel, makeDefault: true, statusOverride: $"Switched model to {nextModel}");
                if (result.SelectedModel is { } modelId)
                {
                    await ReseatConversationAsync(modelId, State.ConversationId);
                    await Messenger.SetSessionModelAsync(State.ConversationId, modelId);
                    await Commit(InoModel.ModelSelected(State, modelId, result.Status));
                }
                else
                {
                    await Commit(State with { Error = result.ClearError ? null : State.Error, Status = result.Status });
                }
                return;

            default:
                await Commit(InoModel.DecideSlashHelp(State, cmd));
                return;
        }
    }

    private async Task RefreshConversationAsync()
    {
        // Each change reads the whole conversation (no incremental read from a seen revision); fine at today's thread lengths.
        var (incoming, linksJson, appManifests) = await ReadThreadInputsAsync(State.ConversationId);
        if (incoming is null) { return; }

        await Messenger.MarkReadAsync(State.ConversationId, incoming.Revision);

        var hadRunningOrPending = State.ActiveRunId is not null || State.Pending is not null;
        var next = InoModel.FromConversation(State, incoming) with
        {
            ActiveThreadHeader = InoConversationHeader.FromView(incoming),
        };
        if (next.Error?.Code == "provider-unavailable" && await ModelRuntime.IsMissingLocalOllamaAsync())
        {
            next = next with { Error = new InoError("no-provider") };
        }

        if (incoming.Active is null && hadRunningOrPending)
        {
            var lastCompleted = incoming.Runs.LastOrDefault(static r => !r.Posted && r.Status == AgentRunStatus.Completed);
            if (lastCompleted is not null && !string.Equals(next.LastCompletedRunId, lastCompleted.RunId, StringComparison.Ordinal))
            {
                await ModelRuntime.RecordComputeTokensAsync(ComputeRunTokens(lastCompleted));
                next = next with
                {
                    LastCompletedRunId = lastCompleted.RunId,
                    Approvals = await ReadApprovalsOrKeepAsync(next.Approvals),
                };
            }
        }

        if (InoThread.LatestCodeOrchestrationArtifact(incoming) is { FlowId.Length: > 0 } latestArtifact)
        {
            var unseenFlow = !string.Equals(next.LastAutoOpenedFlowId, latestArtifact.FlowId, StringComparison.Ordinal);
            if (unseenFlow)
            {
                next = next.OpenArtifactDrawer(latestArtifact) with { LastAutoOpenedFlowId = latestArtifact.FlowId };
            }
            else if (next.ActiveArtifact is { } existing && string.Equals(existing.FlowId, latestArtifact.FlowId, StringComparison.Ordinal))
            {
                var updated = latestArtifact with
                {
                    PinnedAppAlias = existing.PinnedAppAlias ?? latestArtifact.PinnedAppAlias,
                    PinError = existing.PinError,
                };
                if (!existing.Equals(updated)) { next = next with { ActiveArtifact = updated }; }
            }
        }

        await Commit(next, incoming, appManifests, linksJson);
    }

    private async Task StartConversationAsync()
    {
        var conversationId = InoModel.MintConversationId();
        await Messenger.OpenSessionAsync(conversationId);
        await FollowConversationAsync(conversationId);
        var runtime = await ReadRuntimeViewSafeAsync();
        var recents = await ReadRecentsOrKeepAsync(State.RecentConversations);
        await Commit(ApplyRuntimeView(InoModel.NewConversation(State, conversationId) with
        {
            RecentConversations = recents,
            ActiveThreadHeader = null,
            LastCompletedRunId = null,
        }, runtime));
        await EnsureSeatedFromSettingsAsync(conversationId);
        await RefreshConversationAsync();
    }

    private async Task SwitchConversationAsync(string? rawConversationId, bool allowSameThreadRefresh = false)
    {
        Rule[] rules = allowSameThreadRefresh
            ? [InoAppState.ValidThreadSelectionRule(rawConversationId)]
            : [InoAppState.ValidThreadSelectionRule(rawConversationId), State.DistinctThreadSelectionRule(rawConversationId)];
        if (Decision.Check("switch-conversation", rules) is { } refused)
        {
            await RecordRejectionAsync(refused.Rejection);
            return;
        }

        var conversationId = InoModel.ConversationIdOf(rawConversationId!);
        var specialist = await Specialists.ReadSpecialistProfileAsync(conversationId);

        await Messenger.OpenSessionAsync(conversationId, specialist?.Title);
        await FollowConversationAsync(conversationId);
        var runtime = await ReadRuntimeViewSafeAsync();
        var recents = await ReadRecentsOrKeepAsync(State.RecentConversations);
        var baseSwitched = InoModel.SwitchConversation(State, conversationId, recents);
        var nextState = ApplyRuntimeView(baseSwitched with
        {
            DraftPrompt = null,
            Title = specialist?.Title ?? baseSwitched.Title,
            ActiveSpecialistAppId = specialist?.AppId,
            ActiveSpecialistHandle = specialist?.Handle,
            ActiveSpecialistDescription = specialist?.Description,
            SpecialistStarters = specialist?.Starters ?? [],
            SpecialistPanelMode = null,
            SpecialistError = null,
            ActiveThreadHeader = null,
            LastCompletedRunId = null,
        }, runtime);
        await Commit(nextState);
        await EnsureSeatedFromSettingsAsync(conversationId);
        await RefreshConversationAsync();
    }

    private async Task EnsureSeatedFromSettingsAsync(string conversationId, UserSettingsState? cachedSettings = null, InoResolvedModel? resolvedModel = null)
    {
        var settings = cachedSettings ?? await ReadOptionalAsync<UserSettingsState?>("settings-read", null, ModelRuntime.ReadSettingsAsync);
        if (settings is null)
        {
            if (AgentAppPolicy.IsSpecialistConversationId(conversationId))
            {
                await Specialists.EnsureSpecialistSeatedAsync(conversationId, effectiveModel: null);
            }
            return;
        }

        var resolved = resolvedModel ?? await ModelRuntime.ResolveModelForSettingsAsync(settings);
        await EnsureSeatedAsync(conversationId, settings, resolved.EffectiveModel);
    }

    private Task EnsureSeatedAsync(string conversationId, UserSettingsState settings, string? effectiveModel)
        => AgentAppPolicy.IsSpecialistConversationId(conversationId)
            ? Specialists.EnsureSpecialistSeatedAsync(conversationId, effectiveModel)
            : Messenger.SeatInoAsync(conversationId, settings, effectiveModel);

    private async Task ReseatConversationAsync(string model, string conversationId)
    {
        var settings = await ReadOptionalAsync<UserSettingsState?>("settings-read", null, ModelRuntime.ReadSettingsAsync);
        await ModelRuntime.EnsureProfileContextAsync();
        if (settings is not null)
        {
            await EnsureSeatedAsync(conversationId, settings, model);
        }
    }

    private async Task RefreshApprovalsAsync(InoAppState? baseState = null, bool skipWhenBothEmpty = false)
    {
        var approvals = await ReadApprovalsOrKeepAsync(State.Approvals);
        var target = baseState ?? State;
        if (skipWhenBothEmpty && baseState is null && approvals.Length == 0 && target.Approvals.Length == 0) { return; }
        await Commit(target with { Approvals = approvals });
    }

    private async Task<InoRuntimeView> ReadRuntimeViewSafeAsync(UserSettingsState? settings = null)
        => await ReadOptionalAsync("model-runtime", new InoRuntimeView(null, VoiceAbilities.None, [], null), () => ModelRuntime.ReadRuntimeViewAsync(settings));

    private static InoAppState ApplyRuntimeView(InoAppState state, InoRuntimeView runtime)
        => state with
        {
            RuntimeVoice = runtime.Voice,
            PickerChoices = runtime.PickerChoices ?? state.PickerChoices,
            DetectedLocalModels = runtime.InstalledLocalModels.Length > 0 ? runtime.InstalledLocalModels : state.DetectedLocalModels,
            DetectedLocalModel = runtime.InstalledLocalModels.Length > 0 ? runtime.InstalledLocalModels[0] : state.DetectedLocalModel,
            ActiveModelDownloadNote = runtime.ActiveDownloadNote,
        };

    private async Task<Approval[]> ReadApprovalsOrKeepAsync(Approval[] fallback)
        => await Messenger.ReadApprovalsAsync() ?? fallback;

    private async Task<string[]> ReadGrantsOrKeepAsync(string[] fallback)
        => await Messenger.ReadGrantSummariesAsync() ?? fallback;

    private async Task<string[]> ReadRecentsOrKeepAsync(string[] fallback)
        => await Messenger.ReadRecentConversationsAsync() ?? fallback;

    private Task FollowConversationAsync(string conversationId)
        => TryOptionalAsync("conversation-synapses", () => Follow<IConversation, ConversationChanged>(InoModel.ConversationKeyOf(conversationId)));

    private static long ComputeRunTokens(AgentRun run)
    {
        if (run.Usage is { } usage)
        {
            var total = usage.TotalTokens ?? ((usage.InputTokens ?? 0L) + (usage.OutputTokens ?? 0L));
            if (total > 0) { return total; }
        }
        return Math.Max(1_000L, (run.Reply?.Length ?? 0) * 25L);
    }

    private static string? ExtractSendText(InoSend r) => string.IsNullOrWhiteSpace(r.EffectiveMessage) ? null : r.EffectiveMessage.Length > InoModel.MaxMessageChars ? r.EffectiveMessage : r.EffectiveMessage.Trim();
    private bool IsCurrentConversation(ConversationChanged? changed) => changed is not null && string.Equals(changed.Id.Value, State.ConversationId, StringComparison.Ordinal);
    private DateTimeOffset NowUtc() { if (Clock is not null) { return Clock.GetUtcNow(); } try { return Context.Time.GetUtcNow(); } catch (InvalidOperationException error) { LogOptional(error, "clock"); return TimeProvider.System.GetUtcNow(); } }
    private BrainId CurrentBrain { get { try { return Id.Brain; } catch (InvalidOperationException error) { LogOptional(error, "brain-id"); return default; } } }
    private async Task TryOptionalAsync(string target, Func<Task> action) { try { await action(); } catch (Exception error) when (error is not OperationCanceledException) { LogOptional(error, target); } }
    private async Task<T> ReadOptionalAsync<T>(string target, T fallback, Func<Task<T>> action) { try { return await action(); } catch (Exception error) when (error is not OperationCanceledException) { LogOptional(error, target); return fallback; } }
    private void LogOptional(Exception error, string target) { if (Logger is { } log) { InoLog.LogOptionalUnavailable(log, error, target); } }
}
