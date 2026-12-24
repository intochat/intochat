using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Text.Json;
using IntoChat.Invocation;
using IntoChat.Neurons;
using IntoChat.Units;

namespace IntoChat.UI;

public abstract class Screen<TState> : Neuron<TState>, IScreen where TState : class, new()
{
    private static readonly string LoadedMarker = new("loaded".ToCharArray());
    private static readonly bool StateDeclaresStateProperty = ComputeStateDeclaresStateProperty();

    private PublishedView? _view;
    private Dictionary<string, ScreenChildEntry> _children = new(StringComparer.Ordinal);
    private Dictionary<string, ScreenChildEntry>? _rendering;
    private string _cause = "reaction";

    protected string Alias => Id.Type;
    protected abstract View Render(TState state);

    protected Task Show(TState next, params Signal[] facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        return Save(next, [new StateChanged(Id.ToString(), _cause), .. facts]);
    }

    protected static Command Sends<TSignal>(TSignal signal) where TSignal : Signal => ScreenCommands.Sends(signal);
    protected T Get<T>(string key) where T : class => Get<T>(IdOf(typeof(T), key));
    protected Task Follow<TSource, TSignal>(string key) where TSource : class where TSignal : Signal => Context.Wires.Ensure<TSignal>(IdOf(typeof(TSource), key));
    protected Task FollowChild<TChild, TSignal>(string key) where TChild : class where TSignal : Signal => Follow<TChild, TSignal>(ScreenExtensions.ChildAddress(Id, key));
    protected Task UnfollowChild<TChild>(string key) where TChild : class => Context.Wires.Remove(IdOf(typeof(TChild), ScreenExtensions.ChildAddress(Id, key)));

    protected string? SignalChild
    {
        get
        {
            if (DeliveryScope.PublisherFor(this) is not { } from || from.Brain != Id.Brain) { return null; }
            var prefix = Id + "/";
            return from.Key.StartsWith(prefix, StringComparison.Ordinal) && from.Key.IndexOf('/', prefix.Length) < 0 && from.Key.Length > prefix.Length
                ? from.Key[prefix.Length..] : null;
        }
    }

    public View Preview(TState state) { ArgumentNullException.ThrowIfNull(state); return RenderDetached(state); }
    public Node PreviewNode(TState state) => Preview(state).Root;

    protected async Task<bool> Apply(Decision<TState> decision)
    {
        ArgumentNullException.ThrowIfNull(decision);
        if (decision.IsRefused) { await PublishEphemeral(decision.Rejection).ConfigureAwait(true); return false; }
        await (decision.Events.Count > 0 ? Save(decision.Next, decision.Events) : Store(decision.Next)).ConfigureAwait(true);
        return true;
    }

    protected View RenderDetached(TState state)
    {
        var outer = _rendering;
        _rendering = new Dictionary<string, ScreenChildEntry>(StringComparer.Ordinal);
        try { return Render(state); }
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
        if (!rendering.TryAdd(key, new ScreenChildEntry(child))) { throw new InvalidOperationException($"The view of '{Alias}' names child '{key}' twice."); }
        var controlType = neuronType.StartsWith("control.", StringComparison.Ordinal) ? neuronType : null;
        return new NeuronRef(NeuronRef.ChildKind, child.ToString(), NeuronType: controlType);
    }

    protected Task Send(Command command)
    {
        try { return SendCore(command); }
        catch (Exception error) when (error is ArgumentException or ActivationRefusedException) { return Task.FromException(error); }
    }

