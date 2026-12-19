using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace DigitalBrain.Testing;

public sealed class FakeSet
{
    private readonly List<Action<IServiceCollection>> _actions = [];
    private readonly Dictionary<Type, object> _byFakeType = [];

    public FakeSet Add<TEdge, TFake>(TFake fake)
        where TEdge : class
        where TFake : class, TEdge
    {
        ArgumentNullException.ThrowIfNull(fake);
        _actions.Add(services =>
        {
            services.RemoveAll<TEdge>();
            services.Add(ServiceDescriptor.Singleton<TEdge>(fake));
        });
        _byFakeType[typeof(TFake)] = fake;
        return this;
    }

    public FakeSet Configure(Action<IServiceCollection> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        _actions.Add(configure);
        return this;
    }

    public TFake Get<TFake>() where TFake : class
    {
        if (_byFakeType.TryGetValue(typeof(TFake), out var instance))
        {
            return (TFake)instance;
        }
        throw new InvalidOperationException($"No fake of type '{typeof(TFake).FullName ?? typeof(TFake).Name}' was added to this FakeSet.");
    }

    public void Apply(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        foreach (var action in _actions)
        {
            action(services);
        }
    }
}
