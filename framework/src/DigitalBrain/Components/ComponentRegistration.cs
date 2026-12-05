using DigitalBrain.Neurons;

namespace DigitalBrain.Components;

/// <summary>Base record for a strongly-typed component registration in <see cref="ComponentCatalog"/>.</summary>
public abstract record ComponentRegistration(ComponentId Id)
{
    /// <summary>The role this component plays in the operating system.</summary>
    public abstract ComponentKind Kind { get; }
}

/// <summary>Registration for a module component providing capabilities or contracts.</summary>
public sealed record ModuleRegistration(
    ComponentId Id,
    Type ClrType,
    IReadOnlyList<Type> Provides) : ComponentRegistration(Id)
{
    /// <inheritdoc />
    public override ComponentKind Kind => ComponentKind.Module;
}

/// <summary>Registration for an application or screen component, including its face, reactions, and signal handlers.</summary>
public sealed record AppRegistration(
    ComponentId Id,
    Type ClrType,
    ComponentFace? Face,
    IReadOnlyList<Type> Reacts,
    IReadOnlyDictionary<SignalAlias, SignalHandler> Handlers) : ComponentRegistration(Id)
{
    /// <inheritdoc />
    public override ComponentKind Kind => ComponentKind.App;
}

/// <summary>Registration for a synapse-driven unit component.</summary>
public sealed record UnitRegistration(
    ComponentId Id,
    IReadOnlyList<Type> Reacts) : ComponentRegistration(Id)
{
    /// <inheritdoc />
    public override ComponentKind Kind => ComponentKind.Unit;
}

/// <summary>Fluent builder for configuring an <see cref="AppRegistration"/>.</summary>
public sealed class AppRegistrationBuilder<TApp>
{
    private ComponentFace? _face;
    private readonly List<Type> _reacts = [];
    private readonly Dictionary<SignalAlias, SignalHandler> _handlers = [];

    /// <summary>Configures the user-facing screen metadata for this application.</summary>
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

    /// <summary>Declares that this application reacts to <typeparamref name="TSignal"/>.</summary>
    public AppRegistrationBuilder<TApp> ReactsTo<TSignal>()
    {
        var type = typeof(TSignal);
        if (!_reacts.Contains(type))
        {
            _reacts.Add(type);
        }

        return this;
    }

    /// <summary>Registers an asynchronous <see cref="Task"/> signal handler accepting a <see cref="CancellationToken"/>.</summary>
    public AppRegistrationBuilder<TApp> On<TSignal>(
        string alias,
        Func<TApp, TSignal, CancellationToken, Task> handle)
        where TSignal : Signal
        => AddHandler(SignalHandler.For(alias, handle));

    /// <summary>Registers an asynchronous <see cref="Task"/> signal handler without a <see cref="CancellationToken"/>.</summary>
    public AppRegistrationBuilder<TApp> On<TSignal>(
        string alias,
        Func<TApp, TSignal, Task> handle)
        where TSignal : Signal
        => AddHandler(SignalHandler.For(alias, handle));

    /// <summary>Registers an asynchronous <see cref="ValueTask"/> signal handler accepting a <see cref="CancellationToken"/>.</summary>
    public AppRegistrationBuilder<TApp> On<TSignal>(
        string alias,
        Func<TApp, TSignal, CancellationToken, ValueTask> handle)
        where TSignal : Signal
        => AddHandler(SignalHandler.For(alias, handle));

    /// <summary>Registers an asynchronous <see cref="ValueTask"/> signal handler without a <see cref="CancellationToken"/>.</summary>
    public AppRegistrationBuilder<TApp> On<TSignal>(
        string alias,
        Func<TApp, TSignal, ValueTask> handle)
        where TSignal : Signal
        => AddHandler(SignalHandler.For(alias, handle));

    /// <summary>Registers a synchronous <see cref="Action{TApp, TSignal}"/> signal handler.</summary>
    public AppRegistrationBuilder<TApp> On<TSignal>(
        string alias,
        Action<TApp, TSignal> handle)
        where TSignal : Signal
        => AddHandler(SignalHandler.For(alias, handle));

    /// <summary>Registers a synchronous <see cref="Action{TApp, TSignal, CancellationToken}"/> signal handler.</summary>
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
