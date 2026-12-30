using System.Globalization;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Compute;
using IntoChat.Sdk.AI.Manifests;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Storage;
using IntoChat.Sdk.Tools.Work;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Controls;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Theme;
using IntoChat.Software.Chat.Contracts;
using IntoChat.Telemetry;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Software.Chat.Internal;

[GenerateSerializer, Alias("chat.screen-state")]
internal sealed record ChatScreenState(
    [property: Id(0)] string ActiveThreadId = "main",
    [property: Id(1)] string Status = "Ready",
    [property: Id(2)] string SearchQuery = "",
    [property: Id(3)] bool RouterPopoverOpen = false,
    [property: Id(4)] string SelectedModelId = "auto",
    [property: Id(5)] ComputeQuotaNotice? ActiveQuota = null,
    [property: Id(6)] string? DismissedSoftWarningPeriodKey = null)
{
    public ChatScreenState() : this("main", "Ready") { }
}

[Signal("chat.screen.send")]
public sealed record ChatScreenSendPrompt(string Value = "") : Signal;

[Signal("chat.screen.retry-message")]
public sealed record ChatScreenRetryMessage(string Value = "") : Signal;

[Signal("chat.screen.edit-failed-message")]
public sealed record ChatScreenEditFailedMessage(string Value = "") : Signal;

[Signal("chat.screen.remove-failed-message")]
public sealed record ChatScreenRemoveFailedMessage(string Value = "") : Signal;

[Signal("chat.screen.refresh-thread")]
public sealed record ChatScreenRefreshThread : Signal;

[Signal("chat.screen.dismiss-error")]
public sealed record ChatScreenDismissError : Signal;

[Signal("chat.screen.stop")]
public sealed record ChatScreenStopTurn : Signal;

[Signal("chat.screen.new")]
public sealed record ChatScreenNewThread : Signal;

[Signal("chat.screen.select-thread")]
public sealed record ChatScreenSelectThread(string Value = "") : Signal;

[Signal("chat.screen.delete-thread")]
public sealed record ChatScreenDeleteThread(string Value = "") : Signal;

[Signal("chat.screen.search")]
public sealed record ChatScreenSearchThreads(string Value = "") : Signal;

[Signal("chat.screen.search-scope")]
public sealed record ChatScreenSetSearchScope(string Value = "") : Signal;

[Signal("chat.screen.toggle-router")]
public sealed record ChatScreenToggleRouter : Signal;

[Signal("chat.screen.select-model")]
public sealed record ChatScreenSelectModel(string Value = "") : Signal;

[Signal("chat.screen.install-model")]
public sealed record ChatScreenInstallModel(string Value = "") : Signal;

[Signal("chat.screen.approve-card")]
public sealed record ChatScreenApproveCard(string Value = "") : Signal;

[Signal("chat.screen.deny-card")]
public sealed record ChatScreenDenyCard(string Value = "") : Signal;

[Signal("chat.screen.toggle-activity")]
public sealed record ChatScreenToggleActivity : Signal;

[Signal("chat.screen.activity-action")]
public sealed record ChatScreenActivityAction(string Value = "") : Signal;

[Signal("chat.screen.mark-notification-read")]
public sealed record ChatScreenMarkNotificationRead(string Value = "") : Signal;

[Signal("chat.screen.mark-all-notifications-read")]
public sealed record ChatScreenMarkAllNotificationsRead : Signal;

[Signal("chat.screen.attach-file")]
public sealed record ChatScreenAttachFile(string Value = "") : Signal;

[Signal("chat.screen.toggle-voice")]
public sealed record ChatScreenToggleVoice : Signal;

[Signal("chat.screen.dismiss-quota-warning")]
public sealed record ChatScreenDismissQuotaWarning : Signal;

[Signal("chat.screen.switch-to-local")]
public sealed record ChatScreenSwitchToLocal : Signal;

[Signal("chat.screen.start-edit-message")]
public sealed record ChatScreenStartEditMessage(string Value = "") : Signal;

[Signal("chat.screen.save-edit-message")]
public sealed record ChatScreenSaveEditMessage(string Value = "") : Signal;

[Signal("chat.screen.cancel-edit-message")]
public sealed record ChatScreenCancelEditMessage : Signal;

[Signal("chat.screen.delete-message")]
public sealed record ChatScreenDeleteMessage(string Value = "") : Signal;

[GrainType("app.ino")]
[Screen("app.ino", Title = "Chat", Icon = "messages-square", Category = "System", Dock = 0)]
internal sealed partial class ChatScreen : Screen<ChatScreenState>, IConversationObserver
{
    private ILogger? _logger;
    private ILogger Logger => _logger ??= (IsAttached ? Services.GetService<ILoggerFactory>()?.CreateLogger<ChatScreen>() : null) ?? (ILogger)NullLogger.Instance;
    private string _searchQuery = string.Empty;
    private ChatSearchScope _searchScope = ChatSearchScope.Active;
    private ChatSearchHitDto[] _searchHits = [];
    private bool _searchPending;
    private long _searchGeneration;
    private IGrainTimer? _searchDebounceTimer;
    private CancellationTokenSource? _detachedSearchCts;
    private string? _focusedEntryId;
    private bool _routerPopoverOpen;
    private bool _activityOpen;
    private readonly List<string> _attachments = [];
    private bool _voiceDictationActive;
    private ActivityRunningEntry[] _runningActivities = [];
    private ActivityNotificationEntry[] _notifications = [];
    private string _assistantName = "Ino";
    private string _ownerName = "Owner";
    private ModelProviderStatusDto[] _providers = [];
    private ChatThreadSummaryDto[] _threads = [];
    private ChatMessageDto[] _messages = [];
    private string? _activeRunId;
    private string? _editingEntryId;
    private string _streamText = string.Empty;
    private string _streamThinking = string.Empty;
    private List<ChatToolCallDto> _streamTools = [];
    private AgentTaskProgressDto? _activeProgress;

    private sealed record PendingUserMessage(
        string ClientMessageId,
        string Text,
        string[] Attachments,
        bool Failed,
        string? ErrorText,
        bool IsRetrying);

    private sealed record ThreadErrorState(
        string Message,
        string? FailedClientMessageId = null,
        bool CanRetry = true);

    private readonly Dictionary<string, List<PendingUserMessage>> _pendingByThread = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ThreadErrorState> _errorByThread = new(StringComparer.Ordinal);
    private string? _composerDraft;
    private int _composerDraftRevision;
    private string? _subscribedThreadId;
    private IGrainTimer? _subscriptionRenewTimer;
    private IGrainTimer? _flushTimer;
    private bool _flushPending;
    private ComputeQuotaNotice? _activeQuota;

    internal Func<string, PostMessageCommand, Task<ChatMessageDto>>? PostMessageOverride { get; set; }
    internal Func<string, Task<ChatThreadPageDto>>? ReadPageOverride { get; set; }
    internal Func<string, ChatSearchScope, CancellationToken, Task<ChatSearchResultDto>>? SearchOverride { get; set; }
    internal TimeSpan SearchDebounceDelay { get; set; } = TimeSpan.FromMilliseconds(150);

    [ActivatorUtilitiesConstructor]
    public ChatScreen(
        [PersistentState("chat-screen", "brain-state")] IPersistentState<ChatScreenState> state)
        : base(state)
    {
    }

    public static SoftwareAppPackage Bundle => SoftwareAppPackage.FromScreen<ChatScreen>(
        "ino",
        "1.0.0",
        description: "IntoChat AI Chat & Unified Messenger with Provider Router Popover, Live Task Progress, and Inline Neuron UI Cards.",
        operations:
        [
            new("open", "Open Chat workspace."),
            new("send", "Send a message to Assistant."),
        ]);

    public override async Task OnActivateAsync(CancellationToken cancellationToken)
    {
        await base.OnActivateAsync(cancellationToken);
        await RefreshFromDomainAsync(State, persistState: false);
    }

    protected override async Task OnViewObserverSubscribedAsync(int count)
    {
        _ = count;
        await RefreshFromDomainAsync(State, persistState: false);
        await EnsureConversationSubscriptionAsync(State.ActiveThreadId);
    }

    protected override Task OnViewObserverUnsubscribedAsync(int count)
    {
        _ = count;
        return UnsubscribeConversationAsync();
    }

    public override async Task OnDeactivateAsync(DeactivationReason reason, CancellationToken cancellationToken)
    {
        CancelPendingSearch();
        _flushTimer?.Dispose();
        _flushTimer = null;
        _subscriptionRenewTimer?.Dispose();
        _subscriptionRenewTimer = null;
        await UnsubscribeConversationAsync();
        await base.OnDeactivateAsync(reason, cancellationToken);
    }

    public Task OnStreamEvent(AgentTurnStreamEvent ev)
    {
        _activeRunId = ev.ReplyId;
        switch (ev.Kind)
        {
            case AgentTurnEventKind.TextDelta when !string.IsNullOrEmpty(ev.Text):
                _streamText += ev.Text;
                break;
            case AgentTurnEventKind.ThinkingDelta when !string.IsNullOrEmpty(ev.Text):
                _streamThinking += ev.Text;
                break;
            case AgentTurnEventKind.TaskProgressUpdated when ev.Progress is not null:
                _activeProgress = ev.Progress;
                break;
            case AgentTurnEventKind.QuotaUpdated when ev.Quota is not null:
                _activeQuota = ev.Quota;
                break;
            case AgentTurnEventKind.ToolCallStarted:
                _streamTools.Add(new ChatToolCallDto(
                    ev.CallId ?? Guid.NewGuid().ToString("N"),
                    ev.ToolName ?? "tool",
                    ev.ArgumentsJson ?? "{}",
                    "running",
                    null));
                break;
            case AgentTurnEventKind.ToolCallCompleted:
                {
                    var idx = _streamTools.FindIndex(t => string.Equals(t.CallId, ev.CallId, StringComparison.Ordinal));
                    var status = ev.Succeeded == false ? "failed" : "completed";
                    if (idx >= 0)
                    {
                        _streamTools[idx] = _streamTools[idx] with { Status = status, OutputPreview = ev.Text };
                    }
                    else
                    {
                        _streamTools.Add(new ChatToolCallDto(ev.CallId ?? "tool", ev.ToolName ?? "tool", ev.ArgumentsJson ?? "{}", status, ev.Text));
                    }

                    break;
                }
            case AgentTurnEventKind.ToolApprovalRequested:
                {
                    var idx = _streamTools.FindIndex(t => string.Equals(t.CallId, ev.CallId, StringComparison.Ordinal));
                    if (idx >= 0)
                    {
                        _streamTools[idx] = _streamTools[idx] with { Status = "approval_required" };
                    }
                    else
                    {
                        _streamTools.Add(new ChatToolCallDto(
                            ev.CallId ?? Guid.NewGuid().ToString("N"),
                            ev.ToolName ?? "tool",
                            ev.ArgumentsJson ?? "{}",
                            "approval_required",
                            ev.Text));
                    }

                    break;
                }
        }

        ScheduleCoalescedFlush();
        return Task.CompletedTask;
    }

