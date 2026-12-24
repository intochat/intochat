using System.Collections.Concurrent;
using DigitalBrain.Engine;
using DigitalBrain.Testing;
using IntoChat.Sdk.Wire;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;

namespace IntoChat.Sdk.Testing;

public sealed class TestOSOptions
{
    public string BrainId { get; set; } = "test-os";

    public SoftwareAllowanceClaims? AllowancePolicy { get; set; }

    internal List<Action<IServiceCollection>> ServiceConfigurators { get; } = [];

    public TestOSOptions ConfigureServices(Action<IServiceCollection> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        ServiceConfigurators.Add(configure);
        return this;
    }

    public TestOSOptions UseFake<TService>(TService instance) where TService : class
    {
        ArgumentNullException.ThrowIfNull(instance);
        ServiceConfigurators.Add(services => services.Replace(ServiceDescriptor.Singleton(instance)));
        return this;
    }
}

public sealed class TestOS : IAsyncDisposable
{
    private readonly TestBrainHost _brainHost;
    private readonly ServiceProvider _services;
    private readonly CancellationTokenSource _behaviorsCts = new();
    private readonly List<Task> _behaviorTasks = [];
    private readonly Dictionary<SoftwareId, MountedSoftwareUnit> _mounted;

    private TestOS(
        TestBrainHost brainHost,
        FakeTimeProvider clock,
        ServiceProvider services,
        Dictionary<SoftwareId, MountedSoftwareUnit> mounted,
        IReadOnlyList<Func<IBrain, CancellationToken, Task>> behaviors)
    {
        _brainHost = brainHost;
        Clock = clock;
        _services = services;
        _mounted = mounted;

        for (var i = 0; i < behaviors.Count; i++)
        {
            var behavior = behaviors[i];
            _behaviorTasks.Add(Task.Run(() => behavior(Brain, _behaviorsCts.Token), _behaviorsCts.Token));
        }
    }

    public BrainId BrainId => Brain.Id;

    public Brain Brain => _brainHost.Brain;

    public FakeTimeProvider Clock { get; }

    public IServiceProvider Services => _services;

    public IReadOnlyCollection<SoftwareDescriptor> InstalledSoftware
        => [.. _mounted.Values.Select(static m => m.Descriptor)];

    public TService GetService<TService>() where TService : notnull
        => _services.GetRequiredService<TService>();

    public ISoftwareStateProvider StateProvider
        => _services.GetRequiredService<ISoftwareStateProvider>();

    public static ValueTask<TestOS> BootAsync<TSoftware>(
        Action<TestOSOptions>? configure = null,
        CancellationToken ct = default)
        where TSoftware : ISoftware
        => BootCoreAsync([SoftwareRegistration.Of<TSoftware>()], configure, ct);

    public static ValueTask<TestOS> BootAsync<TSoftware1, TSoftware2>(
        Action<TestOSOptions>? configure = null,
        CancellationToken ct = default)
        where TSoftware1 : ISoftware
        where TSoftware2 : ISoftware
        => BootCoreAsync([SoftwareRegistration.Of<TSoftware1>(), SoftwareRegistration.Of<TSoftware2>()], configure, ct);

    public static ValueTask<TestOS> BootAsync<TSoftware1, TSoftware2, TSoftware3>(
        Action<TestOSOptions>? configure = null,
        CancellationToken ct = default)
        where TSoftware1 : ISoftware
        where TSoftware2 : ISoftware
        where TSoftware3 : ISoftware
        => BootCoreAsync(
            [
                SoftwareRegistration.Of<TSoftware1>(),
                SoftwareRegistration.Of<TSoftware2>(),
                SoftwareRegistration.Of<TSoftware3>(),
            ],
            configure,
            ct);

    public static ValueTask<TestOS> BootAsync<TSoftware1, TSoftware2, TSoftware3, TSoftware4>(
        Action<TestOSOptions>? configure = null,
        CancellationToken ct = default)
        where TSoftware1 : ISoftware
        where TSoftware2 : ISoftware
        where TSoftware3 : ISoftware
        where TSoftware4 : ISoftware
        => BootCoreAsync(
            [
                SoftwareRegistration.Of<TSoftware1>(),
                SoftwareRegistration.Of<TSoftware2>(),
                SoftwareRegistration.Of<TSoftware3>(),
                SoftwareRegistration.Of<TSoftware4>(),
            ],
            configure,
            ct);

