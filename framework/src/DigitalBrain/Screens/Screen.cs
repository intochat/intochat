using System.Reflection;
using System.Text.Json;
using DigitalBrain.Contracts;
using DigitalBrain.Invocation;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using DigitalBrain.Units;

namespace DigitalBrain;

/// <summary>A screen: a neuron whose state has one stored view. The view's alias is the neuron type.</summary>
public abstract class Screen<TState> : Neuron<TState>, IScreen where TState : class, new()
{
    private PublishedView? _view;
    private Dictionary<string, ChildEntry> _children = new(StringComparer.Ordinal);
    private Dictionary<string, ChildEntry>? _rendering;
    private string _cause = "reaction";

    /// <summary>The alias the view is stored under: the neuron type.</summary>
    protected string Alias => Id.Type;

    /// <summary>The view of <paramref name="state"/>. It runs inside the save, so it cannot await: what it shows is in the state.</summary>
    protected abstract View Render(TState state);

    /// <summary>Saves <paramref name="next"/> and its view as one journal entry; <paramref name="facts"/> follow <see cref="StateChanged"/>.</summary>
    protected Task Show(TState next, params Signal[] facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        return Save(next, [new StateChanged(Id.ToString(), _cause), .. facts]);
    }

    /// <summary>The command that brings <paramref name="signal"/> back to this screen's <c>[On]</c> reaction: a <see cref="Button"/> sends it to ".".</summary>
    protected static Command Sends<TSignal>(TSignal signal) where TSignal : Signal => ScreenCommands.Sends(signal);

    /// <summary>A neuron of this brain by its contract's neuron type and a brain-relative <paramref name="key"/>.</summary>
    protected T Get<T>(string key) where T : class => Get<T>(IdOf(typeof(T), key));

    /// <summary>Ensures <typeparamref name="TSignal"/> published by that neuron reaches this screen's <c>[On]</c> reaction. Durable and idempotent.</summary>
    protected Task Follow<TSource, TSignal>(string key) where TSource : class where TSignal : Signal
        => Context.Wires.Ensure<TSignal>(IdOf(typeof(TSource), key));

    /// <summary>Ensures <typeparamref name="TSignal"/> published by this screen's child <paramref name="key"/> (a <typeparamref name="TChild"/>) reaches its <c>[On]</c> reaction, where <see cref="SignalChild"/> names the key. Durable and idempotent.</summary>
    /// <exception cref="ArgumentException">The key is empty, ".", ".." or contains '/'.</exception>
    protected Task FollowChild<TChild, TSignal>(string key) where TChild : class where TSignal : Signal
        => Follow<TChild, TSignal>(ScreenExtensions.ChildAddress(Id, key));

    /// <summary>Removes every signal wire from this screen's child <paramref name="key"/> (a <typeparamref name="TChild"/>).</summary>
    /// <exception cref="ArgumentException">The key is empty, ".", ".." or contains '/'.</exception>
    protected Task UnfollowChild<TChild>(string key) where TChild : class
        => Context.Wires.Remove(IdOf(typeof(TChild), ScreenExtensions.ChildAddress(Id, key)));

    /// <summary>
    /// The key of the child that published the signal the running reaction handles (one <see cref="FollowChild{TChild, TSignal}"/>
    /// wired), or null when the signal came from elsewhere or the reaction runs for a command. It tells two children of one control kind apart.
    /// </summary>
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

    /// <summary>
    /// The view of <paramref name="state"/> drawn outside a save (a preview): children render as in a save but nothing is stored and the
    /// children the current view routes to are unchanged. A screen no runtime attached addresses its children under the brain id "preview", which names no real brain: such child ids
    /// are for drawing only and are never routed (a detached screen has no runtime to route through).
    /// </summary>
    protected View RenderDetached(TState state)
    {
        var outer = _rendering;
        _rendering = new Dictionary<string, ChildEntry>(StringComparer.Ordinal);
        try { return Render(state); }
        finally { _rendering = outer; }
    }

    /// <summary>The view node of this screen's child <paramref name="key"/>, a <typeparamref name="TChild"/> neuron. Rendering it creates nothing; the client's first read of the child (or a <see cref="Send"/>) does.</summary>
    /// <exception cref="InvalidOperationException">Called outside <see cref="Render"/>, or the key is used twice in one view.</exception>
    /// <exception cref="ArgumentException">The key is empty, ".", ".." or contains '/'.</exception>
    protected NeuronRef Child<TChild>(string key) where TChild : class => AddChild<TChild>(key, props: null);

