using System.Collections.Concurrent;
using System.Reflection;
using DigitalBrain.Engine;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.Runtime.Orleans.Serialization;
using DigitalBrain.Runtime.Orleans.Streams;
using IntoChat.Access;
using IntoChat.BrainHost;
using IntoChat.BrainHost.Kernel;
using IntoChat.Host.Client;
using IntoChat.Host.Orleans;
using IntoChat.Invocation;
using IntoChat.Modules;
using IntoChat.Modules.Options;
using IntoChat.Neurons;
using IntoChat.Testing.Orleans;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Orleans.Configuration;
using Xunit;

namespace IntoChat.Testing;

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
        if (Runtime.Clock is FakeTimeProvider clock)
        {
            clock.Advance(by);
        }
        return Runtime.WaitUntilQuietAsync(ct);
    }

    public TFake Fake<TFake>() where TFake : class => Fakes.Get<TFake>();

    public static async Task<JourneyOS> Start(
        NeuronRuntimeKind kind,
        IReadOnlyList<Type> modules,
        Action<FakeSet>? fakes = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (kind == NeuronRuntimeKind.Silo)
        {
            var fakeSet = new FakeSet();
            fakes?.Invoke(fakeSet);
            var silo = await SiloRuntimeAdapter.StartAsync(modules, null, fakeSet.Apply, ct).ConfigureAwait(false);
            return new JourneyOS(new JourneyEnvironment(silo, fakeSet));
        }

        var env = JourneyEnvironment.Local(
            os =>
            {
                foreach (var module in modules)
                {
                    os.RegisterModule(module);
                }
            },
            fakes);
        return new JourneyOS(env);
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

    public async Task<INeuronRuntime> Start(
        NeuronRuntimeKind kind,
        CancellationToken ct = default,
        Action<IServiceCollection>? siloServices = null,
        Action<IServiceCollection>? testServices = null)
    {
        ct.ThrowIfCancellationRequested();
        if (kind == NeuronRuntimeKind.Silo)
        {
            return await SiloRuntimeAdapter.StartAsync(Modules, ConfigureSilo, siloServices, ct).ConfigureAwait(false);
        }

        var os = TestHost.Local().WithServices(ConfigureTestOS);
        if (testServices is not null)
        {
            os.WithServices(testServices);
        }

        foreach (var module in Modules)
        {
            os.RegisterModule(module);
        }

        return new TestOSRuntimeAdapter(os);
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

internal sealed class SiloRuntimeAdapter : INeuronRuntime
{
    private IHost _host;
    private IDisposable _ports;
    private readonly Func<CancellationToken, Task<(IHost Host, IDisposable Ports)>> _boot;
    private readonly ConcurrentDictionary<BrainId, TestJournal> _journals = new();

    private SiloRuntimeAdapter(
        IHost host,
        IDisposable ports,
        ConcurrentDictionary<BrainId, TestJournal> journals,
        Func<CancellationToken, Task<(IHost Host, IDisposable Ports)>> boot)
    {
        _host = host;
        _ports = ports;
        _journals = journals;
        _boot = boot;
    }

    public NeuronRuntimeKind Kind => NeuronRuntimeKind.Silo;
    public BrainId Brain => new("local");
    public IServiceProvider Services => _host.Services;
    public TimeProvider Clock => Services.GetService<TimeProvider>() ?? TimeProvider.System;
    public CallerAuthority Edge => Services.GetRequiredService<CallerAuthority>();

    public IBrain ForBrain(BrainId brain)
        => new OrleansBrainContractAdapter(
            Services.GetRequiredService<OrleansBrainFactory>().CreateBrain(brain),
            Services.GetRequiredService<INeuronProxies>());

    public T Get<T>(NeuronId id) where T : class
        => Services.GetRequiredService<INeuronProxies>().Get<T>(id);

    public IDisposable As(Caller? caller) => caller is null ? Edge.ClearCaller() : Edge.Enter(caller);

    public Task WaitUntilQuietAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.Delay(50, ct);
    }

    public async Task Restart(CancellationToken ct = default)
    {
        try
        {
            using var stopCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            stopCts.CancelAfter(TimeSpan.FromSeconds(5));
            await _host.StopAsync(stopCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
        }
        _host.Dispose();
        _ports.Dispose();
        (_host, _ports) = await _boot(ct).ConfigureAwait(false);
    }

    public Task Deactivate(NeuronId id, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }

    public IReadOnlyList<TSignal> Signals<TSignal>(BrainId? brain = null) where TSignal : Signal
        => _journals.GetOrAdd(brain ?? Brain, static id => new TestJournal(id)).Signals<TSignal>();

    public Task<IReadOnlyList<TSignal>> Signals<TSignal>(NeuronId publisher, CancellationToken ct = default) where TSignal : Signal
        => Task.FromResult(_journals.GetOrAdd(publisher.Brain, static id => new TestJournal(id)).Signals<TSignal>(publisher));

    public Task<IReadOnlyList<TSignal>> WaitForSignals<TSignal>(NeuronId publisher, int minCount, TimeSpan? timeout = null, CancellationToken ct = default) where TSignal : Signal
        => AsyncWait.ForValueAsync(() => Signals<TSignal>(publisher, ct), list => list.Count >= minCount, timeout, beforeCheck: AdvanceClockIfFakeAsync, ct: ct);

    public Task<IReadOnlyList<TSignal>> WaitForSignals<TSignal>(NeuronId publisher, Func<IReadOnlyList<TSignal>, bool> predicate, TimeSpan? timeout = null, CancellationToken ct = default) where TSignal : Signal
        => AsyncWait.ForValueAsync(() => Signals<TSignal>(publisher, ct), predicate, timeout, beforeCheck: AdvanceClockIfFakeAsync, ct: ct);

    public Task<IReadOnlyList<TSignal>> WaitForSignals<TSignal>(Func<IReadOnlyList<TSignal>, bool> predicate, TimeSpan? timeout = null, CancellationToken ct = default) where TSignal : Signal
        => AsyncWait.ForValueAsync(() => Task.FromResult(Signals<TSignal>()), predicate, timeout, beforeCheck: AdvanceClockIfFakeAsync, ct: ct);

    private Task AdvanceClockIfFakeAsync()
    {
        if (Clock is FakeTimeProvider clock)
        {
            clock.Advance(TimeSpan.FromMilliseconds(250));
        }
        return Task.CompletedTask;
    }

    public Task ApproveAsPerson(string approvalId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(approvalId);
        ct.ThrowIfCancellationRequested();
        using var _ = As(TestCallers.Owner(Brain));
        return ForBrain(Brain).Get<IntoChat.Confirmation.IConfirmations>(IntoChat.Confirmation.IConfirmations.Of(Brain)).Answer(approvalId, approved: true);
    }

    public static async Task<SiloRuntimeAdapter> StartAsync(
        IReadOnlyList<Type> modules,
        Action<IServiceCollection>? configureFixture,
        Action<IServiceCollection>? configureTest,
        CancellationToken ct)
    {
        var journals = new ConcurrentDictionary<BrainId, TestJournal>();
        var sharedReminders = new InMemoryTestReminderTable();
        var descriptors = ResolveDescriptors(modules);
        var clusterId = "intochat-test-" + Guid.NewGuid().ToString("N")[..8];

        async Task<(IHost Host, IDisposable Ports)> BootAsync(CancellationToken token)
        {
            var ports = PortReservation.ReservePair();
            IHost? host = null;
            try
            {
                var builder = global::Microsoft.Extensions.Hosting.Host.CreateDefaultBuilder();
                builder.ConfigureLogging(logging => logging.ClearProviders());
                builder.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["IntoChatOS:Home"] = Path.Combine(Path.GetTempPath(), "ic-silo-fixture-" + Guid.NewGuid().ToString("N")),
                    ["IntoChatOS:Topology"] = "Local",
                }));
                builder.UseOrleans((ctx, silo) =>
                {
                    silo.UseLocalhostClustering(ports.SiloPort, ports.GatewayPort, serviceId: clusterId, clusterId: clusterId);
                    silo.Services.Configure<ClusterOptions>(o => { o.ClusterId = clusterId; o.ServiceId = clusterId; });
                    silo.UseInMemoryReminderService();
                    silo.Services.AddNeuronProxies();
                    foreach (var descriptor in descriptors)
                    {
                        descriptor.ConfigureServices(silo.Services, ctx.Configuration);
                    }
                    silo.AddIntoChatBrainHost(descriptors);
                    silo.Services.RemoveAll<IReminderTable>();
                    silo.Services.AddSingleton<IReminderTable>(sharedReminders);
                    silo.Services.Replace(ServiceDescriptor.Singleton<ISignalStream>(sp =>
                        new JournalingSignalStream(
                            new OrleansSignalStream(
                                sp.GetRequiredService<IGrainFactory>(),
                                sp.GetRequiredService<OrleansJsonCodec>()),
                            (brainId, impulse) => journals.GetOrAdd(brainId, static id => new TestJournal(id)).Record(impulse.Signal, impulse.Source))));
                    configureFixture?.Invoke(silo.Services);
                    configureTest?.Invoke(silo.Services);
                    silo.Services.Replace(ServiceDescriptor.KeyedSingleton<TimeProvider>(
                        global::Orleans.Reminders.ReminderTimeProviderNames.Reminders,
                        static (sp, _) => sp.GetService<TimeProvider>() ?? TimeProvider.System));
                });

                host = builder.Build();
                await host.StartAsync(token).ConfigureAwait(false);
                return (host, ports);
            }
            catch
            {
                if (host is not null)
                {
                    try { await host.StopAsync(CancellationToken.None).ConfigureAwait(false); } catch (Exception ex) when (ex is OperationCanceledException or TimeoutException or InvalidOperationException or ObjectDisposedException or IOException) { _ = ex; }
                    host.Dispose();
                }
                ports.Dispose();
                throw;
            }
        }

        var (initialHost, initialPorts) = await BootAsync(ct).ConfigureAwait(false);
        return new SiloRuntimeAdapter(initialHost, initialPorts, journals, BootAsync);
    }

    private sealed class InMemoryTestReminderTable : IReminderTable
    {
        private readonly ConcurrentDictionary<(GrainId GrainId, string ReminderName), ReminderEntry> _rows = new();

        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task Init() => Task.CompletedTask;

        public Task<ReminderTableData> ReadRows(GrainId grainId)
            => Task.FromResult(new ReminderTableData(_rows.Values.Where(r => r.GrainId == grainId).ToList()));

        public Task<ReminderTableData> ReadRows(uint begin, uint end)
            => Task.FromResult(new ReminderTableData(_rows.Values.Where(r => InRange(r.GrainId.GetUniformHashCode(), begin, end)).ToList()));

        public Task<ReminderEntry?> ReadRow(GrainId grainId, string reminderName)
            => Task.FromResult(_rows.TryGetValue((grainId, reminderName), out var entry) ? entry : null);

        public Task<string?> UpsertRow(ReminderEntry entry)
        {
            var etag = Guid.NewGuid().ToString("N");
            var stored = new ReminderEntry
            {
                GrainId = entry.GrainId,
                ReminderName = entry.ReminderName,
                StartAt = entry.StartAt,
                Period = entry.Period,
                ETag = etag,
            };
            _rows[(entry.GrainId, entry.ReminderName)] = stored;
            return Task.FromResult<string?>(etag);
        }

        public Task<bool> RemoveRow(GrainId grainId, string reminderName, string eTag)
        {
            if (!_rows.TryGetValue((grainId, reminderName), out var existing) || !string.Equals(existing.ETag, eTag, StringComparison.Ordinal))
            {
                return Task.FromResult(false);
            }

            return Task.FromResult(_rows.TryRemove((grainId, reminderName), out _));
        }

        public Task TestOnlyClearTable()
        {
            _rows.Clear();
            return Task.CompletedTask;
        }

        private static bool InRange(uint hash, uint begin, uint end)
            => begin == end || (begin < end ? hash > begin && hash <= end : hash > begin || hash <= end);
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            using var stopCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await _host.StopAsync(stopCts.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is OperationCanceledException or TimeoutException or InvalidOperationException or ObjectDisposedException or IOException)
        {
            _ = ex;
        }
        _host.Dispose();
        _ports.Dispose();
    }

    private static IntoChat.Software.SoftwareDescriptor[] ResolveDescriptors(IReadOnlyList<Type> modules)
    {
        var brainHostAssembly = typeof(BrainHostModule).Assembly;
        var seen = new HashSet<ModuleId>();
        var list = new List<IntoChat.Software.SoftwareDescriptor>(modules.Count);
        foreach (var module in modules)
        {
            var hasDescriptor = module.GetProperty(nameof(IntoChat.Software.ISoftware.Descriptor), BindingFlags.Public | BindingFlags.Static) is not null;
            var descriptor = hasDescriptor
                ? IntoChat.Software.SoftwareDescriptorResolver.Resolve(module)
                : module.Assembly == brainHostAssembly
                    ? IntoChat.Software.SoftwareDescriptorResolver.Resolve(typeof(BrainHostModule))
                    : throw new InvalidOperationException($"{module.FullName} does not declare a public static SoftwareDescriptor Descriptor property.");
            if (seen.Add(descriptor.RuntimeId))
            {
                list.Add(descriptor);
            }
        }
        return [.. list];
    }
}
