using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Components;
using DigitalBrain.Log;
using DigitalBrain.Neurons;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using DigitalBrain.Units;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Agents.Signals;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Identity.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ContractState = IntoChat.OS.Modules.Flutter.Conversations.ConversationState;

namespace IntoChat.OS.Modules.AI.Conversations;

[Neuron(IConversation.Type)]
internal sealed class ConversationNeuron(
    IServiceProvider? services = null,
    ISecretRedactor? redactor = null,
    TimeProvider? clock = null,
    ILogger<ConversationNeuron>? logger = null)
    : AiNeuron<ConversationState>, IConversation
{
    private const int MaxSayCharacters = 32_000;
    private const string WatchdogTimerName = "conversation.watchdog";
    private static readonly TimeSpan WatchdogDelay = TimeSpan.FromSeconds(2);

    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private readonly Dictionary<string, DateTimeOffset> _presence = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ConversationSupport.ReplyBuffer> _replies = new(StringComparer.Ordinal);
    private readonly HashSet<string> _startedReplies = new(StringComparer.Ordinal);
    private PendingWatchdog? _pendingWatchdog;
    private ConversationSupport? _sup;
    private string? _announcedLine;

    private sealed record PendingWatchdog(EntryId EntryId, string? RunId, string Text, string? ModelId);

    private TimeProvider Clock { get; } = clock ?? services?.GetService<TimeProvider>() ?? DefaultConversationClock.Instance;
    private ILogger Logger => (ILogger?)logger ?? GetLogger();
    private ConversationId ConvId => ConversationSupport.ParseConvId(Id);
    private ConversationSupport Sup => _sup ??= new(services, Context, Brain, Id, redactor, Clock, Logger);
    private AccountId CallerAccount() => Context.Caller?.For?.Account is { Length: > 0 } a ? new AccountId(a) : new AccountId(Id.Brain.Value);

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        if (State.Members.Length > 0) { await Context.Wires.Ensure<FriendRemoved>(FriendsDefaults.Id(Id.Brain.Value)); }
        await Sup.SyncPersistedOffersAsync(State, cancellationToken);
        if (State.ActiveRun is { } open)
        {
            var closed = open with { Status = AgentRunStatus.Interrupted, EndedAt = Clock.GetUtcNow(), Error = "Activation ended before reply completed." };
            await CommitAsync(State with { ActiveRun = null, Replacing = null, Runs = ConversationSupport.KeepRun(State.Runs, closed) }, announce: true);
        }
    }

    protected override Task OnDeactivate(DeactivationCause cause, CancellationToken cancellationToken)
    {
        CancelWatchdog();
        return base.OnDeactivate(cause, cancellationToken);
    }

    protected override Task OnReminder(string name, CancellationToken cancellationToken)
    {
        if (!string.Equals(name, WatchdogTimerName, StringComparison.Ordinal))
        {
            return Task.CompletedTask;
        }

        var pending = _pendingWatchdog;
        _pendingWatchdog = null;
        Context.Timers.Stop(WatchdogTimerName);
        if (pending is null || HasReplyStarted(pending.EntryId, pending.RunId))
        {
            return Task.CompletedTask;
        }

        var conversationKey = Id.FullKey();
        var agentId = !string.IsNullOrWhiteSpace(State.LeadAgentId)
            ? State.LeadAgentId.Trim().TrimStart('@')
            : (State.Agents.FirstOrDefault()?.AgentId ?? Sup.DefaultAgentId);
        Logger.LogWarning(
            "2s Safe-Mode Watchdog triggered for conversation {ConversationKey}, entry {EntryId}: no BeginReply observed; invoking IAgentTurnEngine directly.",
            conversationKey,
            pending.EntryId.Value);

        // Dispatch onto the turn engine grain without blocking OnReminder (which is non-interleaving),
        // so callbacks (BeginReply, StreamDelta, CompleteReply, Stop) never deadlock against this reminder turn.
        var dispatch = Brain.Get<IAgentTurnEngine>().TriggerWatchdogTurnAsync(
            new AgentTurnRequest(agentId, conversationKey, pending.Text, pending.EntryId.Value, IsWatchdogFallback: true, ModelId: pending.ModelId));
        _ = dispatch.ContinueWith(
            t => Logger.LogWarning(t.Exception?.GetBaseException(), "2s Safe-Mode Watchdog fallback failed for {ConversationKey}.", conversationKey),
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
        return Task.CompletedTask;
    }

    async Task<ContractState> IConversation.State(CancellationToken ct)
    {
        if (!IsSameBrainCaller()) { await Sup.RequireSeat(State, requireEditor: false); }
        else if (await Sup.TryImportLegacyAsync(State, CallerAccount()) is { } imported)
        {
            await _writeGate.WaitAsync(ct);
            try { await CommitAsync(imported.NextState, announce: imported.Announce); }
            finally { _writeGate.Release(); }
        }
        var blocked = State.Blocked || (IsSameBrainCaller() && await Sup.ActiveInterruptReasonAsync(State) is not null);
        return Sup.ToContractState(State, ConvId, _presence) with { Blocked = blocked };
    }

    public async Task<ConversationView> Read(long? sinceRevision = null)
    {
        await ((IConversation)this).State();
        return await Sup.BuildViewAsync(State, ConvId, _presence, sinceRevision, IsSameBrainCaller(), CallerAccount().Value);
    }

    public Task<ConversationEntry> PostUserMessage(string text, AttachmentRef[]? attachments = null, string? clientMessageId = null, CancellationToken ct = default)
        => PostUserMessageCoreAsync(text, model: null, attachments, clientMessageId, replyTo: null, ct);

    public async Task<string?> Say(string text, ModelId? model = null, AttachmentRef[]? attachments = null, string? messageId = null, EntryId? replyTo = null)
    {
        if (State.TrustPosture != ThreadTrustPosture.CrossBrainShared && await Sup.ActiveInterruptReasonAsync(State) is { } hold)
        { throw new InvalidOperationException("Blocked: " + hold); }
        var entry = await PostUserMessageCoreAsync(text, model, attachments, messageId, replyTo, CancellationToken.None);
        return State.TrustPosture == ThreadTrustPosture.CrossBrainShared ? null : EntryIds.RunOf(entry.Id);
    }

    private async Task<ConversationEntry> PostUserMessageCoreAsync(
        string text,
        ModelId? model,
        AttachmentRef[]? attachments,
        string? clientMessageId,
        EntryId? replyTo,
        CancellationToken ct)
    {
        var isShared = State.TrustPosture == ThreadTrustPosture.CrossBrainShared;
        var author = isShared ? await Sup.RequireSeat(State, requireEditor: true) : RequireSameBrainOwner();
        if (!isShared && await Sup.TryImportLegacyAsync(State, CallerAccount()) is { } imported)
        {
            await _writeGate.WaitAsync(ct);
            try { await CommitAsync(imported.NextState, announce: imported.Announce); }
            finally { _writeGate.Release(); }
        }

        var callerBrain = IsSameBrainCaller() ? Id.Brain : RequireCaller().Brain;
        var prep = await Sup.PrepareUserMessageAsync(State, ConvId, author, IsSameBrainCaller(), callerBrain, text, attachments, clientMessageId, replyTo, MaxSayCharacters, model);
        if (prep.NextState is null) { return prep.Entry; }
        UserMessagePosted signal;
        await _writeGate.WaitAsync(ct);
        try
        {
            var said = (Said)prep.Entry;
            if (said.MessageId is { } mid && ConversationLog.SaidWithMessageId(State.Log, mid, said.By) is { } raced) { return raced; }
            var next = State with { PostureLocked = true, Participants = ConversationSupport.WithParticipants(State.Participants, said.By), Log = ConversationLog.Append(State.Log, State.Revision + 1, said), HandoffLimitNotice = null };
            await CommitAsync(next, announce: true, activityText: prep.Activity);
            signal = prep.Signal! with { Revision = State.Revision };
        }
        finally { _writeGate.Release(); }
        await Publish(signal);
        if (isShared) { await Sup.NudgeDirectoriesAsync(State); }
        else { ScheduleDefaultAgentWatchdog(signal); }
        return prep.Entry;
    }

    private void ScheduleDefaultAgentWatchdog(UserMessagePosted signal)
    {
        if (signal.EntryId.Value.StartsWith("heard/", StringComparison.Ordinal)
            || signal.EntryId.Value.StartsWith("voice/", StringComparison.Ordinal))
        {
            return;
        }

        if (State.Agents.Length > 0 && State.Agents.All(static a => !string.IsNullOrWhiteSpace(a.Definition.Responder)))
        {
            return;
        }

        var defaultAgent = !string.IsNullOrWhiteSpace(State.LeadAgentId)
            ? State.LeadAgentId.Trim().TrimStart('@')
            : (State.Agents.FirstOrDefault()?.AgentId ?? Sup.DefaultAgentId);
        var target = signal.TargetAgentHandle?.Trim().TrimStart('@');
        if (!string.IsNullOrWhiteSpace(target) && !string.Equals(target, defaultAgent, StringComparison.OrdinalIgnoreCase)) { return; }

        _pendingWatchdog = new PendingWatchdog(signal.EntryId, EntryIds.RunOf(signal.EntryId), signal.Text, signal.ModelId);
        Context.Timers.Start(WatchdogTimerName, WatchdogDelay, period: null);
    }

    private void CancelWatchdog()
    {
        _pendingWatchdog = null;
        Context.Timers.Stop(WatchdogTimerName);
    }

    private bool HasReplyStarted(EntryId entryId, string? runId)
    {
        if (_startedReplies.Contains(entryId.Value)) { return true; }
        if (!string.IsNullOrWhiteSpace(runId) && _startedReplies.Contains(runId)) { return true; }
        if (State.ActiveRun is { } active && !string.IsNullOrWhiteSpace(runId) && string.Equals(active.RunId, runId, StringComparison.Ordinal)) { return true; }
        if (!string.IsNullOrWhiteSpace(runId))
        {
            var replyEntryId = EntryIds.Reply(runId);
            if (State.Log.Any(item => item.Entry.Id == replyEntryId)) { return true; }
        }
        return false;
    }

    public async Task<ReplyHandle> BeginReply(string agentHandle, string? inReplyToId = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(agentHandle);
        RequireSameBrain();
        var cleanHandle = agentHandle.Trim();
        var replyId = !string.IsNullOrWhiteSpace(inReplyToId) && EntryIds.RunOf(new EntryId(inReplyToId.Trim())) is { } parsed ? parsed : Guid.NewGuid().ToString("N");
        var entryId = EntryIds.Reply(replyId);
        await _writeGate.WaitAsync(ct);
        try
        {
            CancelWatchdog();
            _startedReplies.Add(replyId);
            if (!string.IsNullOrWhiteSpace(inReplyToId)) { _startedReplies.Add(inReplyToId.Trim()); }
            _replies[replyId] = new ConversationSupport.ReplyBuffer(cleanHandle, entryId);
            await CommitAsync(State with { PostureLocked = true, ActiveRun = new AgentRun(replyId, AgentRunStatus.Running, State.ActiveRun?.UserText ?? "", Clock.GetUtcNow()) }, announce: false);
            return new ReplyHandle(replyId, entryId, cleanHandle, State.Revision);
        }
        finally { _writeGate.Release(); }
    }

    public async Task StreamDelta(string replyId, string textDelta, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(replyId);
        RequireSameBrain();
        if (string.IsNullOrEmpty(textDelta)) { return; }
        var buf = _replies.TryGetValue(replyId, out var found) ? found : (_replies[replyId] = new ConversationSupport.ReplyBuffer(Sup.DefaultAgentId, EntryIds.Reply(replyId)));
        buf.Raw.Append(textDelta);
        var masked = await Sup.Mask(buf.Raw.ToString());
        var safeLen = Math.Max(0, masked.Length - await Sup.TailLength());
        if (safeLen > buf.Visible.Length) { buf.Visible = safeLen == masked.Length ? masked : masked[..safeLen]; }
        if (buf.Visible.Length <= buf.StreamedLength) { return; }
        var at = buf.StreamedLength;
        var delta = buf.Visible[at..];
        buf.StreamedLength = buf.Visible.Length;
        await PublishEphemeral(new TextDelta(ConvId, buf.EntryId, delta) { At = at });
    }

    public async Task CompleteReply(string replyId, UiCardPayload[]? cards = null, string? singleTool = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(replyId);
        RequireSameBrain();
        _replies.Remove(replyId, out var buf);
        var masked = await Sup.Mask(buf?.Raw.ToString() ?? State.ActiveRun?.Reply ?? string.Empty);
        await CommitAssistantReplyAsync(replyId, buf?.EntryId ?? EntryIds.Reply(replyId), buf?.AgentHandle ?? Sup.DefaultAgentId, masked, Visibility.Everyone, cards, State.Replacing, singleTool, ct);
    }

    public async Task<ConversationEntry> PostReply(string agentHandle, string text, UiCardPayload[]? cards = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(agentHandle);
        if (string.IsNullOrWhiteSpace(text) && cards is not { Length: > 0 }) { throw new ArgumentException("Reply requires text or cards.", nameof(text)); }
        RequireSameBrain();
        var replyId = Guid.NewGuid().ToString("N");
        return await CommitAssistantReplyAsync(replyId, EntryIds.Reply(replyId), agentHandle.Trim(), await Sup.Mask(text ?? string.Empty), Visibility.Everyone, cards, replaces: null, singleTool: null, ct);
    }

    public async Task Post(string text, string id, Visibility visibility = Visibility.Everyone, string? runId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        RequireSameBrain();
        var entryId = EntryIds.Post(id);
        if (State.Log.Any(item => item.Entry.Id == entryId)) { return; }
        await CommitAssistantReplyAsync("post/" + id, entryId, State.Agents.FirstOrDefault()?.AgentId ?? Sup.DefaultAgentId, await Sup.Mask(text), visibility, cards: null, replaces: null, singleTool: null, CancellationToken.None);
    }

    public async Task PostCallSummary(CallSummaryDto summary, string id, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(summary);
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        RequireSameBrain();

        var entryId = EntryIds.Post(id.Trim());
        var modeLabel = string.Equals(summary.Mode, "video", StringComparison.OrdinalIgnoreCase) ? "Video call" : "Voice call";
        var duration = TimeSpan.FromSeconds(Math.Max(1, summary.DurationSeconds));
        var minutes = (int)duration.TotalMinutes;
        var length = minutes > 0 ? $"{minutes} min {duration.Seconds:00} s" : $"{Math.Max(1, duration.Seconds)} s";
        var fallbackText = $"{modeLabel} · {length}";
        var agentId = State.Agents.FirstOrDefault()?.AgentId ?? Sup.DefaultAgentId;
        var senderName = State.Agents.FirstOrDefault()?.Definition.DisplayName ?? agentId;

        await _writeGate.WaitAsync(ct);
        try
        {
            if (State.Log.Any(item => item.Entry.Id == entryId)) { return; }
            var assistant = new Participant.Assistant(agentId);
            var said = new Said(
                entryId,
                assistant,
                summary.EndedAt != default ? summary.EndedAt : Clock.GetUtcNow(),
                fallbackText,
                Sender: new SenderIdentity(agentId, senderName, SenderKind.Agent),
                Visible: Visibility.Everyone,
                CallSummary: summary);
            var next = State with
            {
                PostureLocked = true,
                Participants = ConversationSupport.WithParticipants(State.Participants, assistant),
                Log = ConversationLog.Append(State.Log, State.Revision + 1, said),
            };
            await CommitAsync(next, announce: true, activityText: fallbackText);
        }
        finally { _writeGate.Release(); }
    }

    public async Task Voiced(string heard, string reply, ModelId model, string id)
    {
        if (Context.Caller is { Actor: not Actor.Person })
        { throw new RuleViolationException(new Rejected("voiced", ["person-only"], ["Only a person participating in the conversation may record a voice exchange."])); }
        RequireSameBrain();
        (ConversationState NextState, UserMessagePosted UserSignal, AssistantReplyPosted ReplySignal, string Activity)? voiced;
        await _writeGate.WaitAsync();
        try
        {
            voiced = await Sup.PrepareVoicedAsync(State, ConvId, CallerAccount(), heard, reply, model, id);
            if (voiced is null) { return; }
            await CommitAsync(voiced.Value.NextState, announce: true, activityText: voiced.Value.Activity);
        }
        finally { _writeGate.Release(); }
        await Publish(voiced.Value.UserSignal);
        await Publish(voiced.Value.ReplySignal);
    }

    public async Task RecordCallUtterance(string speakerName, string text, string callTurnId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        ArgumentException.ThrowIfNullOrWhiteSpace(callTurnId);
        RequireSameBrain();

        var entryId = EntryIds.Heard($"call-{callTurnId.Trim()}");
        if (State.Log.Any(item => item.Entry.Id == entryId)) { return; }

        var label = string.IsNullOrWhiteSpace(speakerName) ? "Participant" : speakerName.Trim();
        var masked = await Sup.Mask($"[Voice · {label}]: {text.Trim()}");
        var human = new Participant.Human(CallerAccount());
        var said = new Said(entryId, human, Clock.GetUtcNow(), masked);

        await _writeGate.WaitAsync(ct);
        try
        {
            if (State.Log.Any(item => item.Entry.Id == entryId)) { return; }
            var next = State with
            {
                PostureLocked = true,
                Participants = ConversationSupport.WithParticipants(State.Participants, human),
                Log = ConversationLog.Append(State.Log, State.Revision + 1, said),
            };
            await CommitAsync(next, announce: true, activityText: masked);
        }
        finally { _writeGate.Release(); }
    }

    public async Task Stop()
    {
        RequireSameBrain();
        await _writeGate.WaitAsync();
        try
        {
            CancelWatchdog();
            if (State.ActiveRun is not { } open) { return; }
            _replies.Remove(open.RunId);
            var closed = open with { Status = AgentRunStatus.Cancelled, EndedAt = Clock.GetUtcNow(), Error = "Stopped by caller." };
            await CommitAsync(State with { ActiveRun = null, Replacing = null, Runs = ConversationSupport.KeepRun(State.Runs, closed) }, announce: true);
        }
        finally { _writeGate.Release(); }
    }

    public async Task<string> Regenerate(EntryId reply)
    {
        RequireSameBrain();
        var targetRunId = EntryIds.RunOf(reply);
        if (string.IsNullOrEmpty(targetRunId) || reply != EntryIds.Reply(targetRunId)) { throw new ArgumentException("Regenerate requires a reply entry id.", nameof(reply)); }
        await Sup.EnforceTrialTurnPolicyAsync();
        var newRunId = Guid.NewGuid().ToString("N");
        UserMessagePosted signal;
        await _writeGate.WaitAsync();
        try
        {
            var latestRun = State.Runs.LastOrDefault(static r => !r.Posted);
            if (latestRun is null || !string.Equals(latestRun.RunId, targetRunId, StringComparison.Ordinal) || ConversationLog.IsSuperseded(State.Log, reply))
            { throw new InvalidOperationException("Only the latest run's reply can be regenerated."); }
            var promptEntry = State.Log.Select(static l => l.Entry).OfType<Said>().LastOrDefault(s => !s.Deleted && s.By is Participant.Human);
            await CommitAsync(State with { Replacing = reply }, announce: false);
            signal = new UserMessagePosted(ConvId, promptEntry?.Id ?? EntryIds.Said(newRunId), promptEntry?.Text ?? latestRun.UserText, CallerAccount().Value, State.TrustPosture, State.Revision);
        }
        finally { _writeGate.Release(); }
        await Publish(signal);
        return newRunId;
    }

    public async Task Configure(ThreadTrustPosture posture, ThreadKind kind, string? title = null, string? leadAgentId = null)
    {
        RequireSameBrain();
        ConversationSupport.ValidateKindMatchesPosture(posture, kind);
        await _writeGate.WaitAsync();
        try
        {
            if (ConversationSupport.IsPostureLocked(State) && State.TrustPosture != posture)
            { throw new InvalidOperationException($"ThreadTrustPosture is immutable after creation and cannot be changed from '{State.TrustPosture}' to '{posture}'."); }
            await CommitAsync(State with { TrustPosture = posture, Kind = kind, PostureLocked = true, Title = string.IsNullOrWhiteSpace(title) ? State.Title : title.Trim(), LeadAgentId = string.IsNullOrWhiteSpace(leadAgentId) ? State.LeadAgentId : leadAgentId.Trim() }, announce: false);
        }
        finally { _writeGate.Release(); }
    }

    public async Task Rename(string title, CancellationToken ct = default)
    {
        RequireSameBrain();
        var validTitle = Threads.ValidTitle(title);
        await _writeGate.WaitAsync(ct);
        try { await CommitAsync(State with { Title = validTitle }, announce: true); }
        finally { _writeGate.Release(); }
    }

    public async Task Archive(bool archived = true, CancellationToken ct = default)
    {
        RequireSameBrain();
        await _writeGate.WaitAsync(ct);
        try { await CommitAsync(State with { Archived = archived }, announce: true); }
        finally { _writeGate.Release(); }
    }

    public async Task Seat(string agentId, AgentDefinition definition)
    {
        RequireSameBrain();
        await _writeGate.WaitAsync();
        try
        {
            if (ConversationSupport.PrepareSeat(State, agentId, definition, RequireCaller().HumanPresent) is { } next)
            {
                await CommitAsync(next, announce: true);
            }
        }
        finally { _writeGate.Release(); }
    }

    public Task<AgentDefinition?> ReadSeatedAgent(string agentId, CancellationToken ct = default)
    {
        RequireSameBrain();
        if (string.IsNullOrWhiteSpace(agentId)) { return Task.FromResult<AgentDefinition?>(null); }
        var token = agentId.Trim().TrimStart('@');
        var match = State.Agents.FirstOrDefault(a =>
            string.Equals(a.AgentId, token, StringComparison.OrdinalIgnoreCase)
            || string.Equals(a.Definition.Handle?.TrimStart('@'), token, StringComparison.OrdinalIgnoreCase));
        return Task.FromResult(match?.Definition);
    }

    public async Task Invite(AccountId friend, BrainId? friendBrain = null, Role role = Role.Editor)
    {
        RequireSameBrain();
        BrainId targetBrain;
        string? title;
        ThreadKind kind;
        await _writeGate.WaitAsync();
        try
        {
            var (next, invitedBrain) = await Sup.InviteAsync(State, friend, friendBrain, role);
            await CommitAsync(next, announce: false);
            targetBrain = invitedBrain;
            title = State.Title;
            kind = State.Kind;
        }
        finally { _writeGate.Release(); }
        await Sup.DirectoryOf(targetBrain).Invited(Id, title, kind);
    }

    public async Task Pin(string screenType, string screenKey = "default")
    {
        RequireSameBrain();
        var changed = false;
        await _writeGate.WaitAsync();
        try
        {
            if (await Sup.PinAsync(State, screenType, screenKey) is { } next)
            {
                await CommitAsync(next, announce: true);
                changed = true;
            }
        }
        finally { _writeGate.Release(); }
        if (changed) { await Sup.NudgeDirectoriesAsync(State); }
    }

    public async Task<PublishedView> Act(string screenType, string screenKey, Command command)
    {
        var view = await Sup.ActAsync(State, screenType, screenKey, command);
        await _writeGate.WaitAsync();
        try { await CommitAsync(State, announce: true); }
        finally { _writeGate.Release(); }
        await Sup.NudgeDirectoriesAsync(State);
        return view;
    }

    public async Task Here() => _presence[await Sup.RequireSeat(State, requireEditor: false)] = Clock.GetUtcNow();

    public async Task SetTyping(bool isTyping, CancellationToken ct = default)
    {
        _ = ct;
        var account = await Sup.RequireSeat(State, requireEditor: false);
        _presence[account] = Clock.GetUtcNow();
        await PublishEphemeral(new ConversationTyping(ConvId, account, isTyping));
    }

    public async Task Leave()
    {
        var account = await Sup.RequireSeat(State, requireEditor: false);
        _presence.Remove(account);
        if (IsSameBrainCaller()) { return; }
        await _writeGate.WaitAsync();
        try
        {
            if (await Sup.RevokeMemberAsync(State, account) is { } next) { await CommitAsync(next, announce: true); }
        }
        finally { _writeGate.Release(); }
        await Sup.NudgeDirectoriesAsync(State);
    }

    public async Task React(EntryId target, string emoji, bool remove = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(emoji);
        var clean = emoji.Trim();
        if (clean.Length > ConversationEdits.MaxEmojiCharacters) { throw new ArgumentException($"Reaction emoji cannot exceed {ConversationEdits.MaxEmojiCharacters} characters.", nameof(emoji)); }
        await CommitLogEditAsync(account => ConversationEdits.React(State.Log, State.Revision + 1, target, clean, account, remove));
    }

    public async Task Edit(EntryId target, string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        var trimmed = text.Trim();
        if (trimmed.Length > MaxSayCharacters) { throw new ArgumentOutOfRangeException(nameof(text), $"Message exceeds the {MaxSayCharacters}-character limit."); }
        var masked = await Sup.Mask(trimmed);
        await CommitLogEditAsync(account => ConversationEdits.Edit(State.Log, State.Revision + 1, target, masked, account, Clock.GetUtcNow()));
    }

    public Task Delete(EntryId target)
        => CommitLogEditAsync(account => ConversationEdits.Delete(State.Log, State.Revision + 1, target, account, IsSameBrainCaller(), Clock.GetUtcNow()));

    [On]
    public async Task On(FriendRemoved removed)
    {
        ArgumentNullException.ThrowIfNull(removed);
        _presence.Remove(removed.Account.Value);
        await _writeGate.WaitAsync();
        try
        {
            if (await Sup.RevokeMemberAsync(State, removed.Account.Value) is { } next) { await CommitAsync(next, announce: false); }
        }
        finally { _writeGate.Release(); }
    }

    private async Task CommitLogEditAsync(Func<string, LoggedEntry[]> transform)
    {
        var account = await Sup.RequireSeat(State, requireEditor: true);
        await _writeGate.WaitAsync();
        try { await CommitAsync(State with { Log = transform(account) }, announce: true); }
        finally { _writeGate.Release(); }
        if (State.TrustPosture == ThreadTrustPosture.CrossBrainShared) { await Sup.NudgeDirectoriesAsync(State); }
    }

    private async Task<ConversationEntry> CommitAssistantReplyAsync(
        string replyId,
        EntryId entryId,
        string agentHandle,
        string maskedText,
        Visibility visibility,
        UiCardPayload[]? cards,
        EntryId? replaces,
        string? singleTool,
        CancellationToken ct)
    {
        ConversationEntry entry;
        AssistantReplyPosted? signal;
        string userText;
        ThreadTrustPosture posture;
        await _writeGate.WaitAsync(ct);
        try
        {
            userText = State.Log.Select(static l => l.Entry).OfType<Said>().LastOrDefault(s => !s.Deleted && s.By is Participant.Human)?.Text
                ?? State.ActiveRun?.UserText
                ?? string.Empty;
            var (next, builtEntry, builtSignal) = Sup.PrepareAssistantReply(State, ConvId, replyId, entryId, agentHandle, maskedText, model: null, visibility, cards, replaces);
            await CommitAsync(next, announce: true);
            entry = builtEntry;
            signal = builtSignal;
            posture = State.TrustPosture;
        }
        finally { _writeGate.Release(); }

        if (signal is not null) { await Publish(signal); }
        if (posture != ThreadTrustPosture.CrossBrainShared && (!string.IsNullOrWhiteSpace(userText) || !string.IsNullOrWhiteSpace(maskedText)))
        {
            var normalizedAgent = string.IsNullOrWhiteSpace(agentHandle) ? Sup.DefaultAgentId : agentHandle.Trim().TrimStart('@');
            var settled = new TurnSettled(
                ConvId.Value,
                replyId,
                normalizedAgent,
                TurnSettled.Clip(userText),
                TurnSettled.Clip(maskedText))
            {
                MemoryScopeKey = $"memory/bots/{normalizedAgent.ToLowerInvariant()}",
                SingleTool = string.IsNullOrWhiteSpace(singleTool) ? null : singleTool.Trim(),
            };
            await Publish(settled);
        }
        if (posture == ThreadTrustPosture.CrossBrainShared) { await Sup.NudgeDirectoriesAsync(State); }
        return entry;
    }

    private async Task CommitAsync(ConversationState next, bool announce, string? activityText = null)
    {
        using var _ = Sup.OwnModuleIfForeign();
        var committed = next with { Revision = announce ? State.Revision + 1 : State.Revision };
        await Store(committed);
        if (!announce) { return; }
        string? latest = committed.ActiveRun is null && ConversationSupport.LatestPreview(committed) is var line && !string.Equals(line, _announcedLine ?? "", StringComparison.Ordinal) ? (_announcedLine = line) : null;
        try { await Publish(new ConversationChanged(ConvId, committed.Revision) { ActivityText = activityText is null ? null : ConversationSupport.ClipActivity(activityText), LatestLine = latest }); }
        catch (Exception error) { Logger.LogWarning(error, "ConversationChanged signal delivery failed."); }
    }

    private string RequireSameBrainOwner() { RequireSameBrain(); return CallerAccount().Value; }
}