    public ValueTask<CauseId> SendAsync(Signal signal, CancellationToken ct = default)
        => Brain.SendAsync(signal, ct);

    public ValueTask<Impulse<TReply>> AskAsync<TReply>(Signal request, CancellationToken ct = default)
        where TReply : Signal
        => Brain.AskAsync<TReply>(request, ct);

    public ValueTask<IReadOnlyList<Impulse<Signal>>> PropagateAsync(Signal signal, CancellationToken ct = default)
        => _brainHost.PropagateAndRecordAsync(signal, ct);

    public void AdvanceTime(TimeSpan delta)
        => Clock.Advance(delta);

    public async ValueTask RestartSoftwareAsync<TSoftware>(CancellationToken ct = default)
        where TSoftware : ISoftware
    {
        var id = TSoftware.Descriptor.Id;
        if (!_mounted.TryGetValue(id, out var existing))
        {
            throw new KeyNotFoundException($"Software '{id}' is not mounted on this TestOS.");
        }

        for (var i = 0; i < existing.NeuronIds.Count; i++)
        {
            await Brain.UnmountAsync(existing.NeuronIds[i], ct).ConfigureAwait(false);
        }

        var remountedIds = new List<NeuronId>(existing.Registration.Neurons.Count);
        for (var i = 0; i < existing.Registration.Neurons.Count; i++)
        {
            var neuron = existing.Registration.Neurons[i](BrainId, _services);
            await Brain.MountAsync(neuron, ct).ConfigureAwait(false);
            remountedIds.Add(neuron.Id);
        }

        _mounted[id] = existing with { NeuronIds = remountedIds };
    }

    public async ValueTask DisposeAsync()
    {
        await _behaviorsCts.CancelAsync().ConfigureAwait(false);
        try
        {
            await Task.WhenAll(_behaviorTasks).WaitAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(false);
        }
        catch
        {
        }

        _behaviorsCts.Dispose();
        await _brainHost.DisposeAsync().ConfigureAwait(false);
        await _services.DisposeAsync().ConfigureAwait(false);
    }

