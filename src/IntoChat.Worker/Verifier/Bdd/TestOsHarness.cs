using DigitalBrain.Testing;
using IntoChat.Access;
using IntoChat.Kernel;
using IntoChat.Neurons;
using IntoChat.UI;

namespace IntoChat.SkillVerifier.Testing;

public sealed class TestClock : TimeProvider
{
    private DateTimeOffset _utcNow = DateTimeOffset.UtcNow;
    public override DateTimeOffset GetUtcNow() => _utcNow;
    public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);
    public void SetUtcNow(DateTimeOffset utcNow) => _utcNow = utcNow;
}

public sealed class TestHostOptions
{
    public BrainId DefaultBrain { get; set; } = new("owner");
    public IServiceProvider? Services { get; set; }
    public TestClock Clock { get; set; } = new();
    public List<Type> NeuronTypes { get; } = [];
    public List<Type> SignalTypes { get; } = [];

    public TestHostOptions RegisterNeuron<TNeuron>() where TNeuron : INeuron
    {
        NeuronTypes.Add(typeof(TNeuron));
        return this;
    }

    public TestHostOptions RegisterNeuron(Type neuronType)
    {
        ArgumentNullException.ThrowIfNull(neuronType);
        NeuronTypes.Add(neuronType);
        return this;
    }

    public TestHostOptions RegisterSignal<TSignal>() where TSignal : Signal
    {
        SignalTypes.Add(typeof(TSignal));
        return this;
    }
}

public sealed class TestJournal
{
    private readonly List<JournaledSignal> _signals = [];
    public void Record(JournaledSignal signal) => _signals.Add(signal);

    public Task<SignalPage> Read(long since = 0, int limit = SignalPage.MaxLimit, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var items = _signals.Where(s => s.Sequence > since).Take(limit).ToList();
        var last = _signals.Count > 0 ? _signals[^1].Sequence : 0L;
        return Task.FromResult(new SignalPage(since, last, items));
    }
}

public sealed class TestHost : IAsyncDisposable
{
    private readonly TestBrainHost _host;
    private readonly Dictionary<BrainId, TestJournal> _journals = [];
    private readonly HashSet<string> _brains = new(StringComparer.Ordinal);

    private TestHost(TestHostOptions options)
    {
        Options = options;
        _host = TestBrainHost.Create(options.DefaultBrain.Value);
        _brains.Add(options.DefaultBrain.Value);
        Edge = CallerAuthority.CreateInternal(new HarnessCallerCarrier());
        Services = options.Services ?? new EmptyServiceProvider();
        Proxies = new NoopNeuronProxies();
    }

    public TestHostOptions Options { get; }
    public IBrain Brain => _host.Brain;
    public TestClock Clock => Options.Clock;
    public CallerAuthority Edge { get; }
    public IServiceProvider Services { get; }
    public INeuronProxies Proxies { get; }

    public static TestHost Local(Action<TestHostOptions>? configure = null)
    {
        var options = new TestHostOptions();
        configure?.Invoke(options);
        return new TestHost(options);
    }

    public TestHost Register<TNeuron>(string? neuronType = null) where TNeuron : class
    {
        _ = neuronType;
        Options.NeuronTypes.Add(typeof(TNeuron));
        return this;
    }

    public TestHost Register(System.Reflection.Assembly assembly, Type[]? moduleTypes = null)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        if (moduleTypes is not null) { Options.NeuronTypes.AddRange(moduleTypes); }
        return this;
    }

    public TestHost Register(Type neuronType)
    {
        ArgumentNullException.ThrowIfNull(neuronType);
        Options.NeuronTypes.Add(neuronType);
        return this;
    }

    public Task Idle() => Task.CompletedTask;

    public Task<IReadOnlyList<string>> Brains(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult<IReadOnlyList<string>>([.. _brains]);
    }

    public TestJournal Journal(BrainId brain)
    {
        _brains.Add(brain.Value);
        if (!_journals.TryGetValue(brain, out var journal))
        {
            journal = new TestJournal();
            _journals[brain] = journal;
        }
        return journal;
    }

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    private sealed class EmptyServiceProvider : IServiceProvider
    {
        public object? GetService(Type serviceType) => null;
    }

    private sealed class HarnessCallerCarrier : ICallerCarrier
    {
        private readonly AsyncLocal<Caller?> _current = new();
        private readonly AsyncLocal<bool> _kernel = new();
        public Caller? Current => _current.Value;
        public bool IsKernelActive => _kernel.Value;
        public IDisposable Enter(Caller? caller)
        {
            var prev = _current.Value;
            _current.Value = caller;
            return new Scope(() => _current.Value = prev);
        }

        public IDisposable EnterKernelScope(bool clearCaller)
        {
            var prevK = _kernel.Value;
            var prevC = _current.Value;
            _kernel.Value = true;
            if (clearCaller) { _current.Value = null; }
            return new Scope(() => { _kernel.Value = prevK; if (clearCaller) { _current.Value = prevC; } });
        }

        private sealed class Scope(Action restore) : IDisposable { public void Dispose() => restore(); }
    }

    private sealed class NoopNeuronProxies : INeuronProxies
    {
        public T Get<T>(NeuronId id) where T : class
            => throw new NotSupportedException($"Neuron proxy resolution for '{typeof(T).Name}' ({id}) is not configured in TestOS.");
    }
}

public static class TestBrainExtensions
{
    public static T Get<T>(this IBrain brain) where T : class
        => throw new NotSupportedException($"Direct neuron proxy '{typeof(T).Name}' is not registered on {brain.Id}.");

    public static T Get<T>(this IBrain brain, string key) where T : class
        => throw new NotSupportedException($"Direct neuron proxy '{typeof(T).Name}' ('{key}') is not registered on {brain.Id}.");

    public static T Get<T>(this IBrain brain, NeuronId id) where T : class
        => throw new NotSupportedException($"Direct neuron proxy '{typeof(T).Name}' ({id}) is not registered on {brain.Id}.");
}

public static class AsyncWait
{
    public static async Task EventuallyAsync(
        Func<Task<bool>> condition,
        TimeSpan? timeout = null,
        Func<Task>? beforeCheck = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(condition);
        var deadline = DateTimeOffset.UtcNow + (timeout ?? TimeSpan.FromSeconds(3));
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            if (beforeCheck is not null) { await beforeCheck().ConfigureAwait(false); }
            if (await condition().ConfigureAwait(false)) { return; }
            if (DateTimeOffset.UtcNow >= deadline) { throw new TimeoutException("Condition was not satisfied before timeout."); }
            await Task.Delay(25, ct).ConfigureAwait(false);
        }
    }
}

public static class AppSession
{
    public static Task<AppSession<IScreen>> OpenAsync(
        TestHost os,
        string neuronType,
        string key = "default",
        BrainId? brain = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(os);
        ct.ThrowIfCancellationRequested();
        var targetBrain = brain ?? os.Options.DefaultBrain;
        return Task.FromResult(new AppSession<IScreen>(new NeuronId(targetBrain, neuronType, key)));
    }
}

public sealed class AppSession<TScreen>(NeuronId screenId) : IAsyncDisposable
    where TScreen : class
{
    public NeuronId? ScreenId { get; } = screenId;
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