    /// <summary>
    /// The view node of child <paramref name="key"/> with <paramref name="props"/>: the setup this screen decides (label, header,
    /// enabled, content). They are written on the child node and re-render with this screen; the child stores only what the user
    /// changes. A command sent through this screen to a child whose props are disabled is refused with <see cref="ControlProps.Disabled"/>.
    /// Rendering it creates nothing.
    /// </summary>
    /// <exception cref="InvalidOperationException">Called outside <see cref="Render"/>, or the key is used twice in one view.</exception>
    /// <exception cref="ArgumentException">The key is empty, ".", ".." or contains '/'.</exception>
    /// <exception cref="InvalidOperationException">The props hold a child ref: control content is data nodes only, because a child there would
    /// be routed under the control's key instead of this screen's.</exception>
    protected NeuronRef Child<TChild, TProps>(string key, TProps props) where TChild : class, IControl<TProps> where TProps : ControlProps
    {
        ArgumentNullException.ThrowIfNull(props);
        return AddChild<TChild>(key, props);
    }

    /// <summary>Mounts a child control neuron identified by <paramref name="childContract"/> with <paramref name="props"/> during <see cref="Render"/>.</summary>
    public NeuronRef MountControlFromExtension(Type childContract, string key, ControlProps props)
    {
        ArgumentNullException.ThrowIfNull(childContract);
        ArgumentNullException.ThrowIfNull(props);
        return AddChildByType(childContract, key, props);
    }

    private NeuronRef AddChild<TChild>(string key, ControlProps? props) => AddChildByType(typeof(TChild), key, props);

    private NeuronRef AddChildByType(Type childContract, string key, ControlProps? props)
    {
        ScreenExtensions.CheckChildKey(key);
        var rendering = _rendering ?? throw new InvalidOperationException($"Child '{key}' of '{Alias}' is rendered outside Render.");
        var parent = IsAttached ? Id : new NeuronId(new BrainId("preview"), "preview", "preview");
        var neuronType = TypeOf(childContract);
        var child = new NeuronId(parent.Brain, neuronType, ScreenExtensions.ChildAddress(parent, key));
        if (!rendering.TryAdd(key, new ChildEntry(child, props))) { throw new InvalidOperationException($"The view of '{Alias}' names child '{key}' twice."); }
        var controlType = neuronType.StartsWith("control.", StringComparison.Ordinal) ? neuronType : null;
        if (props is null) { return new NeuronRef(NeuronRef.ChildKind, child.ToString(), NeuronType: controlType); }
        var wire = PooledJson.Encode(props, props.GetType());
        if (HoldsChildRef(wire))
        {
            throw new InvalidOperationException($"The props of child '{key}' of '{Alias}' hold a child; control content is data nodes only.");
        }
        return new NeuronRef(NeuronRef.ChildKind, child.ToString(), wire, controlType);
    }

    // True when the JSON holds a neuronRef node of refKind "child" at any depth.
    private static bool HoldsChildRef(JsonElement json) => json.ValueKind switch
    {
        JsonValueKind.Array => json.EnumerateArray().Any(HoldsChildRef),
        JsonValueKind.Object => (json.TryGetProperty("kind", out var kind) && kind.ValueKind == JsonValueKind.String && kind.GetString() == "neuronRef"
                && json.TryGetProperty("refKind", out var refKind) && refKind.ValueKind == JsonValueKind.String && refKind.GetString() == NeuronRef.ChildKind)
            || json.EnumerateObject().Any(property => HoldsChildRef(property.Value)),
        _ => false,
    };