    public Task OnConversationChanged(long revision)
    {
        _ = revision;
        CancelPendingFlush();
        return RefreshSafelyAsync();
    }

    private async Task RefreshSafelyAsync()
    {
        try
        {
            await RefreshFromDomainAsync(State, persistState: false, conversationOnly: true);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            LogRefreshFailed(Logger, ex);
        }
    }

    private void CancelPendingFlush()
    {
        _flushPending = false;
        _flushTimer?.Dispose();
        _flushTimer = null;
    }

    private void ScheduleCoalescedFlush()
    {
        if (_flushPending) { return; }
        _flushPending = true;
        _flushTimer?.Dispose();
        _flushTimer = this.RegisterGrainTimer(
            static async (self, _) =>
            {
                try
                {
                    self._flushPending = false;
                    self._flushTimer?.Dispose();
                    self._flushTimer = null;
                    await self.ShowEphemeral(self.State);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    LogFlushFailed(self.Logger, ex);
                }
            },
            this,
            new GrainTimerCreationOptions
            {
                DueTime = TimeSpan.FromMilliseconds(60),
                Period = Timeout.InfiniteTimeSpan,
            });
    }

    [On]
    public async Task On(ChatScreenSendPrompt msg)
    {
        var prompt = (msg.Value ?? string.Empty).Trim();
        var attachments = _attachments.Count > 0 ? _attachments.ToArray() : [];
        if (prompt.Length == 0 && attachments.Length == 0) { return; }

        var threadId = ActiveThreadIdOrDefault();
        _editingEntryId = null;
        _focusedEntryId = null;
        _attachments.Clear();
        _composerDraft = null;
        ClearSendErrorIfPresent(threadId);

        var clientMessageId = $"cm-{Guid.NewGuid():N}";
        var pending = new PendingUserMessage(
            ClientMessageId: clientMessageId,
            Text: prompt,
            Attachments: attachments,
            Failed: false,
            ErrorText: null,
            IsRetrying: true);
        GetOrCreatePendingList(threadId).Add(pending);
        await ShowEphemeral(State with { ActiveThreadId = threadId, Status = "Sending…" });

        await SendPendingEntryAsync(threadId, clientMessageId);
    }

    [On]
    public async Task On(ChatScreenRetryMessage msg)
    {
        var threadId = ActiveThreadIdOrDefault();
        if (!_pendingByThread.TryGetValue(threadId, out var list) || list.Count == 0) { return; }

        var requestedId = (msg.Value ?? string.Empty).Trim();
        var idx = requestedId.Length > 0
            ? list.FindIndex(p => string.Equals(p.ClientMessageId, requestedId, StringComparison.Ordinal))
            : list.FindLastIndex(static p => p.Failed);
        if (idx < 0) { return; }

        var current = list[idx];
        if (current.IsRetrying) { return; }

        list[idx] = current with { Failed = false, ErrorText = null, IsRetrying = true };
        ClearSendErrorIfMatches(threadId, current.ClientMessageId);
        await ShowEphemeral(State with { ActiveThreadId = threadId, Status = "Retrying…" });

        await SendPendingEntryAsync(threadId, current.ClientMessageId);
    }

    [On]
    public Task On(ChatScreenEditFailedMessage msg)
    {
        var threadId = ActiveThreadIdOrDefault();
        if (!_pendingByThread.TryGetValue(threadId, out var list) || list.Count == 0)
        {
            return Task.CompletedTask;
        }

        var requestedId = (msg.Value ?? string.Empty).Trim();
        var idx = requestedId.Length > 0
            ? list.FindIndex(p => string.Equals(p.ClientMessageId, requestedId, StringComparison.Ordinal))
            : list.FindLastIndex(static p => p.Failed);
        if (idx < 0) { return Task.CompletedTask; }

        var entry = list[idx];
        if (entry.IsRetrying) { return Task.CompletedTask; }

        list.RemoveAt(idx);
        if (list.Count == 0) { _pendingByThread.Remove(threadId); }

        _composerDraft = entry.Text;
        _composerDraftRevision++;
        foreach (var att in entry.Attachments)
        {
            if (!_attachments.Any(a => string.Equals(a, att, StringComparison.OrdinalIgnoreCase)))
            {
                _attachments.Add(att);
            }
        }

        SyncThreadSendError(threadId);
        return ShowEphemeral(State with { ActiveThreadId = threadId, Status = "Draft restored" });
    }

    [On]
    public Task On(ChatScreenRemoveFailedMessage msg)
    {
        var threadId = ActiveThreadIdOrDefault();
        if (!_pendingByThread.TryGetValue(threadId, out var list) || list.Count == 0)
        {
            return Task.CompletedTask;
        }

        var requestedId = (msg.Value ?? string.Empty).Trim();
        var idx = requestedId.Length > 0
            ? list.FindIndex(p => string.Equals(p.ClientMessageId, requestedId, StringComparison.Ordinal))
            : list.FindLastIndex(static p => p.Failed);
        if (idx < 0) { return Task.CompletedTask; }

        list.RemoveAt(idx);
        if (list.Count == 0) { _pendingByThread.Remove(threadId); }

        SyncThreadSendError(threadId);
        return ShowEphemeral(State with { ActiveThreadId = threadId, Status = "Ready" });
    }

    [On]
    public async Task On(ChatScreenRefreshThread _)
    {
        var threadId = ActiveThreadIdOrDefault();
        if (_errorByThread.TryGetValue(threadId, out var err) && err.FailedClientMessageId is null)
        {
            _errorByThread.Remove(threadId);
        }

        await RefreshFromDomainAsync(State, persistState: false);
    }

    [On]
    public Task On(ChatScreenDismissError _)
    {
        _errorByThread.Remove(ActiveThreadIdOrDefault());
        return ShowEphemeral(State);
    }

