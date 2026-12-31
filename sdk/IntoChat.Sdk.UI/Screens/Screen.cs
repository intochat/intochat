using System.Text.Json;
using IntoChat.Invocation;
using IntoChat.Neurons;
using IntoChat.Rules;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Orleans;
using IntoChat.Sdk.UI.Controls;
using IntoChat.Sdk.UI.Runtime;
using IntoChat.Sdk.UI.Signals;
using IntoChat.Telemetry;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Orleans.Runtime;
using Orleans.Storage;
using Orleans.Utilities;

namespace IntoChat.Sdk.UI.Screens;

public abstract class Screen<TState> : Neuron<TState>, IScreen
    where TState : class, new()
{
    private const string ParentHopKey = "db.screen.parent";

    private PublishedView? _view;
    private Dictionary<string, ScreenChildEntry> _children = new(StringComparer.Ordinal);
    private Dictionary<string, ScreenChildEntry>? _rendering;
    private ObserverManager<IScreenViewObserver>? _viewObservers;
    private string _cause = "reaction";
    private bool _inHandle;

    private ObserverManager<IScreenViewObserver> ViewObservers
        => _viewObservers ??= new ObserverManager<IScreenViewObserver>(
            TimeSpan.FromMinutes(10),
            (IsAttached ? Services.GetService<ILoggerFactory>()?.CreateLogger(GetType()) : null) ?? NullLogger.Instance);

    protected Screen(IPersistentState<TState> state)
        : base(state)
    {
    }

    protected Screen()
        : base()
    {
    }

    protected string Alias => Id.Type;

    protected IBrain Brain => Services.GetRequiredService<IGrainBrainResolver>().ResolveBrain(Id.Brain);

    protected abstract View Render(TState state);

    protected Task Show(TState next, params Signal[] facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        return Save(next, [new StateChanged(Id.ToString(), _cause), .. facts]);
    }

    protected async Task ShowEphemeral(TState next, params Signal[] facts)
    {
        ArgumentNullException.ThrowIfNull(next);
        ArgumentNullException.ThrowIfNull(facts);
        var wire = RenderValidated(next, out var children);
        var shown = _view is { } current && current.View.GetRawText() == wire.GetRawText()
            ? current
            : new PublishedView(Alias, (_view?.Generation ?? 0) + 1, wire);
        var changed = !ReferenceEquals(shown, _view);
        PersistentState.State = next;
        _view = shown;
        _children = children;
        _cause = "reaction";
        if (changed)
        {
            if (_viewObservers is not null)
            {
                await _viewObservers.Notify(o => o.OnViewChanged(shown));
            }

            await EmitEphemeral(new ViewChanged(Alias, shown.Generation));
        }

        for (var i = 0; i < facts.Length; i++)
        {
            await Emit(facts[i]);
        }
    }

    protected static Command Sends<TSignal>() where TSignal : Signal => ScreenCommands.Sends<TSignal>();

    protected static Command Sends<TSignal>(TSignal signal) where TSignal : Signal => ScreenCommands.Sends(signal);

    protected new T Get<T>(string key) where T : class => ResolveContract<T>(IdOf(typeof(T), key));

    protected T ResolveContract<T>(NeuronId id) where T : class
    {
        if (ContractGrainBridge.TryResolve(Services, typeof(T), id, out var resolved) && resolved is T typed)
        {
            return typed;
        }

        return Services.GetRequiredService<INeuronProxies>().Get<T>(id);
    }

    public View Preview(TState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return RenderDetached(state);
    }

    protected async Task<bool> Apply(Decision<TState> decision)
    {
        ArgumentNullException.ThrowIfNull(decision);
        if (decision.IsRefused)
        {
            await EmitEphemeral(decision.Rejection);
            return false;
        }

        await (decision.Events.Count > 0 ? Save(decision.Next, decision.Events) : Store(decision.Next));
        return true;
    }

    private View RenderDetached(TState state)
    {
        var outer = _rendering;
        _rendering = new Dictionary<string, ScreenChildEntry>(StringComparer.Ordinal);
        try
        {
            IntoChatTelemetry.ScreenRenders.Add(1, new KeyValuePair<string, object?>("screen", IsAttached ? Alias : GetType().Name));
            return Render(state);
        }
        finally { _rendering = outer; }
    }

    protected NeuronRef Child<TChild>(string key) where TChild : class => AddChildByType(typeof(TChild), key);

    private NeuronRef AddChildByType(Type childContract, string key)
    {
        ScreenExtensions.CheckChildKey(key);
        var rendering = _rendering ?? throw new InvalidOperationException($"Child '{key}' of '{Alias}' is rendered outside Render.");
        var parent = IsAttached ? Id : new NeuronId(new BrainId("preview"), "preview", "preview");
        var neuronType = ScreenViewCodec.TypeOf(childContract);
        var child = new NeuronId(parent.Brain, neuronType, ScreenExtensions.ChildAddress(parent, key));
        if (!rendering.TryAdd(key, new ScreenChildEntry(child)))
        {
            throw new InvalidOperationException($"The view of '{Alias}' names child '{key}' twice.");
        }

        var controlType = neuronType.StartsWith("control.", StringComparison.Ordinal) ? neuronType : null;
        return new NeuronRef(NeuronRef.ChildKind, child.ToString(), NeuronType: controlType);
    }

    protected Task Send(Command command)
    {
        try { return SendCore(command); }
        catch (Exception error) when (error is ArgumentException or ActivationRefusedException)
        {
            return Task.FromException(error);
        }
    }

    private async Task SendCore(Command command)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentException.ThrowIfNullOrWhiteSpace(command.Target);
        ArgumentException.ThrowIfNullOrWhiteSpace(command.Signal);
        if (command.Target is "." or "/")
        {
            var payload = ViewNodes.Payload(command.Args, fieldValue: null, by: this.Caller?.For?.Principal);
            await Handle(command.Signal, payload);
            return;
        }

        var child = Hop(command.Target, out var rest);
        var caller = (this.Caller ?? Caller.OfKernel(Id.Brain, via: Id)).Hop(via: Id, inside: true, from: Id, fromClass: GetType());
        var carrier = Services.GetService<ICallerCarrier>() ?? OrleansCallerAmbient.Instance;
        var prevParent = RequestContext.Get(ParentHopKey);
        RequestContext.Set(ParentHopKey, Id.ToString());
        try
        {
            using (carrier.EnterKernelScope(clearCaller: false))
            using (carrier.Enter(caller))
            {
                await ResolveContract<IScreen>(child.Id).Dispatch(command with { Target = rest, Props = null });
            }
        }
        finally
        {
            if (prevParent is null) { RequestContext.Remove(ParentHopKey); }
            else { RequestContext.Set(ParentHopKey, prevParent); }
        }
    }

    public Task<PublishedView?> ReadChild(string path)
    {
        try
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            var childEntry = Hop(path, out var rest);
            var child = ResolveContract<IScreen>(childEntry.Id);
            return rest == "." ? child.Read() : child.ReadChild(rest);
        }
        catch (Exception error) when (error is ArgumentException or ActivationRefusedException)
        {
            return Task.FromException<PublishedView?>(error);
        }
    }

    protected bool HasViewObservers => _viewObservers is { Count: > 0 };

    protected virtual Task OnViewObserverSubscribedAsync(int count) => Task.CompletedTask;

    protected virtual Task OnViewObserverUnsubscribedAsync(int count) => Task.CompletedTask;

    public Task SubscribeView(IScreenViewObserver observer)
    {
        ArgumentNullException.ThrowIfNull(observer);
        var wasEmpty = _viewObservers is not { Count: > 0 };
        ViewObservers.Subscribe(observer, observer);
        return wasEmpty ? OnViewObserverSubscribedAsync(ViewObservers.Count) : Task.CompletedTask;
    }

    public Task UnsubscribeView(IScreenViewObserver observer)
    {
        ArgumentNullException.ThrowIfNull(observer);
        if (_viewObservers is null)
        {
            return Task.CompletedTask;
        }

        _viewObservers.Unsubscribe(observer);
        return _viewObservers.Count == 0 ? OnViewObserverUnsubscribedAsync(0) : Task.CompletedTask;
    }

    public Task SubscribeChildView(string path, IScreenViewObserver observer)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(observer);
        var childEntry = Hop(path, out var rest);
        var child = ResolveContract<IScreen>(childEntry.Id);
        return rest == "." ? child.SubscribeView(observer) : child.SubscribeChildView(rest, observer);
    }

    public Task UnsubscribeChildView(string path, IScreenViewObserver observer)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(observer);
        var childEntry = Hop(path, out var rest);
        var child = ResolveContract<IScreen>(childEntry.Id);
        return rest == "." ? child.UnsubscribeView(observer) : child.UnsubscribeChildView(rest, observer);
    }

    private ScreenChildEntry Hop(string target, out string rest)
    {
        (var key, rest) = ScreenViewCodec.ParseTargetPath(target);
        return _children.TryGetValue(key, out var child)
            ? child
            : throw new ActivationRefusedException(ActivationRefusedException.UnknownChild);
    }

    private bool NotFromParent()
        => ScreenViewCodec.ParentIdOf(Id) is { } parent
            && !(this.Caller is { Inside: true, Via: { } via } && via == parent)
            && !(RequestContext.Get(ParentHopKey) is string viaText && string.Equals(viaText, parent.ToString(), StringComparison.Ordinal));

    public override async Task OnActivateAsync(CancellationToken cancellationToken)
    {
        await base.OnActivateAsync(cancellationToken);
        await OnActivate(cancellationToken);
    }

    protected virtual async Task OnActivate(CancellationToken cancellationToken)
    {
        if (_view is not null)
        {
            _ = RenderValidated(State, out _children);
            return;
        }

        if (PersistentState.RecordExists)
        {
            _cause = "reaction";
            _view = new PublishedView(Alias, 1, RenderValidated(State, out var children));
            _children = children;
            return;
        }

        _cause = "activate";
        try { await Show(State); }
        finally { _cause = "reaction"; }
    }

    public Task<PublishedView?> Open() => Read(Alias);

    public virtual Task<PublishedView?> Read(string? alias = null)
        => Task.FromResult(_view is { } view && (alias is null || string.Equals(view.Alias, alias, StringComparison.Ordinal)) ? view : null);

    public Task Dispatch(Command command)
        => NotFromParent() ? Task.FromException(new ActivationRefusedException("control.notFromParent")) : Send(command);

    public Task Request(string signal, JsonElement? args = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(signal);
        return NotFromParent()
            ? Task.FromException(new ActivationRefusedException("control.notFromParent"))
            : Handle(signal, ViewNodes.Payload(args, fieldValue: null, by: null));
    }

    private Task Handle(string alias, JsonElement payload)
    {
        if (ScreenSignals.FindHandler(GetType(), alias) is { } handler)
        {
            var dispatched = (Signal?)RuntimeProtocol.Deserialize(payload, handler.SignalType)
                ?? throw new ArgumentException($"The payload of '{alias}' is null.", nameof(payload));
            return InvokeHandler(alias, handler.Dispatch, dispatched);
        }

        var type = ScreenSignals.Find(GetType(), alias)
            ?? throw new ArgumentException($"Screen '{Alias}' has no [On] reaction for '{alias}'.", nameof(alias));
        var signal = (Signal?)RuntimeProtocol.Deserialize(payload, type)
            ?? throw new ArgumentException($"The payload of '{alias}' is null.", nameof(payload));
        return InvokeFallback(alias, signal);
    }

    private async Task InvokeHandler(string alias, Func<object, Signal, CancellationToken, Task> dispatch, Signal signal)
    {
        _cause = alias;
        _inHandle = true;
        IntoChatTelemetry.ScreenActions.Add(1, new KeyValuePair<string, object?>("screen", Alias), new KeyValuePair<string, object?>("signal", alias));
        try { await dispatch(this, signal, CancellationToken.None); }
        finally
        {
            _inHandle = false;
            _cause = "reaction";
        }
    }

    private async Task InvokeFallback(string alias, Signal signal)
    {
        _cause = alias;
        _inHandle = true;
        IntoChatTelemetry.ScreenActions.Add(1, new KeyValuePair<string, object?>("screen", Alias), new KeyValuePair<string, object?>("signal", alias));
        try { _ = await ReactionTable.React(this, signal, CancellationToken.None); }
        finally
        {
            _inHandle = false;
            _cause = "reaction";
        }
    }

    protected override Task Store(TState next) => SaveAndRenderAsync(next, []);

    protected override Task Save(TState next, IReadOnlyList<Signal> signals) => SaveAndRenderAsync(next, signals);

    private async Task SaveAndRenderAsync(TState next, IReadOnlyList<Signal> signals)
    {
        ArgumentNullException.ThrowIfNull(next);
        if (!_inHandle && !string.Equals(_cause, "activate", StringComparison.Ordinal))
        {
            IntoChatTelemetry.ScreenActions.Add(1, new KeyValuePair<string, object?>("screen", Alias), new KeyValuePair<string, object?>("signal", _cause));
        }

        var wire = RenderValidated(next, out var children);
        var shown = _view is { } current && current.View.GetRawText() == wire.GetRawText()
            ? current
            : new PublishedView(Alias, (_view?.Generation ?? 0) + 1, wire);
        IReadOnlyList<Signal> entry = ReferenceEquals(shown, _view) ? signals : [.. signals, new ViewChanged(Alias, shown.Generation)];

        var previous = PersistentState.State;
        PersistentState.State = next;
        try
        {
            await PersistentState.WriteStateAsync();
        }
        catch (InconsistentStateException)
        {
            // Refresh stale ETag from storage once and re-apply deterministic screen state.
            await PersistentState.ReadStateAsync();
            PersistentState.State = next;
            try
            {
                await PersistentState.WriteStateAsync();
            }
            catch
            {
                PersistentState.State = previous;
                throw;
            }
        }
        catch
        {
            PersistentState.State = previous;
            throw;
        }

        var changed = !ReferenceEquals(shown, _view);
        _view = shown;
        _children = children;
        _cause = "reaction";

        if (changed)
        {
            if (_viewObservers is not null)
            {
                await _viewObservers.Notify(o => o.OnViewChanged(shown));
            }
        }

        for (var i = 0; i < entry.Count; i++)
        {
            await Emit(entry[i]);
        }

        OnCommitted();
    }

    private JsonElement RenderValidated(TState state, out Dictionary<string, ScreenChildEntry> children)
    {
        children = new Dictionary<string, ScreenChildEntry>(StringComparer.Ordinal);
        _rendering = children;
        View view;
        try
        {
            IntoChatTelemetry.ScreenRenders.Add(1, new KeyValuePair<string, object?>("screen", Alias));
            view = Render(state);
        }
        finally { _rendering = null; }
        return ScreenViewCodec.EncodeValidatedView(Alias, view);
    }

    private NeuronId IdOf(Type contract, string key) => new(Id.Brain, ScreenViewCodec.TypeOf(contract), key);
}
