using System.Collections.Concurrent;
using IntoChat.Access;
using IntoChat.Capabilities.Identity;
using IntoChat.Chat;
using IntoChat.Modules.AI.Agents;
using IntoChat.Modules.AI.Models;
using IntoChat.Modules.AI.Resonance;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.Modules.AI.Conversations;

[Neuron(ChatDefaults.ThreadNeuronType)]
internal sealed partial class ConversationNeuron(
    IServiceProvider? services = null,
    ISecretRedactor? redactor = null,
    TimeProvider? clock = null,
    IModelInference? inference = null,
    ILogger<ConversationNeuron>? logger = null,
    ILoggerFactory? loggerFactory = null)
    : Neuron<ConversationState>
{
    internal const int CurrentStateSchemaVersion = 1;

    private readonly ConcurrentDictionary<string, CancellationTokenSource> _activeTurns = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Task<AgentTurnOutcome>> _inFlightByMessageKey = new(StringComparer.Ordinal);
    private ConversationSupport? _sup;
    private ChatThreadTurnCoordinator? _coordinator;
    private ConversationTurnService? _turnService;
    private ConversationMembershipHandler? _membership;
    private string? _announcedLine;

    internal Dictionary<string, DateTimeOffset> Presence { get; } = new(StringComparer.Ordinal);
    internal Dictionary<string, ConversationReplyBuffer> Replies { get; } = new(StringComparer.Ordinal);
    internal Dictionary<string, GiTurnReceipt> PendingGiReceipts { get; } = new(StringComparer.Ordinal);
    internal ILogger Logger { get; } = (ILogger?)logger ?? NullLogger<ConversationNeuron>.Instance;
    internal IServiceProvider? Services => services;
    internal TimeProvider Clock { get; } = clock ?? services?.GetService<TimeProvider>() ?? DefaultConversationClock.Instance;
    internal ConversationId ConvId => ConversationSupport.ParseConvId(Id);
    internal ConversationSupport Sup => _sup ??= new(services, Context, Brain, Id, redactor, Clock, Logger);
    internal ConversationState StateValue => State;
    internal INeuronContext NeuronContextValue => Context;
    internal DigitalBrain.IBrain BrainValue => Brain;
    internal NeuronId NeuronIdValue => Id;

    private ChatThreadTurnCoordinator Coordinator => _coordinator ??= new(this);
    private ConversationTurnService TurnService => _turnService ??= new(this, Coordinator);
    private ConversationMembershipHandler Membership => _membership ??= new(this, TurnService);

    internal AccountId CallerAccountId() => Context.Caller?.For?.Account is { Length: > 0 } a ? new AccountId(a) : new AccountId(Id.Brain.Value);
    internal void RequireSameBrainAccess() => RequireSameBrain();
    internal bool IsSameBrain() => IsSameBrainCaller();
    internal Caller RequireCallerIdentity() => RequireCaller();
    internal string RequireSameBrainOwner() { RequireSameBrain(); return CallerAccountId().Value; }
    internal Task StoreStateAsync(ConversationState next) => Store(next);
    internal Task PublishSignalAsync<TSignal>(TSignal signal) where TSignal : Signal => Publish(signal);
    internal Task PublishEphemeralSignalAsync<TSignal>(TSignal signal) where TSignal : Signal => PublishEphemeral(signal);

    internal static ConversationState MigrateState(ConversationState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return state.SchemaVersion >= CurrentStateSchemaVersion ? state : state with { SchemaVersion = CurrentStateSchemaVersion };
    }

    protected override Task OnActivate(CancellationToken cancellationToken) => TurnService.OnActivateAsync(cancellationToken);

    protected override async Task OnDeactivate(DeactivationCause cause, CancellationToken cancellationToken)
    {
        await TurnService.OnDeactivateAsync();
        await base.OnDeactivate(cause, cancellationToken);
    }

    protected override Task OnReminder(string name, CancellationToken cancellationToken) => Coordinator.OnReminderAsync(name);

    internal void CancelActiveTurn(string runId)
    {
        if (!string.IsNullOrWhiteSpace(runId) && _activeTurns.TryGetValue(runId, out var cts))
        {
            try { cts.Cancel(); }
            catch (ObjectDisposedException ex) { Logger.LogDebug(ex, "Turn cancellation source for {RunId} was already disposed.", runId); }
        }
    }

    internal void LaunchBackgroundTurn(AgentTurnRequest request)
    {
        var caller = Context.Caller;
        var edge = services?.GetService<CallerAuthority>();
        _ = Task.Run(async () =>
        {
            using var _ = edge is not null && caller is not null ? edge.Enter(caller) : null;
            try
            {
                await ExecuteTurnDeduplicatedAsync(request, CancellationToken.None);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Logger.LogWarning(ex, "Background turn execution failed for {ConversationKey}.", Id.FullKey());
            }
        });
    }

    internal Task<AgentTurnOutcome> ExecuteTurnDeduplicatedAsync(AgentTurnRequest request, CancellationToken ct)
    {
        var conversationKey = AgentTurnHelpers.NormalizeConversationKey(request.ConversationKey, Id.Brain);
        if (string.IsNullOrWhiteSpace(request.MessageId))
        {
            return CreatePipeline().ExecuteTurnCoreAsync(request, conversationKey, Id, ct);
        }

        var dedupKey = $"{conversationKey}::{request.MessageId.Trim()}";
        return _inFlightByMessageKey.GetOrAdd(dedupKey, _ => RunDeduplicatedCoreAsync(dedupKey, request, conversationKey, ct));
    }

    private async Task<AgentTurnOutcome> RunDeduplicatedCoreAsync(
        string dedupKey, AgentTurnRequest request, string conversationKey, CancellationToken ct)
    {
        try
        {
            return await CreatePipeline().ExecuteTurnCoreAsync(request, conversationKey, Id, ct);
        }
        finally
        {
            _inFlightByMessageKey.TryRemove(dedupKey, out _);
        }
    }

    private TurnExecutionPipeline CreatePipeline()
        => new(Brain, Context, Id.Brain, services, inference, Logger, loggerFactory, _activeTurns);

    internal async Task CommitStateAsync(ConversationState next, bool announce, string? activityText = null, bool appendNewToStore = true)
    {
        using var moduleScope = Sup.OwnModuleIfForeign();
        var committed = next with
        {
            SchemaVersion = next.SchemaVersion < CurrentStateSchemaVersion ? CurrentStateSchemaVersion : next.SchemaVersion,
            Revision = announce ? State.Revision + 1 : State.Revision,
        };
        var toPersist = committed;
        if (services?.GetService<IConversationStore>() is { } convStore)
        {
            if (appendNewToStore && committed.Log.Length > State.Log.Length)
            {
                for (var i = State.Log.Length; i < committed.Log.Length; i++)
                {
                    await convStore.AppendAsync(Id.Brain, ConvId, committed.Log[i].Revision, committed.Log[i].Entry);
                }
            }

            toPersist = committed with { Log = [] };
        }
        await Store(toPersist);
        if (!announce) { return; }

        var latest = committed.ActiveRun is null
            && ConversationSupport.LatestPreview(committed) is var line
            && !string.Equals(line, _announcedLine ?? string.Empty, StringComparison.Ordinal)
                ? (_announcedLine = line)
                : null;
        var changed = new ConversationChanged(ConvId, committed.Revision)
        {
            ActivityText = activityText is null ? null : ConversationSupport.ClipActivity(activityText),
            LatestLine = latest,
        };
        await Publish(changed);
        if (committed.TrustPosture != ThreadTrustPosture.CrossBrainShared && Context.ClassOf(ChatDefaults.ShelfNeuronType) is not null && services is not null)
        {
            ChatRuntimeDispatcher.DispatchDetached(services, Id, GetType(), ChatDefaults.ShelfId(Id.Brain), changed);
        }
        else if (committed.TrustPosture == ThreadTrustPosture.CrossBrainShared
                 && committed.Members.Length > 0
                 && Context.ClassOf(ChatDefaults.ShelfNeuronType) is not null
                 && services is not null)
        {
            var preview = latest ?? activityText;
            var relayChanged = new RelayChatRevisionChanged(
                Id,
                committed.Revision,
                preview is null ? null : ConversationSupport.ClipActivity(preview));
            foreach (var member in committed.Members)
            {
                if (member.Brain == Id.Brain) { continue; }
                await RelayToMemberShelfAsync(member.Brain, relayChanged);
            }
        }
    }

    internal async Task RelayToMemberShelfAsync(BrainId targetBrain, Signal signal)
    {
        if (targetBrain == Id.Brain || services is null || Context.ClassOf(ChatDefaults.ShelfNeuronType) is null)
        {
            return;
        }

        var shelfId = ChatDefaults.ShelfId(targetBrain);
        if (ChatRuntimeDispatcher.CurrentCaller(services)?.Via == shelfId)
        {
            ChatRuntimeDispatcher.DispatchDetached(services, Id, GetType(), shelfId, signal);
            return;
        }

        try
        {
            using var hop = ChatRuntimeDispatcher.EnterHop(services, Id, GetType());
            await ChatRuntimeDispatcher.DispatchAsync(services, shelfId, signal);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Logger.LogDebug(ex, "Cross-brain shelf relay '{SignalType}' from {Thread} to {TargetShelf} skipped.", signal.GetType().Name, Id, shelfId);
        }
    }

    private async Task GuardedAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await Publish(new ChatOperationFaulted(ex.GetType().FullName ?? ex.GetType().Name, ex.Message));
        }
    }
}