    private static async ValueTask<TestOS> BootCoreAsync(
        IReadOnlyList<SoftwareRegistration> registrations,
        Action<TestOSOptions>? configure,
        CancellationToken ct)
    {
        var options = new TestOSOptions();
        configure?.Invoke(options);

        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 23, 12, 0, 0, TimeSpan.Zero));
        var brainHost = TestBrainHost.Create(options.BrainId);
        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(clock);
        services.AddSingleton(clock);
        services.AddSingleton<IBrain>(brainHost.Brain);
        services.TryAddSingleton<ISoftwareStateProvider, InMemorySoftwareStateProvider>();

        var mounted = new Dictionary<SoftwareId, MountedSoftwareUnit>();
        var allNeurons = new List<(SoftwareId Owner, Func<BrainId, IServiceProvider, INeuron> Factory)>();
        var allSynapses = new List<ISynapse>();
        var allBehaviors = new List<Func<IBrain, CancellationToken, Task>>();

        for (var i = 0; i < registrations.Count; i++)
        {
            var reg = registrations[i];
            if (options.AllowancePolicy is { } policy && !policy.Allows(reg.Descriptor.Id.FullName, reg.Descriptor.Version))
            {
                throw new UnauthorizedAccessException(
                    $"AllowancePolicy rejected mounting software '{reg.Descriptor.Id}@{reg.Descriptor.Version}'.");
            }

            var ctx = new SoftwareMountBuilder(brainHost.Brain, services);
            reg.MountAction(ctx);
            foreach (var factory in ctx.Neurons) { allNeurons.Add((reg.Descriptor.Id, factory)); }
            allSynapses.AddRange(ctx.Synapses);
            allBehaviors.AddRange(ctx.Behaviors);
            mounted[reg.Descriptor.Id] = new MountedSoftwareUnit(reg.Descriptor, ctx, []);
        }

        for (var i = 0; i < options.ServiceConfigurators.Count; i++)
        {
            options.ServiceConfigurators[i](services);
        }

        var provider = services.BuildServiceProvider();

        foreach (var (owner, factory) in allNeurons)
        {
            var neuron = factory(brainHost.Brain.Id, provider);
            await brainHost.Brain.MountAsync(neuron, ct).ConfigureAwait(false);
            mounted[owner].NeuronIds.Add(neuron.Id);
        }

        for (var i = 0; i < allSynapses.Count; i++)
        {
            await brainHost.Brain.ConnectAsync(allSynapses[i], ct).ConfigureAwait(false);
        }

        return new TestOS(brainHost, clock, provider, mounted, allBehaviors);
    }

    private sealed record SoftwareRegistration(
        SoftwareDescriptor Descriptor,
        Action<ISoftwareContext> MountAction)
    {
        public static SoftwareRegistration Of<TSoftware>() where TSoftware : ISoftware
            => new(TSoftware.Descriptor, TSoftware.Mount);
    }

    private sealed record MountedSoftwareUnit(
        SoftwareDescriptor Descriptor,
        SoftwareMountBuilder Registration,
        List<NeuronId> NeuronIds);

    private sealed class SoftwareMountBuilder(Brain brain, IServiceCollection services) : ISoftwareContext
    {
        public BrainId BrainId => brain.Id;
        public IBrain Brain => brain;
        public IServiceCollection Services => services;
        public List<Func<BrainId, IServiceProvider, INeuron>> Neurons { get; } = [];
        public List<ISynapse> Synapses { get; } = [];
        public List<Func<IBrain, CancellationToken, Task>> Behaviors { get; } = [];

        public ISoftwareContext Neuron(Func<BrainId, INeuron> factory)
        {
            ArgumentNullException.ThrowIfNull(factory);
            Neurons.Add((brainId, _) => factory(brainId));
            return this;
        }

        public ISoftwareContext Neuron(Func<BrainId, IServiceProvider, INeuron> factory)
        {
            ArgumentNullException.ThrowIfNull(factory);
            Neurons.Add(factory);
            return this;
        }

        public ISoftwareContext Synapse(ISynapse synapse)
        {
            ArgumentNullException.ThrowIfNull(synapse);
            Synapses.Add(synapse);
            return this;
        }

        public ISoftwareContext Behavior(Func<IBrain, CancellationToken, Task> behavior)
        {
            ArgumentNullException.ThrowIfNull(behavior);
            Behaviors.Add(behavior);
            return this;
        }

        public ISoftwareContext ProvideCapability<TCapability, [System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicConstructors)] TImplementation>()
            where TCapability : class
            where TImplementation : class, TCapability
        {
            services.Replace(ServiceDescriptor.Singleton<TCapability, TImplementation>());
            return this;
        }

        public ISoftwareContext ProvideCapability<TCapability>(TCapability instance)
            where TCapability : class
        {
            ArgumentNullException.ThrowIfNull(instance);
            services.Replace(ServiceDescriptor.Singleton(instance));
            return this;
        }
    }
}

public sealed class InMemorySoftwareStateProvider : ISoftwareStateProvider
{
    private readonly ConcurrentDictionary<(string Software, string Key), byte[]> _store = new();

    public string ProviderId => "memory/in-memory";

    public ValueTask<byte[]?> ReadAsync(SoftwareId owner, string key, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return ValueTask.FromResult(_store.TryGetValue((owner.FullName, key), out var data) ? data.ToArray() : null);
    }

    public ValueTask WriteAsync(SoftwareId owner, string key, ReadOnlyMemory<byte> payload, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        _store[(owner.FullName, key)] = payload.ToArray();
        return ValueTask.CompletedTask;
    }

    public ValueTask<bool> DeleteAsync(SoftwareId owner, string key, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return ValueTask.FromResult(_store.TryRemove((owner.FullName, key), out _));
    }

    public ValueTask<IReadOnlyList<string>> ListKeysAsync(SoftwareId owner, string? prefix = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var softwareName = owner.FullName;
        var keys = _store.Keys
            .Where(k => string.Equals(k.Software, softwareName, StringComparison.OrdinalIgnoreCase)
                && (string.IsNullOrEmpty(prefix) || k.Key.StartsWith(prefix, StringComparison.Ordinal)))
            .Select(static k => k.Key)
            .OrderBy(static k => k, StringComparer.Ordinal)
            .ToArray();
        return ValueTask.FromResult<IReadOnlyList<string>>(keys);
    }
}