    private Task SendCore(Command command)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentException.ThrowIfNullOrWhiteSpace(command.Target);
        ArgumentException.ThrowIfNullOrWhiteSpace(command.Signal);
        if (command.Target is "." or "/")
        {
            var payload = ViewNodes.Payload(command.Args, fieldValue: null, by: Context.Caller?.For?.Principal);
            return Handle(command.Signal, payload);
        }
        var child = Hop(command.Target, out var rest);
        return Get<IScreen>(child.Id).Dispatch(command with { Target = rest, Props = null });
    }

    public Task<PublishedView?> ReadChild(string path)
    {
        try
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            var childEntry = Hop(path, out var rest);
            var child = Get<IScreen>(childEntry.Id);
            return rest == "." ? child.Read() : child.ReadChild(rest);
        }
        catch (Exception error) when (error is ArgumentException or ActivationRefusedException) { return Task.FromException<PublishedView?>(error); }
    }

    private ScreenChildEntry Hop(string target, out string rest)
    {
        (var key, rest) = ScreenViewCodec.ParseTargetPath(target);
        return _children.TryGetValue(key, out var child) ? child : throw new ActivationRefusedException(ActivationRefusedException.UnknownChild);
    }

    private bool NotFromParent() => ScreenViewCodec.ParentIdOf(Id) is { } parent && !(Context.Caller is { Inside: true, Via: { } via } && via == parent);

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        if (_view is not null) { _ = RenderValidated(State, out _children); return; }
        if (ReferenceEquals(_cause, LoadedMarker))
        {
            _cause = "reaction";
            _view = new PublishedView(Alias, 1, RenderValidated(State, out var children));
            _children = children;
            return;
        }
        _cause = "activate";
        try { await Show(State).ConfigureAwait(true); }
        finally { _cause = "reaction"; }
    }

    public Task<PublishedView?> Open() => Read(Alias);
    public virtual Task<PublishedView?> Read(string? alias = null)
        => Task.FromResult(_view is { } view && (alias is null || string.Equals(view.Alias, alias, StringComparison.Ordinal)) ? view : null);
    public Task Dispatch(Command command) => NotFromParent() ? Task.FromException(new ActivationRefusedException("control.notFromParent")) : Send(command);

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
            var dispatched = (Signal?)RuntimeProtocol.Deserialize(payload, handler.SignalType) ?? throw new ArgumentException($"The payload of '{alias}' is null.", nameof(payload));
            return InvokeHandler(alias, handler.Dispatch, dispatched);
        }
        var type = ScreenSignals.Find(GetType(), alias) ?? throw new ArgumentException($"Screen '{Alias}' has no [On] reaction for '{alias}'.", nameof(alias));
        var signal = (Signal?)RuntimeProtocol.Deserialize(payload, type) ?? throw new ArgumentException($"The payload of '{alias}' is null.", nameof(payload));
        return InvokeFallback(alias, signal);
    }

    private async Task InvokeHandler(string alias, Func<object, Signal, CancellationToken, Task> dispatch, Signal signal)
    {
        _cause = alias;
        try { await dispatch(this, signal, CancellationToken.None).ConfigureAwait(true); }
        finally { _cause = "reaction"; }
    }

    private async Task InvokeFallback(string alias, Signal signal)
    {
        _cause = alias;
        try { _ = await ReactionTable.React(this, signal, CancellationToken.None).ConfigureAwait(true); }
        finally { _cause = "reaction"; }
    }

    [UnconditionalSuppressMessage("Trimming", "IL2090", Justification = "Screen TState types and public properties are preserved at compile time by AotPreservationGenerator.")]
    private static bool ComputeStateDeclaresStateProperty()
        => typeof(TState).GetProperties(BindingFlags.Public | BindingFlags.Instance).Any(static p => string.Equals(p.Name, "State", StringComparison.OrdinalIgnoreCase));

    internal override async Task<TState?> LoadState()
    {
        _cause = "reaction";
        _view = null;
        if (await TryLoadJsonEnvelopeAsync().ConfigureAwait(true) is { Found: true } loaded) { return loaded.State; }
        if (await Seat.Load<TState>().ConfigureAwait(true) is { } direct) { _cause = LoadedMarker; return direct; }
        var stored = await Seat.Load<StoredState<TState>>().ConfigureAwait(true);
        _view = stored?.View;
        if (stored?.State is not null && stored.View is not null) { _cause = LoadedMarker; }
        return stored?.State;
    }

    private async Task<(bool Found, TState? State)> TryLoadJsonEnvelopeAsync()
    {
        using var doc = await Seat.Load<JsonDocument>().ConfigureAwait(true);
        if (doc is not { RootElement: { ValueKind: JsonValueKind.Object } root }) { return (false, null); }
        if (ScreenViewCodec.IsLegacyStoredStateEnvelope(root, StateDeclaresStateProperty))
        {
            var legacy = (StoredState<TState>?)RuntimeProtocol.Deserialize(root, typeof(StoredState<TState>));
            _view = legacy?.View;
            if (legacy?.State is not null && legacy.View is not null) { _cause = LoadedMarker; }
            return (true, legacy?.State);
        }
        var loaded = (TState?)RuntimeProtocol.Deserialize(root, typeof(TState));
        if (loaded is not null) { _cause = LoadedMarker; }
        return (true, loaded);
    }

    internal override Task StoreState(TState next, IReadOnlyList<Signal> signals)
    {
        var wire = RenderValidated(next, out var children);
        var shown = _view is { } current && current.View.GetRawText() == wire.GetRawText() ? current : new PublishedView(Alias, (_view?.Generation ?? 0) + 1, wire);
        IReadOnlyList<Signal> entry = ReferenceEquals(shown, _view) ? signals : [.. signals, new ViewChanged(Alias, shown.Generation)];
        return SaveAndCacheView(next, entry, shown, children);
    }

    private async Task SaveAndCacheView(TState next, IReadOnlyList<Signal> entry, object shown, Dictionary<string, ScreenChildEntry> children)
    {
        await Seat.Save(next, entry).ConfigureAwait(true);
        _view = (PublishedView)shown;
        _children = children;
        _cause = "reaction";
    }

    private JsonElement RenderValidated(TState state, out Dictionary<string, ScreenChildEntry> children)
    {
        children = new Dictionary<string, ScreenChildEntry>(StringComparer.Ordinal);
        _rendering = children;
        View view;
        try { view = Render(state); }
        finally { _rendering = null; }
        return ScreenViewCodec.EncodeValidatedView(Alias, view);
    }

    private NeuronId IdOf(Type contract, string key) => new(Id.Brain, ScreenViewCodec.TypeOf(contract), key);
}
