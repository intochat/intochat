using IntoChat.Access;
using IntoChat.UI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace IntoChat.Testing;

public enum NeuronRuntimeKind
{
    TestOS,
    Silo,
}

public interface INeuronRuntime : IAsyncDisposable
{
    NeuronRuntimeKind Kind { get; }
    BrainId Brain { get; }
    IServiceProvider Services { get; }
    TimeProvider Clock { get; }
    CallerAuthority Edge { get; }
    IBrain ForBrain(BrainId brain);
    NeuronId Id(string type, string key) => new(Brain, type, key);
    NeuronId Id<T>(string key) => IntoChat.Contracts.PlainNeuronContracts.IdOf(typeof(T), key);
    NeuronId Id<T>(BrainId brain, string key) => new(brain, IntoChat.Contracts.PlainNeuronContracts.IdOf(typeof(T), key).Type, key);
    T Get<T>(NeuronId id) where T : class;
    IDisposable As(Caller? caller);
    Task WaitUntilQuietAsync(CancellationToken ct = default);
    Task Idle() => WaitUntilQuietAsync(CancellationToken.None);
    Task Elapse(TimeSpan by, CancellationToken ct = default)
    {
        if (Clock is FakeTimeProvider clock)
        {
            clock.Advance(by);
        }
        return WaitUntilQuietAsync(ct);
    }
    Task Restart(CancellationToken ct = default) => WaitUntilQuietAsync(ct);
    Task Deactivate(NeuronId id, CancellationToken ct = default) => WaitUntilQuietAsync(ct);
    IReadOnlyList<TSignal> Signals<TSignal>(BrainId? brain = null) where TSignal : Signal => [];
    Task<IReadOnlyList<TSignal>> Signals<TSignal>(NeuronId publisher, CancellationToken ct = default) where TSignal : Signal
        => Task.FromResult<IReadOnlyList<TSignal>>([]);
    Task<IReadOnlyList<TSignal>> WaitForSignals<TSignal>(NeuronId publisher, int minCount, TimeSpan? timeout = null, CancellationToken ct = default) where TSignal : Signal
        => Task.FromResult<IReadOnlyList<TSignal>>([]);
    Task<IReadOnlyList<TSignal>> WaitForSignals<TSignal>(NeuronId publisher, Func<IReadOnlyList<TSignal>, bool> predicate, TimeSpan? timeout = null, CancellationToken ct = default) where TSignal : Signal
        => Task.FromResult<IReadOnlyList<TSignal>>([]);
    Task<IReadOnlyList<TSignal>> WaitForSignals<TSignal>(Func<IReadOnlyList<TSignal>, bool> predicate, TimeSpan? timeout = null, CancellationToken ct = default) where TSignal : Signal
        => Task.FromResult<IReadOnlyList<TSignal>>([]);
    Task ApproveAsPerson(string approvalId, CancellationToken ct = default) => Task.CompletedTask;
    Task SeedState<TState>(NeuronId id, TState state, CancellationToken ct = default) where TState : class
        => Task.CompletedTask;
}

public sealed class TestOSRuntimeAdapter : INeuronRuntime
{
    private readonly TestHost _os;

    public TestOSRuntimeAdapter(TestHost os)
    {
        ArgumentNullException.ThrowIfNull(os);
        _os = os;
    }

    public TestHost OS => _os;
    public NeuronRuntimeKind Kind => NeuronRuntimeKind.TestOS;
    public BrainId Brain => _os.Options.DefaultBrain;
    public IServiceProvider Services => _os.Services;
    public TimeProvider Clock => _os.Clock;
    public CallerAuthority Edge => _os.Edge;
    public IBrain ForBrain(BrainId brain) => _os.ForBrain(brain);
    public T Get<T>(NeuronId id) where T : class => _os.Get<T>(id);
    public IDisposable As(Caller? caller) => _os.As(caller);
    public Task WaitUntilQuietAsync(CancellationToken ct = default) => _os.WaitUntilQuietAsync(ct).AsTask();
    public ValueTask DisposeAsync() => _os.DisposeAsync();
}

public sealed class Person
{
    private readonly INeuronRuntime _runtime;

    public Person(string name, BrainId brain, INeuronRuntime runtime)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(runtime);
        Name = name;
        Account = name.ToLowerInvariant();
        Brain = brain;
        _runtime = runtime;
        Caller = TestCallers.Owner(brain);
    }

    public string Name { get; }

    public string Account { get; }

    public BrainId Brain { get; }

    public Caller Caller { get; }

    public IBrain Client => _runtime.ForBrain(Brain);

    public IServiceProvider Services => _runtime.Services;

    public IResourceGrantStore ResourceGrants => Services.GetRequiredService<IResourceGrantStore>();

    public IDisposable ActAs() => _runtime.As(Caller);

    public IDisposable EnterAsApp(string appId)
        => _runtime.Edge.Enter(_runtime.Edge.Module(appId, Brain));

    public T Get<T>() where T : class => Client.Get<T>();

    public T Get<T>(string key) where T : class => Client.Get<T>(key);

    public T Get<T>(NeuronId id) where T : class => _runtime.Get<T>(id);

    public Task<AppSession> Open<TScreen>(string key = "default", CancellationToken ct = default)
        where TScreen : class, IScreen
    {
        var session = new AppSession(Get<TScreen>(key));
        return OpenSessionAsync(session, ct);
    }

    public Task WaitUntilQuietAsync(CancellationToken ct = default) => _runtime.WaitUntilQuietAsync(ct);

    public Task DeactivateScreens(CancellationToken ct = default) => WaitUntilQuietAsync(ct);

    public Task DeactivateScreens<T>(CancellationToken ct = default) => WaitUntilQuietAsync(ct);

    public Task Elapse(TimeSpan by, CancellationToken ct = default)
    {
        if (_runtime.Clock is FakeTimeProvider clock)
        {
            clock.Advance(by);
        }
        return WaitUntilQuietAsync(ct);
    }

    private static async Task<AppSession> OpenSessionAsync(AppSession session, CancellationToken ct)
    {
        _ = await session.OpenAsync(ct);
        return session;
    }
}

public sealed class JourneyEnvironment : IAsyncDisposable
{
    private readonly Dictionary<string, Person> _people = new(StringComparer.OrdinalIgnoreCase);

    public JourneyEnvironment(INeuronRuntime runtime, FakeSet? fakes = null)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        Runtime = runtime;
        Fakes = fakes ?? new FakeSet();
    }

    public INeuronRuntime Runtime { get; }

    public FakeSet Fakes { get; }

    public TestHost? OS => (Runtime as TestOSRuntimeAdapter)?.OS;

    public Person Person(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (!_people.TryGetValue(name, out var person))
        {
            person = new Person(name, new BrainId(name.ToLowerInvariant()), Runtime);
            _people[name] = person;
        }
        return person;
    }

    public static JourneyEnvironment Local(Action<TestHost>? configure = null, Action<FakeSet>? fakes = null)
    {
        var fakeSet = new FakeSet();
        fakes?.Invoke(fakeSet);
        var os = TestHost.Local().WithFakes(fakeSet);
        configure?.Invoke(os);
        return new JourneyEnvironment(new TestOSRuntimeAdapter(os), fakeSet);
    }

    public ValueTask DisposeAsync() => Runtime.DisposeAsync();
}
