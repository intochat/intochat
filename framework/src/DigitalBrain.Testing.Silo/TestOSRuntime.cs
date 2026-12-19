using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace DigitalBrain.Testing;

internal sealed class TestOSRuntime(TestOS os, BrainId brain, ServiceProvider serviceRoot) : INeuronRuntime
{
    public static TestOSRuntime Start(BrainId brain, IReadOnlyList<Type> modules, Action<IServiceCollection> configure)
    {
        TestOS? os = null;
        var services = new ServiceCollection();
        _ = services.AddOptions();
        _ = services.AddSingleton(_ => os!.Edge);
        _ = services.AddSingleton(_ => os!.Callers);
        _ = services.AddSingleton(_ => os!.Proxies);
        configure(services);
        if (services.LastOrDefault(static d => d.ServiceType == typeof(TimeProvider) && d.ServiceKey is null)?.ImplementationInstance is { } existingTime
            && ReferenceEquals(existingTime, TimeProvider.System))
        {
            _ = services.RemoveAll<TimeProvider>();
        }
        services.TryAddSingleton<TimeProvider>(_ => os!.Clock);
        var serviceRoot = services.BuildServiceProvider();
        os = TestOS.Local(options => options.Services = serviceRoot);
        _ = os.Register(typeof(Signal).Assembly);
        foreach (var group in modules.GroupBy(static module => module.Assembly)) { _ = os.Register(group.Key, group); }
        return new TestOSRuntime(os, brain, serviceRoot);
    }

    public NeuronRuntimeKind Kind => NeuronRuntimeKind.TestOS;
    public BrainId Brain => brain;
    public IServiceProvider Services => os.Services;
    public DigitalBrain.Access.EdgeAuthority Edge => os.Edge;
    public T Get<T>(NeuronId id) where T : class => os.Get<T>(id);
    public Task Idle() => os.Idle();

    public async Task Elapse(TimeSpan by, CancellationToken ct)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(by, TimeSpan.Zero);
        var end = os.Clock.GetUtcNow() + by;
        while (os.Clock.Step(end))
        {
            ct.ThrowIfCancellationRequested();
            await os.Idle().ConfigureAwait(false);
        }
        await os.Idle().ConfigureAwait(false);
    }

    public Task<IReadOnlyList<T>> Signals<T>(NeuronId publisher, CancellationToken ct) where T : Signal
        => Task.FromResult<IReadOnlyList<T>>([.. os.Journal(publisher.Brain).Signals(publisher).Select(entry => entry.Signal).OfType<T>()]);

    public Task ApproveAsPerson(string planId, CancellationToken ct) => os.Confirmations.Approve(planId);
    public Task Restart(CancellationToken ct) => os.Restart();
    public Task Deactivate(NeuronId id) => os.Deactivate(id);

    public Task SeedState(NeuronId id, string json, CancellationToken ct)
    {
        using var doc = JsonDocument.Parse(json);
        os.Journal(id.Brain).Seed(id, doc.RootElement.Clone());
        return Task.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        await os.DisposeAsync().ConfigureAwait(false);
        await serviceRoot.DisposeAsync().ConfigureAwait(false);
    }
}