    /// <summary>Sends <paramref name="command"/> to its target: "." is this screen, any other target a child key (optionally "./key") of the current view, or a key path "a/b" resolved hop by hop by each child's own gate. The screen that handles it finds the acting person's principal under "by" in the payload.</summary>
    /// <exception cref="ArgumentException">The target key is empty, "..", or contains '/' after the optional "./" (returned as a faulted task).</exception>
    /// <exception cref="ActivationRefusedException">The current view names no child with that key (<see cref="ActivationRefusedException.UnknownChild"/>).</exception>
    protected Task Send(Command command)
    {
        try
        {
            ArgumentNullException.ThrowIfNull(command);
            ArgumentException.ThrowIfNullOrWhiteSpace(command.Target);
            ArgumentException.ThrowIfNullOrWhiteSpace(command.Signal);
            if (command.Target is "." or "/")
            {
                // The handler hears who acted from the kernel-stamped caller, never from the args: a declared "by" is replaced or dropped.
                var payload = ViewNodes.Payload(command.Args, fieldValue: null, by: Context.Caller?.For?.Principal);
                // Props are a child's only, and a child hears commands only from its parent (Dispatch refuses any other caller), which
                // applied its gates before routing; a screen that is no child never reads props from a command.
                return command.Props is { } props && ParentId is not null ? HandleWithProps(command.Signal, payload, props) : Handle(command.Signal, payload);
            }
            var child = Hop(command.Target, out var rest);
            // The parent decides whether a child is enabled: its props in the current view gate every command routed to the child.
            if (child.Props is { IsEnabled: false }) { throw new ActivationRefusedException(ControlProps.Disabled); }
            // Props that gate commands (a selection's items, its mode) judge a command addressed to their own child before the child is reached.
            if (rest == "." && child.Props is ICommandGate gate && gate.RefusalOf(command.Signal, command.Args) is { } refusal)
            {
                throw new ActivationRefusedException(refusal);
            }
            // A control whose change is this screen's own act (its props carry the command, as a button does) is answered here, in this
            // call, as the person's own press: never by following the child's signal, which would be a reaction.
            if (rest == "." && child.Props is ICommandRedirect redirect && redirect.RedirectOf(command.Signal, command.Args) is { } own)
            {
                return Send(own with { Target = "." });
            }
            // Each hop is the next parent's Dispatch, which applies its own gate; awaited, so the child's failure reaches the caller.
            // The last hop carries this screen's props for the child (and only those: a sender's own Props never pass through).
            return Get<IScreen>(child.Id).Dispatch(command with
            {
                Target = rest,
                Props = rest == "." && child.Props is { } childProps ? PooledJson.Encode(childProps, childProps.GetType()) : null,
            });
        }
        catch (Exception error) when (error is ArgumentException or ActivationRefusedException)
        {
            return Task.FromException(error);
        }
    }

