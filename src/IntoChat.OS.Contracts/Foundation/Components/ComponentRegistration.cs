using DigitalBrain.Neurons;

namespace DigitalBrain.Components;

public abstract record ComponentRegistration(ComponentId Id)
{
    public abstract ComponentKind Kind { get; }
}

public sealed record ModuleRegistration(
    ComponentId Id,
    Type ClrType,
    IReadOnlyList<Type> Provides) : ComponentRegistration(Id)
{
    public override ComponentKind Kind => ComponentKind.Module;
}

public sealed record AppRegistration(
    ComponentId Id,
    Type ClrType,
    ComponentFace? Face,
    IReadOnlyList<Type> Reacts,
    IReadOnlyDictionary<SignalAlias, SignalHandler> Handlers) : ComponentRegistration(Id)
{
    public override ComponentKind Kind => ComponentKind.App;
}

public sealed record UnitRegistration(
    ComponentId Id,
    IReadOnlyList<Type> Reacts) : ComponentRegistration(Id)
{
    public override ComponentKind Kind => ComponentKind.Unit;
}

public sealed class AppRegistrationBuilder<TApp>
{
    private ComponentFace? _face;
    private readonly List<Type> _reacts = [];
    private readonly Dictionary<SignalAlias, SignalHandler> _handlers = [];

    public AppRegistrationBuilder<TApp> WithFace(
        string title,
        string? icon = null,
        string? category = null,
        int? dock = null,
        bool maximized = false)
    {
        ArgumentNullException.ThrowIfNull(title);
        _face = new ComponentFace(title, Icon: icon, Category: category, Dock: dock, Maximized: maximized);
        return this;
    }

    public AppRegistrationBuilder<TApp> ReactsTo<TSignal>()
    {
        var type = typeof(TSignal);
        if (!_reacts.Contains(type))
        {
            _reacts.Add(type);
        }

        return this;
    }

    public AppRegistrationBuilder<TApp> On<TSignal>(
        string alias,
        Func<TApp, TSignal, CancellationToken, Task> handle)
        where TSignal : Signal
        => AddHandler(SignalHandler.For(alias, handle));

    public AppRegistrationBuilder<TApp> On<TSignal>(
        string alias,
        Func<TApp, TSignal, Task> handle)
        where TSignal : Signal
        => AddHandler(SignalHandler.For(alias, handle));

    public AppRegistrationBuilder<TApp> On<TSignal>(
        string alias,
        Func<TApp, TSignal, CancellationToken, ValueTask> handle)
        where TSignal : Signal
        => AddHandler(SignalHandler.For(alias, handle));

    public AppRegistrationBuilder<TApp> On<TSignal>(
        string alias,
        Func<TApp, TSignal, ValueTask> handle)
        where TSignal : Signal
        => AddHandler(SignalHandler.For(alias, handle));

    public AppRegistrationBuilder<TApp> On<TSignal>(
        string alias,
        Action<TApp, TSignal> handle)
        where TSignal : Signal
        => AddHandler(SignalHandler.For(alias, handle));

    public AppRegistrationBuilder<TApp> On<TSignal>(
        string alias,
        Action<TApp, TSignal, CancellationToken> handle)
        where TSignal : Signal
        => AddHandler(SignalHandler.For(alias, handle));

    private AppRegistrationBuilder<TApp> AddHandler(SignalHandler handler)
    {
        _handlers.TryAdd(handler.Alias, handler);
        return this;
    }

    internal AppRegistration Build(ComponentId id)
        => new(id, typeof(TApp), _face, [.. _reacts], new Dictionary<SignalAlias, SignalHandler>(_handlers));
}
