using DigitalBrain;
using DigitalBrain.Confirmation;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Signals;
using IntoChat.OS.Host.Primitives;
using IntoChat.OS.Modules.AI.Agents.Context;
using IntoChat.OS.Modules.AI.Agents.Context.Signals;
using IntoChat.OS.Modules.AI.Agents.Signals;
using IntoChat.OS.Modules.Apps.Approvals;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps;

[DigitalBrain.Neurons.Neuron("ino.presence")]
internal sealed partial class PresenceNeuron(
    ISignalHistory history,
    ILogger<PresenceNeuron> logger) : DigitalBrain.Neurons.Neuron<Presence>, IPresence
{
    private static readonly TimeSpan ListeningWindow = TimeSpan.FromSeconds(2);
    private const string WindowTimer = "presence.window";

    private readonly Dictionary<(string Context, string Name), string> _interrupts = [];
    private string? _conversationId;
    private PresenceSnapshotEvaluator.RunSnapshot? _run;
    private string? _lastTrace;
    private DateTimeOffset _turnStarted = DateTimeOffset.MinValue;
    private bool _blocked;
    private ContextEntry? _focus;
    private (string Context, string Name)? _focusAt;
    private PresenceSnapshotEvaluator.WaitSnapshot? _wait;

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await Context.Wires.EnsureBrainWide([
            typeof(ConversationChanged), typeof(ThreadDirectoryChanged),
            typeof(ContextUpdated), typeof(ContextRemoved),
            typeof(ConfirmationRequested), typeof(ConfirmationResolved),
        ]);
        await Quietly(async () => _conversationId = await Get<IThreadDirectory>(new NeuronId(Id.Brain, Threads.Type, IThreadDirectory.DefaultKey)).Current(), "sessions");
        await Rebuild();
    }

    protected override Task OnReminder(string name, CancellationToken cancellationToken) => name == WindowTimer ? Recompute() : Task.CompletedTask;

    public Task<Presence> Read(CancellationToken ct = default) => Task.FromResult(State);

    [On]
    public async Task OnSessionsChanged(ThreadDirectoryChanged changed)
    {
        ArgumentNullException.ThrowIfNull(changed);
        string? next = _conversationId;
        await Quietly(async () => next = await Get<IThreadDirectory>(new NeuronId(Id.Brain, Threads.Type, IThreadDirectory.DefaultKey)).Current(), "sessions");
        if (string.Equals(next, _conversationId, StringComparison.Ordinal)) { return; }
        _conversationId = next;
        await Rebuild();
    }

    [On]
    public async Task OnConversationChanged(ConversationChanged changed)
    {
        ArgumentNullException.ThrowIfNull(changed);
        if (string.IsNullOrWhiteSpace(_conversationId) || !string.Equals(changed.Id.Value, _conversationId, StringComparison.Ordinal)) { return; }
        await Quietly(async () => ApplyConversationView(await Get<IConversation>(new NeuronId(Id.Brain, IConversation.Type, IConversation.KeyOf(changed.Id))).Read()), "conversation");
        await Recompute();
    }

    [On]
    public async Task OnContextUpdated(ContextUpdated updated)
    {
        ArgumentNullException.ThrowIfNull(updated);
        await Quietly(() => ReadContext(updated.ContextId, updated.Name), "context");
        await Recompute();
    }

    [On]
    public Task OnContextRemoved(ContextRemoved removed)
    {
        ArgumentNullException.ThrowIfNull(removed);
        var at = (removed.ContextId, removed.Name);
        var changed = _interrupts.Remove(at);
        if (_focusAt == at) { _focus = null; _focusAt = null; changed = true; }
        return changed ? Recompute() : Task.CompletedTask;
    }

    [On]
    public async Task OnConfirmationRequested(ConfirmationRequested requested)
    {
        ArgumentNullException.ThrowIfNull(requested);
        await Quietly(ReadApprovals, "approvals");
        await Recompute();
    }

    [On]
    public async Task OnConfirmationResolved(ConfirmationResolved resolved)
    {
        ArgumentNullException.ThrowIfNull(resolved);
        await Quietly(ReadApprovals, "approvals");
        await Recompute();
    }

    private async Task Rebuild()
    {
        _run = null; _lastTrace = null; _blocked = false;
        _interrupts.Clear(); _focus = null; _focusAt = null;
        string[] contexts = [IFocus.ContextKey];
        if (!string.IsNullOrWhiteSpace(_conversationId) && ConversationId.TryParse(_conversationId, out var convId))
        {
            await Quietly(async () =>
            {
                var view = await Get<IConversation>(new NeuronId(Id.Brain, IConversation.Type, IConversation.KeyOf(convId))).Read();
                ApplyConversationView(view);
                contexts = [.. contexts, .. view.Contexts];
            }, "conversation");
        }
        var prefix = Id.Brain.Value + "/";
        foreach (var key in contexts.Select(key => key.StartsWith(prefix, StringComparison.Ordinal) ? key[prefix.Length..] : key).Distinct(StringComparer.Ordinal))
        {
            await Quietly(() => ReadContextEntries(prefix + key), "context");
        }
        await Quietly(ReadApprovals, "approvals");
        await Recompute();
    }

    private void ApplyConversationView(ConversationView view)
    {
        _blocked = view.Blocked;
        if (view.Active is { } active)
        {
            var tool = active.ToolCalls.LastOrDefault(call => call is { Result: null, Code: null, Error: null });
            _run = new PresenceSnapshotEvaluator.RunSnapshot(active.RunId, active.StartedAt, active.TraceId, tool?.Name, tool?.Arguments);
        }
        else { _run = null; }
        _lastTrace = view.Active?.TraceId ?? view.Runs.LastOrDefault(run => run.TraceId is not null)?.TraceId ?? _lastTrace;
        var started = view.Active?.StartedAt ?? view.Runs.LastOrDefault()?.StartedAt;
        if (started is { } at && at > _turnStarted) { _turnStarted = at; }
    }

    private async Task ReadContextEntries(string contextId)
    {
        var prefix = Id.Brain.Value + "/";
        if (!contextId.StartsWith(prefix, StringComparison.Ordinal)) { return; }
        var snapshot = await Get<IAgentContext>(new NeuronId(Id.Brain, "agent-context", contextId[prefix.Length..])).Read();
        foreach (var entry in snapshot.Entries) { Keep(contextId, entry.Name, entry); }
    }

    private async Task ReadContext(string contextId, string name)
    {
        var prefix = Id.Brain.Value + "/";
        if (!contextId.StartsWith(prefix, StringComparison.Ordinal)) { return; }
        var snapshot = await Get<IAgentContext>(new NeuronId(Id.Brain, "agent-context", contextId[prefix.Length..])).Read();
        Keep(contextId, name, snapshot.Entries.FirstOrDefault(item => item.Name == name));
    }

    private void Keep(string contextId, string name, ContextEntry? entry)
    {
        var at = (contextId, name);
        if (entry is not null && entry.EffectiveTags.Contains(ContextTags.Interrupt) && entry.Provenance?.Trust is ContextTrust.User or ContextTrust.Platform)
        {
            _interrupts[at] = entry.Text;
        }
        else { _interrupts.Remove(at); }
        if (entry is not null && entry.EffectiveTags.Contains(ContextTags.UiFocus)) { _focus = entry; _focusAt = at; }
        else if (_focusAt == at) { _focus = null; _focusAt = null; }
    }

    private async Task ReadApprovals()
    {
        var pending = await Get<IApprovals>(IApprovals.Key(Id.Brain.Value)).Pending();
        PresenceSnapshotEvaluator.WaitSnapshot? wait = null;
        foreach (var approval in pending)
        {
            if (approval.Kind == ApprovalKind.SynapseStaged) { wait ??= new PresenceSnapshotEvaluator.WaitSnapshot(null, null, null, approval.Title); break; }
        }
        _wait = wait;
    }

    private async Task Recompute()
    {
        var now = Context.Time.GetUtcNow();
        var trace = _run?.TraceId ?? _lastTrace;
        var kind = trace is null ? null : await NeuronKindOn(trace);
        var next = PresenceSnapshotEvaluator.Evaluate(
            ListeningWindow, now, _run, _wait, _blocked, _interrupts, _focus, _turnStarted, trace, kind, State.Revision);
        Arm(next.State, now);
        if (next == State) { return; }
        var revision = State.Revision + 1;
        await Save(next with { Revision = revision }, new PresenceChanged(revision));
    }

    private void Arm(PresenceState state, DateTimeOffset now)
    {
        DateTimeOffset? closes = state == PresenceState.Listening && _run is { } run ? run.Started + ListeningWindow : null;
        if (closes is { } at) { Context.Timers.Start(WindowTimer, at - now > TimeSpan.Zero ? at - now : TimeSpan.FromMilliseconds(1), null); }
        else { Context.Timers.Stop(WindowTimer); }
    }

    private async Task<string?> NeuronKindOn(string traceId)
    {
        try
        {
            var page = await history.ReadTrace(traceId, 0, SignalPage.MaxLimit, CancellationToken.None);
            return page.Signals.LastOrDefault(item => item.Publisher != Id && item.Signal is not ConversationChanged)?.Publisher.Type;
        }
        catch (Exception error) when (error is not OperationCanceledException and not OutOfMemoryException)
        {
            LogUnread(logger, error, "trace");
            return null;
        }
    }

    private async Task Quietly(Func<Task> read, string what)
    {
        try { await read(); }
        catch (Exception error) when (error is not OperationCanceledException and not OutOfMemoryException) { LogUnread(logger, error, what); }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Ino's presence could not read its {What}; it keeps what it had")]
    private static partial void LogUnread(ILogger logger, Exception exception, string what);
}