    private async Task SendPendingEntryAsync(string threadId, string clientMessageId)
    {
        if (!_pendingByThread.TryGetValue(threadId, out var list)) { return; }
        var idx = list.FindIndex(p => string.Equals(p.ClientMessageId, clientMessageId, StringComparison.Ordinal));
        if (idx < 0) { return; }

        var entry = list[idx];
        var command = new PostMessageCommand(
            Text: entry.Text,
            ClientMessageId: entry.ClientMessageId,
            AttachmentPaths: entry.Attachments.Length > 0 ? entry.Attachments : null);

        try
        {
            if (PostMessageOverride is not null)
            {
                _ = await PostMessageOverride(threadId, command);
            }
            else if (IsAttached)
            {
                var conv = ResolveContract<IConversation>(new NeuronId(Id.Brain, IConversation.TypeName, threadId));
                _ = await conv.PostUserMessageAsync(command);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogSendFailed(Logger, threadId, ex);
            var friendly = FormatFriendlyError(ex, isSend: true);
            if (_pendingByThread.TryGetValue(threadId, out var currentList))
            {
                var currentIdx = currentList.FindIndex(p => string.Equals(p.ClientMessageId, clientMessageId, StringComparison.Ordinal));
                if (currentIdx >= 0)
                {
                    currentList[currentIdx] = currentList[currentIdx] with
                    {
                        Failed = true,
                        IsRetrying = false,
                        ErrorText = friendly,
                    };
                }
            }

            _errorByThread[threadId] = new ThreadErrorState(friendly, clientMessageId, CanRetry: true);
            await ShowEphemeral(State with { ActiveThreadId = threadId, Status = "Send failed" });
            return;
        }

        RemovePendingByClientId(threadId, clientMessageId);
        SyncThreadSendError(threadId);

        await RefreshFromDomainAsync(State with { ActiveThreadId = threadId, Status = "Sent" }, persistState: true);
        await EnsureConversationSubscriptionAsync(threadId);
    }

    [On]
    public async Task On(ChatScreenStopTurn _)
    {
        var threadId = string.IsNullOrWhiteSpace(State.ActiveThreadId) ? "main" : State.ActiveThreadId;
        if (IsAttached)
        {
            var conv = ResolveContract<IConversation>(new NeuronId(Id.Brain, IConversation.TypeName, threadId));
            await conv.StopActiveTurnAsync();
        }

        _activeRunId = null;
        await RefreshFromDomainAsync(State, persistState: false);
    }

    [On]
    public async Task On(ChatScreenNewThread _)
    {
        var nextId = $"c-{Guid.NewGuid():N}";
        if (IsAttached)
        {
            var history = ResolveContract<IChatHistory>(new NeuronId(Id.Brain, IChatHistory.TypeName, ChatDefaults.HistoryDefaultKey));
            var created = await history.CreateAssistantThreadAsync("New chat", ChatDefaults.DefaultAgentId);
            nextId = created.Id;
        }

        _editingEntryId = null;
        _focusedEntryId = null;
        ClearStreamBuffers();
        await RefreshFromDomainAsync(State with { ActiveThreadId = nextId, Status = "Ready" }, persistState: true);
        await EnsureConversationSubscriptionAsync(nextId);
    }

    [On]
    public async Task On(ChatScreenSelectThread msg)
    {
        var raw = (msg.Value ?? string.Empty).Trim();
        if (raw.Length == 0) { return; }

        var parts = raw.Split('|', 2, StringSplitOptions.TrimEntries);
        var id = parts[0];
        if (id.Length == 0) { return; }

        _focusedEntryId = parts.Length > 1 && parts[1].Length > 0 ? parts[1] : null;
        _editingEntryId = null;
        ClearStreamBuffers();
        await RefreshFromDomainAsync(State with { ActiveThreadId = id }, persistState: true);
        await EnsureConversationSubscriptionAsync(id);
    }

    [On]
    public async Task On(ChatScreenDeleteThread msg)
    {
        var id = (msg.Value ?? string.Empty).Trim();
        if (id.Length == 0) { return; }
        if (IsAttached)
        {
            var history = ResolveContract<IChatHistory>(new NeuronId(Id.Brain, IChatHistory.TypeName, ChatDefaults.HistoryDefaultKey));
            await history.DeleteThreadAsync(id);
        }

        _editingEntryId = null;
        _pendingByThread.Remove(id);
        _errorByThread.Remove(id);
        var nextActive = string.Equals(State.ActiveThreadId, id, StringComparison.Ordinal) ? "main" : State.ActiveThreadId;
        await RefreshFromDomainAsync(State with { ActiveThreadId = nextActive }, persistState: true);
        await EnsureConversationSubscriptionAsync(nextActive);
    }

    [On]
    public async Task On(ChatScreenSearchThreads msg)
    {
        _searchQuery = msg.Value ?? string.Empty;
        var trimmed = _searchQuery.Trim();
        var generation = ++_searchGeneration;
        CancelPendingSearch();

        if (trimmed.Length == 0)
        {
            _searchHits = [];
            _searchPending = false;
            await ShowEphemeral(State);
            return;
        }

        _searchPending = true;
        await ShowEphemeral(State);
        await ScheduleDebouncedSearchAsync(trimmed, _searchScope, generation);
    }

    [On]
    public async Task On(ChatScreenSetSearchScope msg)
    {
        _searchScope = ParseSearchScope(msg.Value);
        var trimmed = _searchQuery.Trim();
        var generation = ++_searchGeneration;
        CancelPendingSearch();

        if (trimmed.Length > 0)
        {
            _searchPending = true;
            await ShowEphemeral(State);
            await ExecuteSearchAsync(trimmed, _searchScope, generation);
            return;
        }

        _searchHits = [];
        _searchPending = false;
        await RefreshFromDomainAsync(State, persistState: false, conversationOnly: true);
    }

    private static ChatSearchScope ParseSearchScope(string? value) => (value ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        "archived" => ChatSearchScope.Archived,
        "all" => ChatSearchScope.All,
        _ => ChatSearchScope.Active,
    };

    private void CancelPendingSearch()
    {
        _searchDebounceTimer?.Dispose();
        _searchDebounceTimer = null;
        _detachedSearchCts?.Cancel();
        _detachedSearchCts?.Dispose();
        _detachedSearchCts = null;
    }

    private Task ScheduleDebouncedSearchAsync(string query, ChatSearchScope scope, long generation)
    {
        if (SearchDebounceDelay <= TimeSpan.Zero)
        {
            return ExecuteSearchAsync(query, scope, generation);
        }

        if (IsAttached && GrainContext is not null)
        {
            _searchDebounceTimer = this.RegisterGrainTimer(
                static async (state, _) =>
                {
                    var (self, q, sc, gen) = state;
                    self._searchDebounceTimer?.Dispose();
                    self._searchDebounceTimer = null;
                    await self.ExecuteSearchAsync(q, sc, gen);
                },
                (this, query, scope, generation),
                new GrainTimerCreationOptions
                {
                    DueTime = SearchDebounceDelay,
                    Period = Timeout.InfiniteTimeSpan,
                });
            return Task.CompletedTask;
        }

        var cts = new CancellationTokenSource();
        _detachedSearchCts = cts;
        _ = RunDetachedDebouncedSearchAsync(query, scope, generation, cts.Token);
        return Task.CompletedTask;
    }

    private async Task RunDetachedDebouncedSearchAsync(string query, ChatSearchScope scope, long generation, CancellationToken ct)
    {
        try
        {
            await Task.Delay(SearchDebounceDelay, ct);
            if (!ct.IsCancellationRequested)
            {
                await ExecuteSearchAsync(query, scope, generation);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task ExecuteSearchAsync(string query, ChatSearchScope scope, long generation)
    {
        if (generation != _searchGeneration)
        {
            return;
        }

        ChatSearchHitDto[] hits = [];
        try
        {
            if (SearchOverride is not null)
            {
                var res = await SearchOverride(query, scope, CancellationToken.None);
                hits = res.Hits;
            }
            else if (IsAttached)
            {
                var search = ResolveContract<IChatSearch>(ChatDefaults.HistoryId(Id.Brain));
                var res = await search.SearchAsync(query, scope, limit: 30);
                hits = res.Hits;
            }
            else
            {
                hits = FilterThreadsByScope(_threads, scope)
                    .Where(t => t.Title.Contains(query, StringComparison.OrdinalIgnoreCase)
                        || (t.LastPreview?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false))
                    .Select(t => new ChatSearchHitDto(t.Id, t.Title, null, null, t.LastPreview ?? t.Title, t.UpdatedAt, t.Archived, 1.0))
                    .ToArray();
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogDomainReadFailed(Logger, "search", ex);
        }

        if (generation != _searchGeneration)
        {
            return;
        }

        _searchHits = hits;
        _searchPending = false;
        await ShowEphemeral(State);
    }

    private static ChatThreadSummaryDto[] FilterThreadsByScope(ChatThreadSummaryDto[] threads, ChatSearchScope scope) => scope switch
    {
        ChatSearchScope.Archived => threads.Where(static t => t.Archived).ToArray(),
        ChatSearchScope.All => threads,
        _ => threads.Where(static t => !t.Archived).ToArray(),
    };

    [On]
    public async Task On(ChatScreenToggleRouter _)
    {
        _routerPopoverOpen = !_routerPopoverOpen;
        await RefreshFromDomainAsync(State, persistState: false);
    }

    [On]
    public async Task On(ChatScreenSelectModel msg)
    {
        var modelId = string.IsNullOrWhiteSpace(msg.Value) ? "auto" : msg.Value.Trim();
        _routerPopoverOpen = false;
        if (IsAttached)
        {
            try
            {
                var models = ResolveContract<IModelRegistry>(new NeuronId(Id.Brain, IModelRegistry.TypeName, IModelRegistry.DefaultKey));
                _ = await models.SelectRouterModelAsync(modelId);
            }
            catch (InvalidOperationException)
            {
            }
        }
        else
        {
            IntoChatTelemetry.AiRouterSelectedProvider.Add(1, new KeyValuePair<string, object?>("model", modelId));
        }

        await RefreshFromDomainAsync(State with { SelectedModelId = modelId }, persistState: true);
    }

    [On]
    public async Task On(ChatScreenInstallModel msg)
    {
        var modelId = (msg.Value ?? string.Empty).Trim();
        if (modelId.Length == 0) { return; }

        IntoChatTelemetry.UiPickerOneClickInstall.Add(1, new KeyValuePair<string, object?>("model", modelId));
        _routerPopoverOpen = false;
        if (IsAttached)
        {
            try
            {
                var prov = ResolveContract<IModelProvisioner>(new NeuronId(Id.Brain, IModelProvisioner.TypeName, IModelProvisioner.DefaultKey));
                _ = await prov.EnsureInstalledAsync(new ModelId(modelId), promoteRoleWhenReady: true);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _ = ex;
            }
        }

        await RefreshFromDomainAsync(State with { Status = $"Installing {modelId}…" }, persistState: false);
    }

    [On]
    public Task On(ChatScreenApproveCard msg) => AnswerCardAsync(msg.Value, approved: true);

    [On]
    public Task On(ChatScreenDenyCard msg) => AnswerCardAsync(msg.Value, approved: false);

    [On]
    public async Task On(ChatScreenToggleActivity _)
    {
        _activityOpen = !_activityOpen;
        await RefreshFromDomainAsync(State, persistState: false);
    }

    [On]
    public async Task On(ChatScreenActivityAction msg)
    {
        var parts = (msg.Value ?? string.Empty).Split('|', 3, StringSplitOptions.TrimEntries);
        if (parts.Length == 3 && IsAttached)
        {
            var kind = parts[0].ToLowerInvariant();
            var id = parts[1];
            var action = parts[2].ToLowerInvariant();
            try
            {
                if (kind == "transfer")
                {
                    var prov = ResolveContract<IModelProvisioner>(new NeuronId(Id.Brain, IModelProvisioner.TypeName, IModelProvisioner.DefaultKey));
                    var mid = new ModelId(id);
                    if (action == "pause") { await prov.PauseAsync(mid); }
                    else if (action == "resume") { await prov.ResumeAsync(mid); }
                    else if (action is "cancel" or "uninstall") { await prov.UninstallAsync(mid); }
                }
                else if (kind == "orchestration")
                {
                    var orch = ResolveContract<IOrchestrator>(new NeuronId(Id.Brain, "ai.orchestrator", "index"));
                    _ = await orch.Steer(id, new OrchestrationSteerRequest(action));
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _ = ex;
            }
        }

        await RefreshFromDomainAsync(State, persistState: false);
    }

    [On]
    public async Task On(ChatScreenMarkNotificationRead msg)
    {
        var id = (msg.Value ?? string.Empty).Trim();
        if (id.Length > 0 && IsAttached)
        {
            try
            {
                await ResolveContract<INotificationsInbox>(INotificationsInbox.Key(Id.Brain.Value)).MarkReadAsync(id);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _ = ex;
            }
        }

        await RefreshFromDomainAsync(State, persistState: false);
    }

    [On]
    public async Task On(ChatScreenMarkAllNotificationsRead signal)
    {
        _ = signal;
        if (IsAttached)
        {
            try
            {
                await ResolveContract<INotificationsInbox>(INotificationsInbox.Key(Id.Brain.Value)).MarkAllReadAsync();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _ = ex;
            }
        }

        await RefreshFromDomainAsync(State, persistState: false);
    }

    private async Task AnswerCardAsync(string? cardId, bool approved)
    {
        var id = (cardId ?? string.Empty).Trim();
        if (id.Length == 0) { return; }
        if (IsAttached)
        {
            var threadId = string.IsNullOrWhiteSpace(State.ActiveThreadId) ? "main" : State.ActiveThreadId;
            var conv = ResolveContract<IConversation>(new NeuronId(Id.Brain, IConversation.TypeName, threadId));
            await conv.AnswerCardAsync(id, approved);
        }

        await RefreshFromDomainAsync(State with { Status = approved ? "Approved" : "Rejected" }, persistState: false);
    }

    private void ClearStreamBuffers()
    {
        _activeRunId = null;
        _streamText = string.Empty;
        _streamThinking = string.Empty;
        _streamTools = [];
        _activeProgress = null;
    }

    private async Task EnsureConversationSubscriptionAsync(string threadId)
    {
        if (!IsAttached || GrainContext is null) { return; }
        if (!HasViewObservers)
        {
            await UnsubscribeConversationAsync();
            return;
        }
        var normalized = string.IsNullOrWhiteSpace(threadId) ? "main" : threadId.Trim();
        if (string.Equals(_subscribedThreadId, normalized, StringComparison.Ordinal)) { return; }

        await UnsubscribeConversationAsync();
        try
        {
            var conv = ResolveContract<IConversation>(new NeuronId(Id.Brain, IConversation.TypeName, normalized));
            await conv.SubscribeAsync(this.AsReference<IConversationObserver>());
            _subscribedThreadId = normalized;
            _subscriptionRenewTimer?.Dispose();
            _subscriptionRenewTimer = this.RegisterGrainTimer(
                static async (self, _) => await self.RenewConversationSubscriptionAsync(),
                this,
                new GrainTimerCreationOptions
                {
                    DueTime = TimeSpan.FromMinutes(3),
                    Period = TimeSpan.FromMinutes(3),
                    KeepAlive = false,
                });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogSubscriptionFailed(Logger, normalized, ex);
        }
    }

    private async Task RenewConversationSubscriptionAsync()
    {
        if (!IsAttached || GrainContext is null || string.IsNullOrWhiteSpace(_subscribedThreadId)) { return; }
        try
        {
            var conv = ResolveContract<IConversation>(new NeuronId(Id.Brain, IConversation.TypeName, _subscribedThreadId));
            await conv.SubscribeAsync(this.AsReference<IConversationObserver>());
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogSubscriptionFailed(Logger, _subscribedThreadId, ex);
        }
    }

    private async Task UnsubscribeConversationAsync()
    {
        _subscriptionRenewTimer?.Dispose();
        _subscriptionRenewTimer = null;
        if (!IsAttached || GrainContext is null || string.IsNullOrWhiteSpace(_subscribedThreadId)) { return; }
        var prev = _subscribedThreadId;
        _subscribedThreadId = null;
        try
        {
            var conv = ResolveContract<IConversation>(new NeuronId(Id.Brain, IConversation.TypeName, prev));
            await conv.UnsubscribeAsync(this.AsReference<IConversationObserver>());
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogSubscriptionFailed(Logger, prev, ex);
        }
    }

    private async Task RefreshFromDomainAsync(ChatScreenState seed, bool persistState, bool conversationOnly = false)
    {
        CancelPendingFlush();
        var selectedModel = string.IsNullOrWhiteSpace(seed.SelectedModelId) ? "auto" : seed.SelectedModelId;
        var threadId = string.IsNullOrWhiteSpace(seed.ActiveThreadId) ? "main" : seed.ActiveThreadId;

        if (ReadPageOverride is not null && !IsAttached)
        {
            try
            {
                var overridePage = await ReadPageOverride(threadId);
                ApplyConversationPage(threadId, overridePage);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogDomainReadFailed(Logger, "conversation", ex);
                SetThreadLoadError(threadId, ex);
            }
        }
        else if (IsAttached)
        {
            async Task<ChatHistorySnapshotDto?> ReadHistoryAsync()
            {
                try { return await ResolveContract<IChatHistory>(new NeuronId(Id.Brain, IChatHistory.TypeName, ChatDefaults.HistoryDefaultKey)).ReadHistoryAsync(includeArchived: _searchScope != ChatSearchScope.Active); }
                catch (Exception ex) when (ex is not OperationCanceledException) { LogDomainReadFailed(Logger, "history", ex); return null; }
            }

            async Task<(ChatThreadPageDto? Page, Exception? Error)> ReadPageAsync()
            {
                try
                {
                    var page = ReadPageOverride is not null
                        ? await ReadPageOverride(threadId)
                        : await ResolveContract<IConversation>(new NeuronId(Id.Brain, IConversation.TypeName, threadId)).ReadPageAsync();
                    return (page, null);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    LogDomainReadFailed(Logger, "conversation", ex);
                    return (null, ex);
                }
            }

            if (conversationOnly && _providers.Length > 0)
            {
                var narrowHistoryTask = ReadHistoryAsync();
                var narrowPageTask = ReadPageAsync();
                await Task.WhenAll(narrowHistoryTask, narrowPageTask);

                if (narrowHistoryTask.Result is { } narrowShelf)
                {
                    _threads = narrowShelf.Threads;
                }

                if (narrowPageTask.Result.Page is { } narrowPage)
                {
                    ApplyConversationPage(threadId, narrowPage);
                }
                else if (narrowPageTask.Result.Error is { } narrowErr)
                {
                    SetThreadLoadError(threadId, narrowErr);
                }
            }
            else
            {
                async Task<ProviderRouterSnapshotDto?> ReadRouterAsync()
                {
                    try { return await ResolveContract<IModelRegistry>(new NeuronId(Id.Brain, IModelRegistry.TypeName, IModelRegistry.DefaultKey)).ReadRouterAsync(); }
                    catch (Exception ex) when (ex is not OperationCanceledException) { LogDomainReadFailed(Logger, "router", ex); return null; }
                }

                async Task<string?> ReadAssistantNameAsync()
                {
                    try
                    {
                        var def = await ResolveContract<IAgentDirectory>(new NeuronId(Id.Brain, IAgentDirectory.TypeName, IAgentDirectory.DefaultKey)).GetPrimaryAsync();
                        return !string.IsNullOrWhiteSpace(def.DisplayName) ? def.DisplayName.Trim() : null;
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException) { LogDomainReadFailed(Logger, "assistant", ex); return null; }
                }

                async Task<string?> ReadOwnerNameAsync()
                {
                    try
                    {
                        var s = await ResolveContract<IUserSettings>(new NeuronId(Id.Brain, "os.settings", IUserSettings.DefaultKey)).Read();
                        return !string.IsNullOrWhiteSpace(s.DisplayName) ? s.DisplayName.Trim() : null;
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException) { LogDomainReadFailed(Logger, "owner", ex); return null; }
                }

                async Task<TransferSnapshot[]> ReadTransfersAsync()
                {
                    try { return await ResolveContract<IModelProvisioner>(new NeuronId(Id.Brain, IModelProvisioner.TypeName, IModelProvisioner.DefaultKey)).ListTransfersAsync(); }
                    catch (Exception ex) when (ex is not OperationCanceledException) { LogDomainReadFailed(Logger, "transfers", ex); return []; }
                }

                async Task<OrchestrationRunDto[]> ReadOrchestrationsAsync()
                {
                    try { return await ResolveContract<IOrchestrator>(new NeuronId(Id.Brain, "ai.orchestrator", "index")).Active(); }
                    catch (Exception ex) when (ex is not OperationCanceledException) { LogDomainReadFailed(Logger, "orchestrations", ex); return []; }
                }

                async Task<ActivityNotificationEntry[]> ReadNotificationsAsync()
                {
                    try
                    {
                        var items = await ResolveContract<INotificationsInbox>(INotificationsInbox.Key(Id.Brain.Value)).ListAsync(25, false);
                        return [.. items.Select(static n => new ActivityNotificationEntry(n.Id, n.Title, n.Body, n.Category ?? "general", n.Read, n.ActionUrl))];
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException) { LogDomainReadFailed(Logger, "notifications", ex); return []; }
                }

                var routerTask = ReadRouterAsync();
                var historyTask = ReadHistoryAsync();
                var pageTask = ReadPageAsync();
                var assistantTask = ReadAssistantNameAsync();
                var ownerTask = ReadOwnerNameAsync();
                var transfersTask = ReadTransfersAsync();
                var orchTask = ReadOrchestrationsAsync();
                var notesTask = ReadNotificationsAsync();
                await Task.WhenAll(routerTask, historyTask, pageTask, assistantTask, ownerTask, transfersTask, orchTask, notesTask);

                var running = new List<ActivityRunningEntry>();
                foreach (var tr in transfersTask.Result)
                {
                    if (tr.Phase is TransferPhase.Queued or TransferPhase.Downloading or TransferPhase.Verifying or TransferPhase.Paused)
                    {
                        double? pct = tr.TotalBytes > 0 ? Math.Clamp(tr.BytesReceived / (double)tr.TotalBytes, 0.0, 1.0) : null;
                        running.Add(new ActivityRunningEntry(
                            Kind: "transfer",
                            Id: tr.ModelId.Value,
                            Title: $"Downloading {tr.ModelId.Value}",
                            Phase: tr.Phase.ToString(),
                            Progress: pct,
                            Detail: tr.SpeedBytesPerSec > 0 ? $"{tr.SpeedBytesPerSec / (1024d * 1024d):0.1} MB/s" : tr.Error,
                            CanPause: tr.Phase == TransferPhase.Downloading,
                            CanResume: tr.Phase == TransferPhase.Paused,
                            CanCancel: true));
                    }
                }

                foreach (var r in orchTask.Result)
                {
                    double? pct = r.Steps.Length > 0
                        ? r.Steps.Count(static st => string.Equals(st.Phase, OrchestrationPhases.Completed, StringComparison.OrdinalIgnoreCase)) / (double)r.Steps.Length
                        : null;
                    running.Add(new ActivityRunningEntry(
                        Kind: "orchestration",
                        Id: r.RunId,
                        Title: r.Goal,
                        Phase: r.Phase,
                        Progress: pct,
                        Detail: r.Summary ?? $"Steps: {r.Steps.Length}",
                        CanPause: string.Equals(r.Phase, OrchestrationPhases.Running, StringComparison.OrdinalIgnoreCase),
                        CanResume: string.Equals(r.Phase, OrchestrationPhases.Paused, StringComparison.OrdinalIgnoreCase),
                        CanCancel: true));
                }

                _runningActivities = [.. running];
                _notifications = notesTask.Result;

                if (routerTask.Result is { } router)
                {
                    _providers = router.Providers;
                    selectedModel = router.SelectedModelId;
                }

                if (historyTask.Result is { } shelf)
                {
                    _threads = shelf.Threads;
                }

                if (pageTask.Result.Page is { } page)
                {
                    ApplyConversationPage(threadId, page);
                }
                else if (pageTask.Result.Error is { } pageErr)
                {
                    SetThreadLoadError(threadId, pageErr);
                }

                if (assistantTask.Result is { } an) { _assistantName = an; }
                if (ownerTask.Result is { } on) { _ownerName = on; }
            }
        }

        var effectiveQuota = _activeQuota ?? seed.ActiveQuota;
        var next = seed with { SelectedModelId = selectedModel, ActiveQuota = effectiveQuota };
        if (persistState)
        {
            await Show(next);
        }
        else
        {
            await ShowEphemeral(next);
        }
    }

    protected override View Render(ChatScreenState s)
    {
        var threadId = ActiveThreadIdOrDefault(s);
        var sidebar = RenderCleanSidebar(s);
        var header = RenderHeader(s);
        var hasPending = _pendingByThread.TryGetValue(threadId, out var pendingList) && pendingList.Count > 0;
        var hasError = _errorByThread.ContainsKey(threadId);
        var isEmpty = _messages.Length == 0 && _activeRunId is null && !hasPending && !hasError;
        Node center = isEmpty
            ? new EmptyState(
                Title: "What do you need?",
                Body: "Ask anything, connect Google Calendar, import .ics or .sqlite meeting history, or start a voice call.",
                Suggestions:
                [
                    new Button(
                        "btn:hero-connect-calendar",
                        "Connect Google Calendar",
                        Intent: new Intent(IntentKind.OpenSettings, "connections"),
                        Variant: ButtonVariant.Secondary,
                        Icon: "calendar"),
                    new Button(
                        "btn:hero-import-history",
                        "Import meeting history (.ics / .sqlite)",
                        Intent: new Intent(IntentKind.OpenWindow, "memory"),
                        Variant: ButtonVariant.Secondary,
                        Icon: "upload"),
                ],
                LottieSource: "assets/lottie/mascots/ino/ino.lottie",
                Framed: false)
            : new ScrollViewer("sv:timeline", RenderTimeline(threadId), MaxContentWidth: 760, Padding: 24);
        var composer = RenderComposerWithRouter(s);

        return new View(
            "IntoChat",
            new SplitPane(
                Ratio: 0.22,
                LeadingExtent: 264,
                Gap: 10,
                Leading: sidebar,
                Trailing: new DockPanel(
                    "dock:chat",
                    Top: header,
                    Center: center,
                    Bottom: composer),
                ShellFrame: true));
    }

    private Node RenderHeader(ChatScreenState s)
    {
        var active = _threads.FirstOrDefault(t => string.Equals(t.Id, s.ActiveThreadId, StringComparison.Ordinal));
        var title = _messages.Length == 0 || active is null || string.IsNullOrWhiteSpace(active.Title) || active.Title == "New chat"
            ? "IntoChat"
            : active.Title;

        return new HeaderBar(
            "header:chat",
            Title: title,
            Actions:
            [
                new ActivityCenter(
                    Key: "activity:header",
                    Running: _runningActivities,
                    Notifications: _notifications,
                    PrimaryLabel: _runningActivities.Length > 0 ? _runningActivities[0].Title : null,
                    Open: _activityOpen,
                    OnToggle: Sends(new ChatScreenToggleActivity()),
                    OnAction: Sends(new ChatScreenActivityAction()),
                    OnMarkRead: Sends(new ChatScreenMarkNotificationRead()),
                    OnMarkAllRead: Sends(new ChatScreenMarkAllNotificationsRead())),
                new Button(
                    "btn:call-assistant",
                    $"Call {_assistantName}",
                    Intent: new Intent(IntentKind.OpenWindow, "calls"),
                    Variant: ButtonVariant.Secondary,
                    Icon: "phone").WithSize(ControlSize.Sm),
            ]);
    }

    private Node RenderCleanSidebar(ChatScreenState s)
    {
        var query = _searchQuery.Trim();
        var top = new Column(
            [
                Layout.HStack(
                    Space.Sm,
                    new BrandIcon("brand:intochat", "assets/icons/svg/intochat.svg", Size: 22),
                    new Heading("IntoChat", 3)),
                new Button("btn:new-chat", "New chat", Variant: ButtonVariant.Secondary, Icon: "plus").WithSize(ControlSize.Sm).Sends(new ChatScreenNewThread()),
                new SearchBox("textbox:search-chats", Value: _searchQuery, Placeholder: "Search chats…", LiveChange: true, OnChange: Sends(new ChatScreenSearchThreads())),
                new FilterChipBar(
                    "chips:chat-search-scope",
                    [
                        new FilterChipItem("active", "Active", Selected: _searchScope == ChatSearchScope.Active),
                        new FilterChipItem("archived", "Archived", Selected: _searchScope == ChatSearchScope.Archived),
                        new FilterChipItem("all", "All", Selected: _searchScope == ChatSearchScope.All),
                    ],
                    Sends(new ChatScreenSetSearchScope())),
                new Text(query.Length > 0 ? "SEARCH RESULTS" : "HISTORY") { Role = TextRole.Overline, Tone = "muted" },
            ])
        {
            Gap = Space.Sm,
            Padding = 12,
        };

        var threadNodes = new List<Node>();
        if (query.Length > 0)
        {
            foreach (var hit in _searchHits)
            {
                var selectTarget = string.IsNullOrWhiteSpace(hit.EntryId)
                    ? hit.ThreadId
                    : $"{hit.ThreadId}|{hit.EntryId}";
                threadNodes.Add(new ListItem(
                    Key: $"search-hit:{hit.ThreadId}:{hit.EntryId ?? "title"}",
                    Title: hit.ThreadTitle,
                    Subtitle: hit.Snippet,
                    Icon: "messages-square",
                    TrailingBadge: hit.Archived ? "Archived" : null,
                    TrailingTone: hit.Archived ? "warning" : "neutral",
                    Selected: string.Equals(hit.ThreadId, s.ActiveThreadId, StringComparison.Ordinal),
                    OnSelect: ScreenCommands.Sends(new ChatScreenSelectThread(selectTarget)),
                    Compact: true,
                    CaretIndicator: true));
            }

            if (threadNodes.Count == 0)
            {
                threadNodes.Add(new Text(_searchPending ? "Searching…" : "No matching chats") { Tone = "muted" });
            }
        }
        else
        {
            var filtered = FilterThreadsByScope(_threads, _searchScope);
            foreach (var th in filtered)
            {
                threadNodes.Add(new ListItem(
                    Key: $"thread:{th.Id}",
                    Title: th.Title,
                    Icon: "messages-square",
                    TrailingBadge: th.Archived ? "Archived" : null,
                    TrailingTone: th.Archived ? "warning" : "neutral",
                    Selected: string.Equals(th.Id, s.ActiveThreadId, StringComparison.Ordinal),
                    OnSelect: ScreenCommands.Sends(new ChatScreenSelectThread(th.Id)),
                    Compact: true,
                    CaretIndicator: true,
                    OnTrailingAction: ScreenCommands.Sends(new ChatScreenDeleteThread(th.Id)),
                    TrailingActionIcon: "trash-2",
                    TrailingActionTooltip: "Delete chat"));
            }
        }

        var footer = new Column(
            [
                new Divider(),
                new ListItem(
                    Key: "btn:command-center",
                    Title: "Command Center",
                    BrandAsset: "assets/icons/svg/command_center.svg",
                    TrailingBadge: "Ctrl + /",
                    Intent: new Intent(IntentKind.OpenWindow, "console"),
                    Compact: true),
                new ListItem(
                    Key: "btn:owner-profile",
                    Title: _ownerName,
                    Subtitle: "Profile & Settings",
                    BrandAsset: "assets/icons/svg/profile.svg",
                    Intent: new Intent(IntentKind.OpenSettings, null),
                    Compact: true),
            ])
        {
            Gap = Space.Xs,
            Padding = 10,
        };

        return new DockPanel(
            "dock:sidebar",
            Top: top,
            Center: new ScrollViewer("sv:threads", Layout.VStack(Space.Xs, [.. threadNodes]), Padding: 8),
            Bottom: footer);
    }

    private Node RenderTimeline(string threadId)
    {
        var nodes = new List<Node>();
        if (_errorByThread.TryGetValue(threadId, out var threadError))
        {
            if (ComputeQuotaParser.TryParseErrorText(threadError.Message, out var errQuota) && errQuota is not null)
            {
                _activeQuota ??= errQuota;
            }
            else
            {
                var isSendError = !string.IsNullOrWhiteSpace(threadError.FailedClientMessageId);
                Button? retryButton = null;
                if (threadError.CanRetry)
                {
                    retryButton = isSendError
                        ? new Button("btn:banner-retry", "Retry", Variant: ButtonVariant.Secondary, Icon: "refresh-cw")
                            .WithSize(ControlSize.Sm)
                            .Sends(new ChatScreenRetryMessage(threadError.FailedClientMessageId!))
                        : new Button("btn:banner-retry", "Retry", Variant: ButtonVariant.Secondary, Icon: "refresh-cw")
                            .WithSize(ControlSize.Sm)
                            .Sends(new ChatScreenRefreshThread());
                }

                nodes.Add(new Banner(
                    Key: "banner:chat-error",
                    Message: threadError.Message,
                    Tone: "error",
                    Title: isSendError ? "Message not sent" : "Error",
                    Action: retryButton,
                    OnDismiss: Sends(new ChatScreenDismissError())));
            }
        }

        var pending = GetPendingForThread(threadId);
        if (_messages.Length == 0 && _activeRunId is null && pending.Count == 0)
        {
            nodes.Add(new EmptyState(
                Title: "What do you need?",
                Body: "Ask anything, connect Google Calendar, import .ics or .sqlite meeting history, or start a voice call.",
                Suggestions:
                [
                    new Button(
                        "btn:hero-connect-calendar",
                        "Connect Google Calendar",
                        Intent: new Intent(IntentKind.OpenSettings, "connections"),
                        Variant: ButtonVariant.Secondary,
                        Icon: "calendar"),
                    new Button(
                        "btn:hero-import-history",
                        "Import meeting history (.ics / .sqlite)",
                        Intent: new Intent(IntentKind.OpenWindow, "memory"),
                        Variant: ButtonVariant.Secondary,
                        Icon: "upload"),
                ],
                LottieSource: "assets/lottie/mascots/ino/ino.lottie",
                Framed: false));
            return Layout.VStack(Space.Md, [.. nodes]);
        }

        var latestUserIdx = Array.FindLastIndex(
            _messages,
            static m => string.Equals(m.Role, "user", StringComparison.OrdinalIgnoreCase) && !m.Deleted);

        for (var i = 0; i < _messages.Length; i++)
        {
            var msg = _messages[i];
            if (msg.Deleted)
            {
                nodes.Add(new ChatBubble(
                    Key: $"msg:deleted:{msg.EntryId}",
                    Role: msg.Role,
                    Text: string.Empty,
                    Deleted: true));
                continue;
            }

            if (string.Equals(msg.Role, "user", StringComparison.OrdinalIgnoreCase))
            {
                var canMutate = _activeRunId is null;
                var isEditing = canMutate && string.Equals(_editingEntryId, msg.EntryId, StringComparison.Ordinal);
                var willRerun = i == latestUserIdx
                    && _messages.Skip(i + 1).Any(
                        static m => string.Equals(m.Role, "assistant", StringComparison.OrdinalIgnoreCase) && !m.Deleted);

                Node userBubble = new ChatBubble(
                    Key: $"msg:user:{msg.EntryId}",
                    Role: "user",
                    Text: msg.Text,
                    CopyText: msg.Text,
                    Attachments: msg.AttachmentPaths is { Length: > 0 } ? msg.AttachmentPaths : null,
                    Edited: msg.Edited,
                    IsEditing: isEditing,
                    EditSaveLabel: isEditing ? (willRerun ? "Save & rerun" : "Save") : null,
                    OnEdit: canMutate ? ScreenCommands.Sends(new ChatScreenStartEditMessage(msg.EntryId)) : null,
                    OnSaveEdit: isEditing ? ScreenCommands.Sends(new ChatScreenSaveEditMessage()) : null,
                    OnCancelEdit: isEditing ? ScreenCommands.Sends(new ChatScreenCancelEditMessage()) : null,
                    OnDelete: canMutate ? ScreenCommands.Sends(new ChatScreenDeleteMessage(msg.EntryId)) : null);
                nodes.Add(WrapIfFocused(msg.EntryId, userBubble));
                continue;
            }

            var content = new List<Node>();
            if (msg.Progress is { Steps.Length: >= 2 } prog)
            {
                content.Add(new TaskProgressCard(
                    $"progress:{msg.EntryId}",
                    prog.Title,
                    [.. prog.Steps.Select(static st => new TaskProgressStep(st.Label, st.Status))]));
            }

            if (!string.IsNullOrWhiteSpace(msg.ThinkingText) || msg.ToolCalls is { Length: > 0 })
            {
                content.Add(new TurnActivity(
                    $"activity:{msg.EntryId}",
                    ThinkingText: msg.ThinkingText,
                    ThinkingDurationMs: msg.ThinkingDurationMs,
                    Steps: msg.ToolCalls?.Select(static tc => new TurnActivityStep(tc.ToolName, tc.Status, tc.ArgumentsJson, tc.OutputPreview)).ToArray(),
                    IsStreaming: false));
            }

            if (msg.Hyperlinks is { Length: > 0 } links)
            {
                content.Add(Layout.HStack(Space.Sm, [.. links.Select(static l =>
                    new HyperlinkPill(l.Key, l.Label, l.AppIcon, l.BrandAsset, Intent: BuildHyperlinkIntent(l)))]));
            }

            if (msg.Cards is { Length: > 0 } cards)
            {
                foreach (var card in cards)
                {
                    if (string.Equals(card.Kind, "hyperlink", StringComparison.OrdinalIgnoreCase)) { continue; }
                    content.Add(RenderCardNode(card));
                }
            }

            var modelLabel = !string.IsNullOrWhiteSpace(msg.ModelId)
                && !string.Equals(msg.ModelId, "system/diagnostic", StringComparison.OrdinalIgnoreCase)
                ? msg.ModelId
                : null;

            Node assistantBubble = new ChatBubble(
                Key: $"msg:asst:{msg.EntryId}",
                Role: "assistant",
                Text: msg.Text,
                AuthorName: _assistantName,
                BrandAsset: "assets/icons/svg/intochat.svg",
                ModelLabel: modelLabel,
                CopyText: msg.Text,
                Content: content.Count > 0 ? content : null);
            nodes.Add(WrapIfFocused(msg.EntryId, assistantBubble));
        }

        if (_activeRunId is not null)
        {
            var liveContent = new List<Node>();
            if (_activeProgress is { Steps.Length: >= 2 } liveProg)
            {
                liveContent.Add(new TaskProgressCard(
                    "progress:live",
                    liveProg.Title,
                    [.. liveProg.Steps.Select(static st => new TaskProgressStep(st.Label, st.Status))]));
            }

            if (!string.IsNullOrWhiteSpace(_streamThinking) || _streamTools.Count > 0)
            {
                liveContent.Add(new TurnActivity(
                    "activity:live",
                    ThinkingText: string.IsNullOrWhiteSpace(_streamThinking) ? null : _streamThinking,
                    Steps: _streamTools.Select(static tc => new TurnActivityStep(tc.ToolName, tc.Status, tc.ArgumentsJson, tc.OutputPreview)).ToArray(),
                    IsStreaming: true));
            }

            if (string.IsNullOrWhiteSpace(_streamText))
            {
                liveContent.Add(new StatusPill(StatusKind.Working, "Thinking…"));
            }

            nodes.Add(new ChatBubble(
                Key: "msg:live",
                Role: "assistant",
                Text: _streamText,
                AuthorName: _assistantName,
                BrandAsset: "assets/icons/svg/intochat.svg",
                Content: liveContent.Count > 0 ? liveContent : null));
        }

        foreach (var item in pending)
        {
            if (_messages.Any(m => !string.IsNullOrWhiteSpace(m.ClientMessageId)
                && string.Equals(m.ClientMessageId, item.ClientMessageId, StringComparison.Ordinal)))
            {
                continue;
            }

            IReadOnlyList<Node>? actions = item.Failed
                ?
                [
                    new Button($"btn:retry:{item.ClientMessageId}", "Retry", Variant: ButtonVariant.Secondary, Icon: "refresh-cw")
                        .WithSize(ControlSize.Sm)
                        .Sends(new ChatScreenRetryMessage(item.ClientMessageId)),
                    new Button($"btn:edit:{item.ClientMessageId}", "Edit", Variant: ButtonVariant.Ghost, Icon: "edit-3")
                        .WithSize(ControlSize.Sm)
                        .Sends(new ChatScreenEditFailedMessage(item.ClientMessageId)),
                    new Button($"btn:remove:{item.ClientMessageId}", "Remove", Variant: ButtonVariant.DangerSecondary, Icon: "trash-2")
                        .WithSize(ControlSize.Sm)
                        .Sends(new ChatScreenRemoveFailedMessage(item.ClientMessageId)),
                ]
                : null;

            nodes.Add(new ChatBubble(
                Key: $"msg:pending:{item.ClientMessageId}",
                Role: "user",
                Text: item.Text,
                Failed: item.Failed,
                Sending: item.IsRetrying,
                ErrorText: item.Failed ? item.ErrorText : null,
                Attachments: item.Attachments.Length > 0 ? item.Attachments : null,
                Actions: actions));
        }

        return Layout.VStack(Space.Lg, [.. nodes]);
    }

    private Node WrapIfFocused(string entryId, Node bubble)
        => !string.IsNullOrWhiteSpace(_focusedEntryId)
            && string.Equals(_focusedEntryId, entryId, StringComparison.Ordinal)
            ? new Panel($"focused-msg:{entryId}", [bubble], Title: "Matched message", Surface: "subtle", Padding: 8)
            : bubble;

    private static Intent? BuildHyperlinkIntent(ChatHyperlinkDto link)
    {
        if (string.IsNullOrWhiteSpace(link.TargetUri)) { return null; }
        var target = link.TargetUri.Trim();
        if (target.Contains("?doc=", StringComparison.OrdinalIgnoreCase)
            || (!target.Contains('\\', StringComparison.Ordinal)
                && !target.Contains('/', StringComparison.Ordinal)
                && !target.Contains(':', StringComparison.Ordinal)))
        {
            return new Intent(IntentKind.OpenWindow, target);
        }

        var appId = !string.IsNullOrWhiteSpace(link.AppIcon)
            && !string.Equals(link.AppIcon, "file-spreadsheet", StringComparison.OrdinalIgnoreCase)
            ? link.AppIcon.Trim()
            : FileAssociationCatalog.Resolve(target).AppId;
        return new Intent(IntentKind.OpenWindow, $"{appId}?doc={Uri.EscapeDataString(target)}");
    }

    private static Node RenderCardNode(ChatCardStateDto card)
    {
        if (string.Equals(card.Kind, "chart", StringComparison.OrdinalIgnoreCase))
        {
            var series = card.Fields
                .Select(kv => new ChartSeries(kv.Key, double.TryParse(kv.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0))
                .ToArray();
            return new ChartCard($"chart:{card.CardId}", card.Title, "bar", series);
        }

        if (string.Equals(card.Kind, "markdraw", StringComparison.OrdinalIgnoreCase))
        {
            card.Fields.TryGetValue("svgMarkup", out var svg);
            return new MarkdrawCard($"markdraw:{card.CardId}", card.Title, 1, svg ?? string.Empty);
        }

        if (string.Equals(card.Kind, "voice", StringComparison.OrdinalIgnoreCase))
        {
            card.Fields.TryGetValue("duration", out var dur);
            card.Fields.TryGetValue("transcript", out var tr);
            return new VoiceClipCard($"voice:{card.CardId}", card.CardId, dur ?? "0:24", tr);
        }

        if (string.Equals(card.Kind, "approval", StringComparison.OrdinalIgnoreCase))
        {
            var isPending = string.Equals(card.Status, "Pending", StringComparison.OrdinalIgnoreCase);
            return new ApprovalCard(
                Key: $"approval:{card.CardId}",
                Id: card.CardId,
                Title: card.Title,
                Summary: card.Status,
                Rows: [.. card.Fields.Select(static kv => new ApprovalRowNode(kv.Key, "", kv.Value))],
                Status: card.Status,
                OnApprove: isPending ? ScreenCommands.Sends(new ChatScreenApproveCard(card.CardId)) : null,
                OnReject: isPending ? ScreenCommands.Sends(new ChatScreenDenyCard(card.CardId)) : null,
                ApproveLabel: "Allow once",
                RejectLabel: "Deny");
        }

        if (string.Equals(card.Kind, "image_gallery", StringComparison.OrdinalIgnoreCase))
        {
            var images = card.Fields
                .Where(static kv => !string.IsNullOrWhiteSpace(kv.Value))
                .Select(static kv => new ImageGalleryItem(kv.Value, kv.Key))
                .ToArray();
            return new ImageGalleryCard($"gallery:{card.CardId}", images, card.Title);
        }

        if (string.Equals(card.Kind, "video", StringComparison.OrdinalIgnoreCase))
        {
            card.Fields.TryGetValue("src", out var src);
            card.Fields.TryGetValue("posterUri", out var poster);
            card.Fields.TryGetValue("duration", out var dur);
            return new VideoCard($"video:{card.CardId}", src ?? string.Empty, card.Title, poster, dur);
        }

        if (string.Equals(card.Kind, "embedded_app", StringComparison.OrdinalIgnoreCase))
        {
            card.Fields.TryGetValue("appId", out var appId);
            card.Fields.TryGetValue("documentPath", out var docPath);
            card.Fields.TryGetValue("appKind", out var appKind);
            return new EmbeddedAppCard($"app:{card.CardId}", appId ?? "files", card.Title, appKind ?? "artcraft", docPath);
        }

        return Layout.Panel($"card:{card.CardId}", new Text(card.Status), title: card.Title);
    }

    private Node RenderComposerWithRouter(ChatScreenState s)
    {
        var activeModelLabel = ResolveModelLabel(s.SelectedModelId);
        var pickerGroups = _providers
            .Select(p => new ProviderPickerGroup(
                ProviderId: p.ProviderId,
                DisplayName: p.DisplayName,
                BrandAsset: p.BrandAsset,
                IsConfigured: p.IsConfigured,
                AuthMode: p.AuthMode,
                StatusDetail: p.StatusDetail,
                Models: p.Models.Select(m => new ProviderModelItem(
                    ModelId: m.ModelId,
                    DisplayName: m.DisplayName,
                    Subtitle: m.Subtitle,
                    Selected: string.Equals(s.SelectedModelId, m.ModelId, StringComparison.OrdinalIgnoreCase),
                    IsLocal: m.IsLocal,
                    Tags: m.Tags)).ToArray()))
            .ToArray();

        var popoverContent = new ProviderModelPicker(
            Key: "picker:models",
            Providers: pickerGroups,
            SelectedModelId: s.SelectedModelId,
            OnSelectModel: Sends(new ChatScreenSelectModel()),
            OnManageProviders: new Command("app.settings", "settings.open", System.Text.Json.JsonDocument.Parse("""{"section":"ai"}""").RootElement.Clone()),
            OnClose: Sends(new ChatScreenToggleRouter()));

        var canEditLast = _activeRunId is null
            && _messages.Any(static m => string.Equals(m.Role, "user", StringComparison.OrdinalIgnoreCase) && !m.Deleted);

        var composer = new ChatComposer(
            Key: "composer:chat",
            Mode: _activeRunId is not null ? "streaming" : "idle",
            Value: _composerDraft,
            Placeholder: $"Ask {_assistantName} anything…",
            ModelLabel: activeModelLabel,
            Attachments: _attachments.Count > 0 ? _attachments.ToArray() : null,
            VoiceStatus: _voiceDictationActive ? "Listening… tap mic to stop" : null,
            OnSubmit: Sends(new ChatScreenSendPrompt()),
            OnStop: Sends(new ChatScreenStopTurn()),
            OnAttach: Sends(new ChatScreenAttachFile()),
            OnSelectModel: Sends(new ChatScreenToggleRouter()),
            OnVoice: Sends(new ChatScreenToggleVoice()),
            BrandAsset: "assets/icons/svg/intochat.svg",
            PopoverContent: popoverContent,
            PopoverOpen: _routerPopoverOpen,
            OnDismissPopover: Sends(new ChatScreenToggleRouter()),
            MaxWidth: 760,
            DraftRevision: _composerDraftRevision,
            OnEditLast: canEditLast ? Sends(new ChatScreenStartEditMessage()) : null);

        var quotaBanner = RenderQuotaBanner(s);
        return quotaBanner is not null
            ? Layout.VStack(Space.Sm, quotaBanner, composer)
            : composer;
    }

    private Node? RenderQuotaBanner(ChatScreenState s)
    {
        var quota = _activeQuota ?? s.ActiveQuota;
        if (quota is null || quota.Severity == ComputeQuotaSeverity.None)
        {
            return null;
        }

        if (quota.IsSoftWarning
            && string.Equals(s.DismissedSoftWarningPeriodKey, quota.EffectivePeriodKey, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var isHard = quota.IsHardStop;
        var actions = new List<Node>
        {
            new Button(
                "btn:quota-upgrade",
                "Upgrade plan",
                Intent: new Intent(IntentKind.OpenSettings, "ai"),
                Variant: isHard ? ButtonVariant.Primary : ButtonVariant.Secondary,
                Icon: "sparkles").WithSize(ControlSize.Sm),
            new Button(
                "btn:quota-byo-key",
                "Add BYO key",
                Intent: new Intent(IntentKind.OpenSettings, "ai"),
                Variant: ButtonVariant.Secondary,
                Icon: "key-round").WithSize(ControlSize.Sm),
            new Button(
                "btn:quota-raise-cap",
                "Raise cap",
                Intent: new Intent(IntentKind.OpenWindow, "usage"),
                Variant: ButtonVariant.Ghost,
                Icon: "sliders").WithSize(ControlSize.Sm),
        };

        if (isHard)
        {
            actions.Add(new Button(
                "btn:quota-switch-local",
                "Switch to local",
                Command: Sends(new ChatScreenSwitchToLocal()),
                Variant: ButtonVariant.Secondary,
                Icon: "cpu").WithSize(ControlSize.Sm));
        }

        var banner = new Banner(
            Key: isHard ? "banner:quota-hard-stop" : "banner:quota-soft-warning",
            Message: ComputeQuotaParser.FormatUserMessage(quota),
            Tone: isHard ? UiTone.Danger : UiTone.Warning,
            Title: ComputeQuotaParser.FormatTitle(quota),
            Icon: isHard ? "triangle-alert" : "gauge",
            OnDismiss: isHard ? null : Sends(new ChatScreenDismissQuotaWarning()));

        return new Panel(
            isHard ? "panel:quota-hard-stop" : "panel:quota-soft-warning",
            [
                Layout.VStack(
                    Space.Xs,
                    banner,
                    Layout.HStack(Space.Xs, [.. actions])),
            ],
            Surface: "subtle",
            Padding: 10);
    }

    [On]
    public Task On(ChatScreenDismissQuotaWarning _)
    {
        var quota = _activeQuota ?? State.ActiveQuota;
        var periodKey = quota?.EffectivePeriodKey ?? "current";
        if (quota is { IsSoftWarning: true })
        {
            _activeQuota = null;
        }

        return Show(State with
        {
            DismissedSoftWarningPeriodKey = periodKey,
            ActiveQuota = quota is { IsHardStop: true } ? quota : null,
        });
    }

    [On]
    public async Task On(ChatScreenSwitchToLocal msg)
    {
        _ = msg;
        var localModel = _providers
            .SelectMany(static p => p.Models)
            .FirstOrDefault(static m => m.IsLocal)?.ModelId ?? "ollama/llama3.2";
        _activeQuota = null;
        _errorByThread.Remove(State.ActiveThreadId);
        if (IsAttached)
        {
            try
            {
                var models = ResolveContract<IModelRegistry>(new NeuronId(Id.Brain, IModelRegistry.TypeName, IModelRegistry.DefaultKey));
                await models.SelectRouterModelAsync(localModel);
            }
            catch (InvalidOperationException)
            {
            }
        }

        await Show(State with
        {
            SelectedModelId = localModel,
            ActiveQuota = null,
            Status = $"Switched to local model ({localModel})",
        });
    }

    [On]
    public Task On(ChatScreenAttachFile msg)
    {
        var item = msg.Value.Trim();
        if (item.Length > 0 && !_attachments.Any(a => string.Equals(a, item, StringComparison.OrdinalIgnoreCase)))
        {
            _attachments.Add(item);
        }

        return Show(State with { Status = item.Length > 0 ? $"Attached {item}" : "Ready to attach files" });
    }

    [On]
    public Task On(ChatScreenToggleVoice _)
    {
        _voiceDictationActive = !_voiceDictationActive;
        return Show(State with { Status = _voiceDictationActive ? "Voice dictation active" : "Ready" });
    }

    [On]
    public Task On(ChatScreenStartEditMessage msg)
    {
        if (_activeRunId is not null)
        {
            return Task.CompletedTask;
        }

        var requestedId = (msg.Value ?? string.Empty).Trim();
        var target = requestedId.Length > 0
            ? _messages.FirstOrDefault(m =>
                string.Equals(m.EntryId, requestedId, StringComparison.Ordinal)
                && string.Equals(m.Role, "user", StringComparison.OrdinalIgnoreCase)
                && !m.Deleted)
            : _messages.LastOrDefault(static m =>
                string.Equals(m.Role, "user", StringComparison.OrdinalIgnoreCase)
                && !m.Deleted);

        if (target is null)
        {
            return Task.CompletedTask;
        }

        _editingEntryId = target.EntryId;
        _errorByThread.Remove(ActiveThreadIdOrDefault());
        return ShowEphemeral(State);
    }

    [On]
    public Task On(ChatScreenCancelEditMessage _)
    {
        if (_editingEntryId is null)
        {
            return Task.CompletedTask;
        }

        _editingEntryId = null;
        return ShowEphemeral(State);
    }

    [On]
    public async Task On(ChatScreenSaveEditMessage msg)
    {
        if (_activeRunId is not null)
        {
            return;
        }

        var entryId = _editingEntryId;
        var newText = (msg.Value ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(entryId) || newText.Length == 0)
        {
            return;
        }

        var threadId = ActiveThreadIdOrDefault();
        _editingEntryId = null;
        _errorByThread.Remove(threadId);
        if (IsAttached)
        {
            try
            {
                var conv = ResolveContract<IConversation>(new NeuronId(Id.Brain, IConversation.TypeName, threadId));
                await conv.EditMessageAsync(entryId, newText);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _errorByThread[threadId] = new ThreadErrorState(ex.Message, FailedClientMessageId: null, CanRetry: false);
            }
        }

        await RefreshFromDomainAsync(State, persistState: false, conversationOnly: true);
    }

    [On]
    public async Task On(ChatScreenDeleteMessage msg)
    {
        if (_activeRunId is not null)
        {
            return;
        }

        var entryId = (msg.Value ?? string.Empty).Trim();
        if (entryId.Length == 0)
        {
            return;
        }

        if (string.Equals(_editingEntryId, entryId, StringComparison.Ordinal))
        {
            _editingEntryId = null;
        }

        var threadId = ActiveThreadIdOrDefault();
        _errorByThread.Remove(threadId);
        if (IsAttached)
        {
            try
            {
                var conv = ResolveContract<IConversation>(new NeuronId(Id.Brain, IConversation.TypeName, threadId));
                await conv.DeleteMessageAsync(entryId);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _errorByThread[threadId] = new ThreadErrorState(ex.Message, FailedClientMessageId: null, CanRetry: false);
            }
        }

        await RefreshFromDomainAsync(State, persistState: false, conversationOnly: true);
    }

    private string ActiveThreadIdOrDefault(ChatScreenState? seed = null)
    {
        var active = (seed ?? State).ActiveThreadId;
        return string.IsNullOrWhiteSpace(active) ? "main" : active;
    }

    private List<PendingUserMessage> GetOrCreatePendingList(string threadId)
    {
        if (!_pendingByThread.TryGetValue(threadId, out var list))
        {
            list = [];
            _pendingByThread[threadId] = list;
        }

        return list;
    }

    private IReadOnlyList<PendingUserMessage> GetPendingForThread(string threadId) =>
        _pendingByThread.TryGetValue(threadId, out var list) ? list : [];

    private void RemovePendingByClientId(string threadId, string clientMessageId)
    {
        if (!_pendingByThread.TryGetValue(threadId, out var list)) { return; }
        list.RemoveAll(p => string.Equals(p.ClientMessageId, clientMessageId, StringComparison.Ordinal));
        if (list.Count == 0)
        {
            _pendingByThread.Remove(threadId);
        }
    }

    private void ClearSendErrorIfPresent(string threadId)
    {
        if (_errorByThread.TryGetValue(threadId, out var err) && err.FailedClientMessageId is not null)
        {
            _errorByThread.Remove(threadId);
        }
    }

    private void ClearSendErrorIfMatches(string threadId, string clientMessageId)
    {
        if (_errorByThread.TryGetValue(threadId, out var err)
            && string.Equals(err.FailedClientMessageId, clientMessageId, StringComparison.Ordinal))
        {
            _errorByThread.Remove(threadId);
        }
    }

    private void SyncThreadSendError(string threadId)
    {
        if (!_errorByThread.TryGetValue(threadId, out var err) || err.FailedClientMessageId is null)
        {
            return;
        }

        if (_pendingByThread.TryGetValue(threadId, out var list))
        {
            var latestFailed = list.LastOrDefault(static p => p.Failed);
            if (latestFailed is not null)
            {
                _errorByThread[threadId] = new ThreadErrorState(
                    latestFailed.ErrorText ?? "Message could not be sent. Please try again.",
                    latestFailed.ClientMessageId,
                    CanRetry: true);
                return;
            }
        }

        _errorByThread.Remove(threadId);
    }

    private void ApplyConversationPage(string threadId, ChatThreadPageDto page)
    {
        _messages = page.Messages;
        _activeRunId = page.ActiveRunId;
        _streamText = page.ActiveStreamBuffer ?? string.Empty;
        _streamThinking = page.ActiveThinkingBuffer ?? string.Empty;
        _streamTools = page.ActiveToolCalls is { Length: > 0 } tc ? [.. tc] : [];
        _activeProgress = page.ActiveProgress;

        if (_errorByThread.TryGetValue(threadId, out var err) && err.FailedClientMessageId is null && err.CanRetry)
        {
            _errorByThread.Remove(threadId);
        }

        ReconcilePendingMessages(threadId, page.Messages);
    }

    private void ReconcilePendingMessages(string threadId, ChatMessageDto[] serverMessages)
    {
        if (!_pendingByThread.TryGetValue(threadId, out var list) || list.Count == 0 || serverMessages.Length == 0)
        {
            return;
        }

        var serverClientIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var msg in serverMessages)
        {
            if (!string.IsNullOrWhiteSpace(msg.ClientMessageId))
            {
                serverClientIds.Add(msg.ClientMessageId);
            }
        }

        if (serverClientIds.Count == 0) { return; }

        var removed = list.RemoveAll(p => serverClientIds.Contains(p.ClientMessageId));
        if (removed > 0)
        {
            if (list.Count == 0)
            {
                _pendingByThread.Remove(threadId);
            }

            SyncThreadSendError(threadId);
        }
    }

    private void SetThreadLoadError(string threadId, Exception ex)
    {
        _errorByThread[threadId] = new ThreadErrorState(
            FormatFriendlyError(ex, isSend: false),
            FailedClientMessageId: null,
            CanRetry: true);
    }

    private static string FormatFriendlyError(Exception ex, bool isSend) => ex switch
    {
        TimeoutException => isSend
            ? "Sending timed out. Check your connection and try again."
            : "Loading this conversation timed out. Please try again.",
        System.Net.Http.HttpRequestException => isSend
            ? "Could not reach the server. Check your connection and try again."
            : "Could not reach the server to load this conversation. Please try again.",
        UnauthorizedAccessException => "You don't have permission to perform this action.",
        InvalidOperationException when !string.IsNullOrWhiteSpace(ex.Message) => ex.Message,
        _ => isSend
            ? "Message could not be sent. Please try again."
            : "Could not load this conversation. Please try again.",
    };

    [LoggerMessage(Level = LogLevel.Warning, Message = "ChatScreen send failed for thread '{ThreadId}'.")]
    private static partial void LogSendFailed(ILogger logger, string threadId, Exception exception);

    private string ResolveModelLabel(string selectedModelId)
    {
        if (string.IsNullOrWhiteSpace(selectedModelId)
            || string.Equals(selectedModelId, "auto", StringComparison.OrdinalIgnoreCase)
            || string.Equals(selectedModelId, "intochat/auto", StringComparison.OrdinalIgnoreCase))
        {
            return "IntoChat Auto";
        }

        if (string.Equals(selectedModelId, "intochat/spark", StringComparison.OrdinalIgnoreCase))
        {
            return "IntoChat Fast";
        }

        if (string.Equals(selectedModelId, "intochat/deep", StringComparison.OrdinalIgnoreCase))
        {
            return "IntoChat Deep";
        }

        foreach (var p in _providers)
        {
            foreach (var m in p.Models)
            {
                if (string.Equals(m.ModelId, selectedModelId, StringComparison.OrdinalIgnoreCase))
                {
                    return m.DisplayName;
                }
            }
        }

        return selectedModelId;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "ChatScreen refresh failed.")]
    private static partial void LogRefreshFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "ChatScreen streaming flush failed.")]
    private static partial void LogFlushFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "ChatScreen conversation subscription operation failed for thread '{ThreadId}'.")]
    private static partial void LogSubscriptionFailed(ILogger logger, string threadId, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "ChatScreen domain read '{Source}' failed.")]
    private static partial void LogDomainReadFailed(ILogger logger, string source, Exception exception);
}
