using System.Reflection;
using IntoChat.Kernel;
using IntoChat.UI;

namespace IntoChat.SkillVerifier.Testing.Bdd;

public sealed class BddAssertionException(string message) : Exception(message);

public sealed class TestOsBddContext : IAsyncDisposable
{
    private readonly List<Action<TestHostOptions>> _optionConfigurators = [];
    private readonly HashSet<string> _initializedKeys = new(StringComparer.Ordinal);
    private readonly HashSet<BrainId> _trackedBrains = [];
    private readonly Dictionary<string, AppSession<IScreen>> _screenSessions = new(StringComparer.Ordinal);
    private readonly List<IAsyncDisposable> _asyncDisposables = [];
    private readonly List<IDisposable> _disposables = [];
    private readonly Dictionary<string, object?> _items = new(StringComparer.Ordinal);
    private TestHost? _os;
    private bool _disposed;

    public TestHost Os => _os ??= CreateOs(extraConfigure: null);

    public IBrain Brain => Os.Brain;

    public TestClock Clock => Os.Clock;

    public IReadOnlyDictionary<string, AppSession<IScreen>> ScreenSessions => _screenSessions;

    public AppSession<IScreen>? ActiveScreen { get; private set; }

    public IDictionary<string, object?> Items => _items;

    public void ConfigureOptions(Action<TestHostOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        _optionConfigurators.Add(configure);
        if (_os is not null)
        {
            configure(_os.Options);
        }
    }

    public bool EnsureInitialized(string key, Action<TestHost> initialize)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(initialize);

        var os = Os;
        if (!_initializedKeys.Add(key))
        {
            return false;
        }

        initialize(os);
        return true;
    }

    public void TrackBrain(BrainId brain) => _trackedBrains.Add(brain);

    public void TrackDisposable(IAsyncDisposable disposable)
    {
        ArgumentNullException.ThrowIfNull(disposable);
        _asyncDisposables.Add(disposable);
    }

    public void TrackDisposable(IDisposable disposable)
    {
        ArgumentNullException.ThrowIfNull(disposable);
        _disposables.Add(disposable);
    }

    public async Task<AppSession<IScreen>> OpenScreenAsync(
        string neuronType,
        string key = "default",
        BrainId? brain = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(neuronType);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ct.ThrowIfCancellationRequested();

        var targetBrain = brain ?? Os.Options.DefaultBrain;
        _trackedBrains.Add(targetBrain);
        var session = await AppSession.OpenAsync(Os, neuronType, key, targetBrain, ct).ConfigureAwait(false);
        var sessionKey = (session.ScreenId ?? new NeuronId(targetBrain, neuronType, key)).ToString();
        _screenSessions[sessionKey] = session;
        ActiveScreen = session;
        return session;
    }

    public Task IdleAsync() => Os.Idle();

    public Task<IReadOnlyList<JournaledSignal>> GetJournaledSignalsAsync(BrainId? brain = null, CancellationToken ct = default)
        => ReadJournaledSignalsAsync(brain, ct);

    public async Task<IReadOnlyList<JournaledSignal>> ReadJournaledSignalsAsync(BrainId? brain = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var os = Os;
        var results = new List<JournaledSignal>();
        if (brain is { } specificBrain)
        {
            await AppendBrainSignalsAsync(os.Journal(specificBrain), results, ct).ConfigureAwait(false);
            return results;
        }

        foreach (var candidate in await CollectBrainIdsAsync(os, ct).ConfigureAwait(false))
        {
            await AppendBrainSignalsAsync(os.Journal(candidate), results, ct).ConfigureAwait(false);
        }
        return results;
    }

    public async Task ResetAsync(Action<TestHostOptions>? configure = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        await DisposeRuntimeStateAsync().ConfigureAwait(false);
        _disposed = false;
        _os = CreateOs(configure);
    }

    public static string SignalAliasOf(Signal signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        var type = signal.GetType();
        return type.GetCustomAttribute<SignalAttribute>(inherit: false)?.Alias ?? type.Name;
    }

    public static bool SignalMatches(Signal signal, string expected)
    {
        ArgumentNullException.ThrowIfNull(signal);
        ArgumentException.ThrowIfNullOrWhiteSpace(expected);
        var trimmed = expected.Trim();
        return string.Equals(SignalAliasOf(signal), trimmed, StringComparison.Ordinal)
            || string.Equals(signal.GetType().Name, trimmed, StringComparison.Ordinal);
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await DisposeRuntimeStateAsync().ConfigureAwait(false);
    }

    private async Task<HashSet<BrainId>> CollectBrainIdsAsync(TestHost os, CancellationToken ct)
    {
        var brains = new HashSet<BrainId>(_trackedBrains) { os.Options.DefaultBrain };
        foreach (var activeBrainName in await os.Brains(ct).ConfigureAwait(false))
        {
            if (!string.IsNullOrWhiteSpace(activeBrainName))
            {
                brains.Add(new BrainId(activeBrainName));
            }
        }
        return brains;
    }

    private TestHost CreateOs(Action<TestHostOptions>? extraConfigure) => TestHost.Local(options =>
    {
        foreach (var configurator in _optionConfigurators)
        {
            configurator(options);
        }
        extraConfigure?.Invoke(options);
    });

    private async Task DisposeRuntimeStateAsync()
    {
        foreach (var session in _screenSessions.Values)
        {
            await session.DisposeAsync().ConfigureAwait(false);
        }
        _screenSessions.Clear();
        ActiveScreen = null;
        _initializedKeys.Clear();
        _trackedBrains.Clear();
        _items.Clear();

        for (var i = _disposables.Count - 1; i >= 0; i--)
        {
            _disposables[i].Dispose();
        }
        _disposables.Clear();

        for (var i = _asyncDisposables.Count - 1; i >= 0; i--)
        {
            await _asyncDisposables[i].DisposeAsync().ConfigureAwait(false);
        }
        _asyncDisposables.Clear();

        if (_os is { } os)
        {
            _os = null;
            await os.DisposeAsync().ConfigureAwait(false);
        }
    }

    private static async Task AppendBrainSignalsAsync(TestJournal journal, List<JournaledSignal> destination, CancellationToken ct)
    {
        long since = 0;
        while (true)
        {
            var page = await journal.Read(since, SignalPage.MaxLimit, ct).ConfigureAwait(false);
            destination.AddRange(page.Signals);
            if (page.Signals.Count < SignalPage.MaxLimit || page.Signals.Count == 0 || page.Signals[^1].Sequence >= page.Last)
            {
                break;
            }

            since = page.Signals[^1].Sequence;
        }
    }
}
