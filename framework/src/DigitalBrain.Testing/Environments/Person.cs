using System.Collections.Concurrent;
using System.ComponentModel;
using System.Reflection;
using System.Runtime.ExceptionServices;
using DigitalBrain.Access;
using DigitalBrain.Components;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;

namespace DigitalBrain.Testing;

public sealed class Person
{
    private readonly INeuronRuntime _runtime;
    private readonly Actor.Person _actor;
    private readonly Caller _caller;
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<NeuronId, byte>> _openedScreens = new(StringComparer.Ordinal);

    public Person(INeuronRuntime runtime, string name)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        _runtime = runtime;
        Name = name;
        Account = name;
        Brain = new BrainId(name);
        _actor = new Actor.Person(name, name);
        _caller = _runtime.Edge.Stand(_runtime.Edge.Person(name, name, Brain), Standing.Owner);
    }

    public string Name { get; }

    public BrainId Brain { get; }

    public string Account { get; }

    public IOffers Offers => Get<IOffers>(new NeuronId(Brain, "component.offers", IOffers.DefaultKey));

    public IDisposable Enter() => _runtime.Edge.Enter(_caller);

    public IDisposable EnterAsApp(string app)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(app);
        return _runtime.Edge.Enter(_runtime.Edge.App($"{Brain.Value}/apps/{app}", _actor, Brain));
    }

    public T Get<T>(NeuronId id) where T : class
    {
        var inner = _runtime.Get<T>(id);
        return !typeof(T).IsInterface ? inner : CallerBindingProxy.Create(inner, _runtime.Edge, _caller);
    }

    public Task<AppSession<TScreen>> Open<TScreen>(string? key = null, CancellationToken ct = default)
        where TScreen : class
    {
        var alias = ResolveScreenAlias(typeof(TScreen));
        var screenKey = string.IsNullOrWhiteSpace(key) ? $"session-{Guid.NewGuid():N}" : key;
        var screenId = new NeuronId(Brain, alias, screenKey);
        _openedScreens.GetOrAdd(alias, static _ => new ConcurrentDictionary<NeuronId, byte>()).TryAdd(screenId, 0);
        return AppSession.OpenAsync<TScreen>(_runtime, Brain, _caller, screenKey, ct);
    }

    public async Task DeactivateScreens<TScreen>() where TScreen : class
    {
        var alias = ResolveScreenAlias(typeof(TScreen));
        if (_openedScreens.TryGetValue(alias, out var ids))
        {
            foreach (var id in ids.Keys)
            {
                await _runtime.Deactivate(id).ConfigureAwait(false);
            }
            await _runtime.Idle().ConfigureAwait(false);
        }
    }

    public Task Deactivate(NeuronId id) => _runtime.Deactivate(id);

    public Task Elapse(TimeSpan by, CancellationToken ct = default) => _runtime.Elapse(by, ct);

    private static string ResolveScreenAlias(Type screenType)
        => PlainNeuronContracts.TypeOf(screenType)
            ?? screenType.GetCustomAttribute<NeuronAttribute>()?.Type
            ?? screenType.Name;
}

[EditorBrowsable(EditorBrowsableState.Never)]
public class CallerBindingProxy : DispatchProxy
{
    private object _inner = null!;
    private EdgeAuthority _edge = null!;
    private Caller _caller = null!;

    internal static T Create<T>(T inner, EdgeAuthority edge, Caller caller) where T : class
    {
        var proxy = Create<T, CallerBindingProxy>();
        var binding = (CallerBindingProxy)(object)proxy;
        binding._inner = inner;
        binding._edge = edge;
        binding._caller = caller;
        return proxy;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        ArgumentNullException.ThrowIfNull(targetMethod);
        if (targetMethod.DeclaringType == typeof(object))
        {
            return targetMethod.Invoke(_inner, args);
        }

        var current = _edge.Current;
        using var scope = current is not null && current.Brain == _caller.Brain
            ? null
            : _edge.Enter(_caller);
        try
        {
            return targetMethod.Invoke(_inner, args);
        }
        catch (TargetInvocationException error) when (error.InnerException is not null)
        {
            ExceptionDispatchInfo.Capture(error.InnerException).Throw();
            throw;
        }
    }
}
