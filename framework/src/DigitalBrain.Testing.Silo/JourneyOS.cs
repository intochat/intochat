using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;

namespace DigitalBrain.Testing;

public sealed class JourneyOS : IAsyncDisposable
{
    private readonly JourneyFixture _fixture;
    private readonly FakeSet _fakes;
    private readonly ConcurrentDictionary<string, Person> _people = new(StringComparer.Ordinal);

    private JourneyOS(JourneyFixture fixture, INeuronRuntime runtime, FakeSet fakes, string environmentName)
    {
        _fixture = fixture;
        Runtime = runtime;
        _fakes = fakes;
        EnvironmentName = environmentName;
    }

    public static Task<JourneyOS> Start(
        NeuronRuntimeKind kind,
        IReadOnlyList<Type> modules,
        Action<FakeSet>? fakes = null,
        CancellationToken ct = default)
        => Start(kind, modules, JourneyEnvironment.Test("test", fakes ?? (static _ => { })), ct);

    public static async Task<JourneyOS> Start(
        NeuronRuntimeKind kind,
        IReadOnlyList<Type> modules,
        JourneyEnvironment environment,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(modules);
        ArgumentNullException.ThrowIfNull(environment);
        var fakeSet = new FakeSet();
        environment.Configure(fakeSet);

        var fixture = new JourneyFixture(modules, fakeSet);
        try
        {
            var runtime = await fixture.Start(kind, ct).ConfigureAwait(false);
            return new JourneyOS(fixture, runtime, fakeSet, environment.Name);
        }
        catch
        {
            await fixture.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    public string EnvironmentName { get; }
    public INeuronRuntime Runtime { get; }

    public TFake Fake<TFake>() where TFake : class => _fakes.Get<TFake>();

    public Person Person(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return _people.GetOrAdd(name, n => new Person(Runtime, n));
    }

    public Task Idle() => Runtime.Idle();
    public Task Elapse(TimeSpan by, CancellationToken ct = default) => Runtime.Elapse(by, ct);

    public async ValueTask DisposeAsync()
    {
        await Runtime.DisposeAsync().ConfigureAwait(false);
        await _fixture.DisposeAsync().ConfigureAwait(false);
    }

    private sealed class JourneyFixture(IReadOnlyList<Type> modules, FakeSet fakes) : BothRuntimesFixture
    {
        protected override IReadOnlyList<Type> Modules { get; } = modules;
        protected override void ConfigureTestOS(IServiceCollection services) => fakes.Apply(services);
        protected override void ConfigureSilo(IServiceCollection services) => fakes.Apply(services);
    }
}
