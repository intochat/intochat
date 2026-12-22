using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace IntoChat.Testing;

public static class TestServiceCollectionExtensions
{
    public static IServiceCollection AddJournalPayloads(this IServiceCollection services, params Assembly[] assemblies)
    {
        _ = assemblies;
        return services;
    }

    public static IServiceCollection UseVirtualGrainTime(this IServiceCollection services, TimeProvider? clock = null)
    {
        _ = clock;
        return services;
    }
}

public sealed class JourneyOS : IAsyncDisposable
{
    private readonly JourneyEnvironment _env;

    private JourneyOS(JourneyEnvironment env) => _env = env;

    public INeuronRuntime Runtime => _env.Runtime;

    public FakeSet Fakes => _env.Fakes;

    public TestHost? OS => _env.OS;

    public Person Person(string name) => _env.Person(name);

    public Task Idle() => Runtime.Idle();

    public Task Elapse(TimeSpan by, CancellationToken ct = default)
    {
        if (Runtime.Clock is TestClock clock)
        {
            clock.Advance(by);
        }
        return Runtime.WaitUntilQuietAsync(ct);
    }

    public TFake Fake<TFake>() where TFake : class => Fakes.Get<TFake>();

    public static Task<JourneyOS> Start(
        NeuronRuntimeKind kind,
        IReadOnlyList<Type> modules,
        Action<FakeSet>? fakes = null,
        CancellationToken ct = default)
    {
        _ = kind;
        ct.ThrowIfCancellationRequested();
        var env = JourneyEnvironment.Local(
            os =>
            {
                foreach (var module in modules)
                {
                    os.RegisterModule(module);
                }
            },
            fakes);
        return Task.FromResult(new JourneyOS(env));
    }

    public ValueTask DisposeAsync() => _env.DisposeAsync();
}

public abstract class BothRuntimesFixture : IAsyncLifetime
{
    private TestHost? _os;
    private INeuronRuntime? _runtime;

    protected abstract IReadOnlyList<Type> Modules { get; }

    protected virtual void ConfigureTestOS(IServiceCollection services)
    {
    }

    protected virtual void ConfigureSilo(IServiceCollection services)
    {
    }

    public Task<INeuronRuntime> Runtime(NeuronRuntimeKind kind)
    {
        _ = kind;
        return Task.FromResult(_runtime ?? throw new InvalidOperationException("Fixture not initialized."));
    }

    public Task<INeuronRuntime> Start(
        NeuronRuntimeKind kind,
        CancellationToken ct = default,
        Action<IServiceCollection>? siloServices = null,
        Action<IServiceCollection>? testServices = null)
    {
        _ = testServices;
        _ = siloServices;
        ct.ThrowIfCancellationRequested();
        return Runtime(kind);
    }

    public ValueTask InitializeAsync()
    {
        var os = TestHost.Local().WithServices(ConfigureTestOS);
        foreach (var module in Modules)
        {
            os.RegisterModule(module);
        }

        _os = os;
        _runtime = new TestOSRuntimeAdapter(os);
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        if (_os is not null)
        {
            await _os.DisposeAsync();
        }
    }
}
