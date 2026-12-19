using System.Reflection;
using System.Text.Json;
using DigitalBrain.Hosting;
using DigitalBrain.Invocation;
using DigitalBrain.Runtime.Orleans;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.Runtime.Orleans.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace DigitalBrain.Testing;

internal sealed class SiloRuntime(IInProcessHost host, BrainId brain) : INeuronRuntime
{
    public static async Task<SiloRuntime> Start(
        BrainId brain, IReadOnlyList<Type> modules, Action<IServiceCollection> configure,
        IReadOnlyDictionary<string, string?> configuration, string? home, CancellationToken ct)
    {
        Assembly[] assemblies =
        [
            .. modules.Select(module => module.Assembly)
                .Concat(modules.Select(module => module.GetProperty("Contracts", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) as Assembly).OfType<Assembly>())
                .Append(typeof(Signal).Assembly)
                .Distinct(),
        ];
        var factory = new LocalSiloHostFactory(new BrainStorageRegistration(assemblies), services =>
        {
            configure(services);
            var customTime = services.LastOrDefault(static d => d.ServiceType == typeof(TimeProvider) && d.ServiceKey is null)?.ImplementationInstance as TimeProvider;
            if (customTime is not null && !ReferenceEquals(customTime, TimeProvider.System))
            {
                _ = services.UseVirtualGrainTime(customTime);
            }
        });
        var started = await factory.Start(new InProcessHostOptions { Home = home, Modules = modules, Configuration = configuration }, ct).ConfigureAwait(false);
        return new SiloRuntime(started, brain);
    }

    public NeuronRuntimeKind Kind => NeuronRuntimeKind.Silo;
    public BrainId Brain => brain;
    public IServiceProvider Services => host.Services;
    public DigitalBrain.Access.EdgeAuthority Edge => host.Services.GetRequiredService<DigitalBrain.Access.EdgeAuthority>();
    public T Get<T>(NeuronId id) where T : class => SiloNeurons.Get<T>(host.Services, id);
    public Task Idle() => Task.CompletedTask;

    public async Task Elapse(TimeSpan by, CancellationToken ct)
    {
        var registered = host.Services.GetKeyedService<TimeProvider>(SiloVirtualTime.VirtualNeuronClockKey)
            ?? host.Services.GetService<TimeProvider>();
        switch (registered)
        {
            case FakeTimeProvider fakeTime:
                fakeTime.Advance(by);
                await Task.Delay(TimeSpan.FromMilliseconds(5), ct).ConfigureAwait(false);
                return;
            case TestClock testClock:
                testClock.Advance(by);
                await Task.Delay(TimeSpan.FromMilliseconds(5), ct).ConfigureAwait(false);
                return;
        }

        await Task.Delay(by, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<T>> Signals<T>(NeuronId publisher, CancellationToken ct) where T : Signal
    {
        var journal = host.Services.GetRequiredService<IBrainJournalWriter>();
        await journal.Claim(publisher.Brain.Value, ct).ConfigureAwait(false);
        var page = await journal.ReadSince(publisher.Brain.Value, publisher.ToString(), 0, 1_000, ct).ConfigureAwait(false);
        var alias = BothRuntimesFixture.AliasOf(typeof(T));
        return [.. page.Signals.Where(entry => entry.Type == alias).Select(entry => JsonSerializer.Deserialize<T>(entry.Json.Span, RuntimeProtocol.Json)!)];
    }

    public async Task ApproveAsPerson(string planId, CancellationToken ct)
    {
        var inbox = SiloNeurons.Get<DigitalBrain.Confirmation.IConfirmationInbox>(host.Services,
            new NeuronId(brain, "runtime.confirmations", DigitalBrain.Confirmation.IConfirmations.ConfirmationsNeuronKey));
        var edge = host.Services.GetRequiredService<DigitalBrain.Access.EdgeAuthority>();
        using var stamp = edge.Enter(edge.Stand(edge.Person("person", "person", brain), DigitalBrain.Access.Standing.Owner));
        await inbox.Resolve(planId, approve: true).WaitAsync(ct).ConfigureAwait(false);
    }

    public Task Restart(CancellationToken ct) => host.Restart(ct);
    public Task Deactivate(NeuronId id) => RuntimeTestHooks.Deactivate(host.Services, id);

    public async Task SeedState(NeuronId id, string json, CancellationToken ct)
    {
        var journal = host.Services.GetRequiredService<IBrainJournalWriter>();
        await journal.Claim(id.Brain.Value, ct).ConfigureAwait(false);
        var types = host.Services.GetService<NeuronTypeRegistry>();
        Type? neuronClass = null;
        var hasClass = types is not null && types.TryGet(id.Type, out neuronClass);
        var grainType = hasClass ? NeuronTypeRegistry.GrainTypeOf(NeuronTypeRegistry.PolicyOf(neuronClass!)) : "neuron.host";
        var stateName = hasClass
            ? neuronClass!.GetCustomAttribute<DigitalBrain.Neurons.NeuronAttribute>(inherit: false)?.State ?? NeuronTypeRegistry.DefaultStateName
            : NeuronTypeRegistry.DefaultStateName;
        var grainId = global::Orleans.Runtime.GrainId.Create(grainType, id.ToString()).ToString();
        var bytes = System.Text.Encoding.UTF8.GetBytes(json);
        _ = await journal.Append(id.Brain.Value, new JournalStateWrite(grainId, stateName, JournalStateChange.Write, null, bytes, null), id.ToString(), [], ct).ConfigureAwait(false);
    }

    public ValueTask DisposeAsync() => host.DisposeAsync();
}