    /// <inheritdoc />
    public Task<PublishedView?> ReadChild(string path)
    {
        try
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            var childEntry = Hop(path, out var rest);
            var child = Get<IScreen>(childEntry.Id);
            return rest == "." ? child.Read() : child.ReadChild(rest);
        }
        catch (Exception error) when (error is ArgumentException or ActivationRefusedException)
        {
            return Task.FromException<PublishedView?>(error);
        }
    }

    // One hop of a key path, the routing Send and ReadChild share: the first key must name a child of the current view; the rest
    // ("." when none) is for that child to resolve, and none of its hops may be empty, "." or "..".
    private ChildEntry Hop(string target, out string rest)
    {
        var path = target.StartsWith("./", StringComparison.Ordinal) ? target[2..] : target;
        var slash = path.IndexOf('/', StringComparison.Ordinal);
        var key = slash < 0 ? path : path[..slash];
        rest = slash < 0 ? "." : path[(slash + 1)..];
        ScreenExtensions.CheckChildKey(key);
        if (!_children.TryGetValue(key, out var child)) { throw new ActivationRefusedException(ActivationRefusedException.UnknownChild); }
        if (rest != "." && rest.Split('/').Any(hop => hop is "" or "." or "..")) { throw new ArgumentException($"Target path '{target}' has an empty, '.' or '..' hop.", nameof(target)); }
        return child;
    }

    /// <summary>
    /// The props the parent gave this screen as a child, as JSON, while a reaction runs for a command the parent routed to it; null for a
    /// screen that is no child, a delivered signal, or a call. Scoped to that command's async flow, not stored.
    /// </summary>
    protected JsonElement? CommandProps => CommandScope.PropsFor(this);

    // The parent of a screen whose key is a child address ({parent}/{key}), or null for a screen that is no child.
    private NeuronId? ParentId
    {
        get
        {
            var slash = Id.Key.LastIndexOf('/');
            return slash > 0 && NeuronId.TryParse(Id.Key[..slash], out var parent) ? parent : null;
        }
    }

    // A child takes commands only from its parent, the one caller that applied the child's gates (its props, ICommandGate) before
    // routing: a person, an agent or another neuron sending straight to the child is refused, so no caller bypasses those gates.
    private bool NotFromParent() => ParentId is { } parent && !(Context.Caller is { Inside: true, Via: { } via } && via == parent);

    private async Task HandleWithProps(string alias, JsonElement payload, JsonElement props)
    {
        using var scope = CommandScope.Enter(this, props);
        await Handle(alias, payload).ConfigureAwait(true);
    }

    /// <summary>Stores the first view. An override calls the base first.</summary>
    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        if (_view is not null)
        {
            // A stored legacy view: the children it names are the current state's.
            _ = RenderValidated(State, out _children);
            return;
        }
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

    /// <inheritdoc />
    public Task<PublishedView?> Open() => Read(Alias);

    /// <inheritdoc />
    public virtual Task<PublishedView?> Read(string? alias = null)
        => Task.FromResult(_view is { } view && (alias is null || string.Equals(view.Alias, alias, StringComparison.Ordinal)) ? view : null);

    /// <inheritdoc />
    /// <exception cref="ActivationRefusedException">This screen is a child and the caller is not its parent (<see cref="ControlProps.NotFromParent"/>).</exception>
    public Task Dispatch(Command command)
        => NotFromParent() ? Task.FromException(new ActivationRefusedException(ControlProps.NotFromParent)) : Send(command);

    /// <inheritdoc />
    /// <exception cref="ActivationRefusedException">This screen is a child and the caller is not its parent (<see cref="ControlProps.NotFromParent"/>).</exception>
    public Task Request(string signal, JsonElement? args = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(signal);
        return NotFromParent()
            ? Task.FromException(new ActivationRefusedException(ControlProps.NotFromParent))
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
        try { await dispatch(this, signal, CancellationToken.None).ConfigureAwait(true); }
        finally { _cause = "reaction"; }
    }

    private async Task InvokeFallback(string alias, Signal signal)
    {
        _cause = alias;
        try { _ = await ReactionTable.React(this, signal, CancellationToken.None).ConfigureAwait(true); }
        finally { _cause = "reaction"; }
    }

    private static readonly string LoadedMarker = new("loaded".ToCharArray());
    private static readonly bool StateDeclaresStateProperty = ComputeStateDeclaresStateProperty();

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2090", Justification = "Screen TState types and public properties are preserved at compile time by AotPreservationGenerator.")]
    private static bool ComputeStateDeclaresStateProperty()
        => typeof(TState)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Any(static p => string.Equals(p.Name, "State", StringComparison.OrdinalIgnoreCase));

    internal override async Task<TState?> LoadState()
    {
        _cause = "reaction";
        _view = null;
        using (var doc = await Seat.Load<JsonDocument>().ConfigureAwait(true))
        {
            if (doc is { RootElement: { ValueKind: JsonValueKind.Object } root })
            {
                if (IsLegacyStoredStateEnvelope(root))
                {
                    var legacy = (StoredState<TState>?)RuntimeProtocol.Deserialize(root, typeof(StoredState<TState>));
                    _view = Normalized(legacy?.View);
                    if (legacy?.State is not null && legacy.View is not null) { _cause = LoadedMarker; }
                    return legacy?.State;
                }
                var loaded = (TState?)RuntimeProtocol.Deserialize(root, typeof(TState));
                if (loaded is not null) { _cause = LoadedMarker; }
                return loaded;
            }
        }
        if (await Seat.Load<TState>().ConfigureAwait(true) is { } direct)
        {
            _cause = LoadedMarker;
            return direct;
        }
        var stored = await Seat.Load<StoredState<TState>>().ConfigureAwait(true);
        _view = Normalized(stored?.View);
        if (stored?.State is not null && stored.View is not null) { _cause = LoadedMarker; }
        return stored?.State;
    }

    // A stored legacy view keeps drawing until the next save; a legacy emit in it reads as the command it means.
    private static PublishedView? Normalized(PublishedView? view) => view is null ? null : view with { View = LegacyViewJson.Normalize(view.View) };

    internal override Task StoreState(TState next, IReadOnlyList<Signal> signals)
    {
        var wire = RenderValidated(next, out var children);
        var shown = _view is { } current && current.View.GetRawText() == wire.GetRawText()
            ? current
            : new PublishedView(Alias, (_view?.Generation ?? 0) + 1, wire);
        IReadOnlyList<Signal> entry = ReferenceEquals(shown, _view) ? signals : [.. signals, new ViewChanged(Alias, shown.Generation)];
        return SaveAndCacheView(next, entry, shown, children);
    }

    private async Task SaveAndCacheView(TState next, IReadOnlyList<Signal> entry, object shown, Dictionary<string, ChildEntry> children)
    {
        await Seat.Save(next, entry).ConfigureAwait(true);
        _view = (PublishedView)shown;
        _children = children;
        _cause = "reaction";
    }

    private JsonElement RenderValidated(TState state, out Dictionary<string, ChildEntry> children)
    {
        children = new Dictionary<string, ChildEntry>(StringComparer.Ordinal);
        _rendering = children;
        View view;
        try { view = Render(state); }
        finally { _rendering = null; }
        var wire = PooledJson.Encode(view, typeof(View));
        if (System.Text.Encoding.UTF8.GetByteCount(wire.GetRawText()) > UnitLimits.MaxStateBytes)
        {
            throw new InvalidOperationException($"The view of '{Alias}' exceeds the {UnitLimits.MaxStateBytes}-byte cap.");
        }
        if (ViewNodes.DeclaresBy(wire))
        {
            throw new InvalidOperationException($"The view of '{Alias}' declares the host-reserved 'by' in a command's args.");
        }
        return wire;
    }

    private static bool IsLegacyStoredStateEnvelope(JsonElement json)
    {
        var count = 0;
        var hasState = false;
        var hasView = false;
        foreach (var prop in json.EnumerateObject())
        {
            if (++count > 2) { return false; }
            if (string.Equals(prop.Name, "state", StringComparison.OrdinalIgnoreCase)) { hasState = true; }
            else if (string.Equals(prop.Name, "view", StringComparison.OrdinalIgnoreCase))
            {
                if (prop.Value.ValueKind != JsonValueKind.Null && (prop.Value.ValueKind != JsonValueKind.Object
                    || !HasPropertyIgnoreCase(prop.Value, "alias")
                    || !HasPropertyIgnoreCase(prop.Value, "generation")))
                {
                    return false;
                }
                hasView = true;
            }
            else { return false; }
        }
        return count > 0 && (hasView || (hasState && !StateDeclaresStateProperty));
    }

    private static bool HasPropertyIgnoreCase(JsonElement obj, string name)
    {
        foreach (var p in obj.EnumerateObject())
        {
            if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) { return true; }
        }
        return false;
    }

    // A UI child of the current view: its address and the props its parent gave it (null for a plain child).
    private readonly record struct ChildEntry(NeuronId Id, ControlProps? Props);

    private NeuronId IdOf(Type contract, string key) => new(Id.Brain, TypeOf(contract), key);

    private static string TypeOf(Type contract)
        => PlainNeuronContracts.TypeOf(contract)
            ?? contract.GetCustomAttribute<DefaultNeuronTypeAttribute>(inherit: false)?.Type
            ?? contract.GetCustomAttribute<NeuronAliasAttribute>(inherit: false)?.Alias
            ?? contract.GetCustomAttribute<NeuronAttribute>(inherit: false)?.Type
            ?? throw new InvalidOperationException($"{contract.Name} names no neuron type.");
}

/// <summary>Internal snapshot combining user domain state and published view for persistence.</summary>
internal sealed record StoredState<TState>(TState? State, PublishedView? View) where TState : class;

// The props a parent routed with the command a screen is handling, scoped to that command's async flow and to that screen.
internal static class CommandScope
{
    private static readonly AsyncLocal<Frame?> Current = new();

    private sealed record Frame(object Screen, JsonElement Props);

    public static IDisposable Enter(object screen, JsonElement props)
    {
        var outer = Current.Value;
        Current.Value = new Frame(screen, props);
        return new Exit(outer);
    }

    public static JsonElement? PropsFor(object screen) => Current.Value is { } frame && ReferenceEquals(frame.Screen, screen) ? frame.Props : null;

    private sealed class Exit(Frame? outer) : IDisposable
    {
        public void Dispose() => Current.Value = outer;
    }
}

