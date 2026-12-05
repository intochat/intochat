using System.Reflection;
using DigitalBrain.Kernel;
using DigitalBrain.UI;
using DigitalBrain.Units;

namespace DigitalBrain.Testing.Bdd;

/// <summary>Exception thrown when a BDD step assertion fails.</summary>
/// <param name="message">A description of the assertion failure.</param>
public sealed class BddAssertionException(string message) : Exception(message);

/// <summary>Tracks a live screen neuron opened during a BDD scenario along with its latest presented view.</summary>
public sealed class BddScreenSession
{
    /// <summary>Initializes a new screen session wrapper.</summary>
    /// <param name="screenId">The target screen neuron identifier.</param>
    /// <param name="screen">The typed proxy to the screen neuron.</param>
    /// <param name="initialView">The initial published view, if already rendered.</param>
    public BddScreenSession(NeuronId screenId, IScreen screen, PublishedView? initialView)
    {
        ScreenId = screenId;
        Screen = screen ?? throw new ArgumentNullException(nameof(screen));
        UpdateView(initialView);
    }

    /// <summary>The screen neuron identifier.</summary>
    public NeuronId ScreenId { get; }

    /// <summary>The typed <see cref="IScreen"/> proxy.</summary>
    public IScreen Screen { get; }

    /// <summary>The most recently read <see cref="PublishedView"/>, or <see langword="null"/> if none was published.</summary>
    public PublishedView? LatestPublishedView { get; private set; }

    /// <summary>The parsed <see cref="PresentedView"/> corresponding to <see cref="LatestPublishedView"/>.</summary>
    public PresentedView? CurrentView { get; private set; }

    /// <summary>Opens the screen and updates <see cref="CurrentView"/>.</summary>
    /// <param name="ct">Cancellation token.</param>
    public async Task<PresentedView?> OpenAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var view = await Screen.Open().ConfigureAwait(false);
        return UpdateView(view);
    }

    /// <summary>Reads the current published view of the screen and updates <see cref="CurrentView"/>.</summary>
    /// <param name="ct">Cancellation token.</param>
    public async Task<PresentedView?> RefreshAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var view = await Screen.Read().ConfigureAwait(false);
        return UpdateView(view);
    }

    /// <summary>Sends a typed signal request to the screen.</summary>
    /// <typeparam name="TSignal">The signal type.</typeparam>
    /// <param name="signal">The signal payload.</param>
    public Task RequestAsync<TSignal>(TSignal signal) where TSignal : Signal
    {
        ArgumentNullException.ThrowIfNull(signal);
        return Screen.Request(signal);
    }

    /// <summary>Dispatches a UI command through the screen.</summary>
    /// <param name="command">The command to dispatch.</param>
    public Task DispatchAsync(Command command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return Screen.Dispatch(command);
    }

    /// <summary>Asserts that the latest view renders <paramref name="expectedText"/> in at least one text element.</summary>
    /// <param name="expectedText">The expected text value.</param>
    public void ShouldDisplayText(string expectedText)
    {
        ArgumentException.ThrowIfNullOrEmpty(expectedText);
        if (CurrentView is null || !CurrentView.IsSet)
        {
            throw new BddAssertionException($"Screen '{ScreenId}' has not presented a view.");
        }

        if (!CurrentView.Texts.Any(t => t.Contains(expectedText, StringComparison.Ordinal)))
        {
            var rendered = string.Join(" | ", CurrentView.Texts);
            throw new BddAssertionException(
                $"Expected screen '{ScreenId}' to display \"{expectedText}\", but rendered texts were: [{rendered}].");
        }
    }

    private PresentedView? UpdateView(PublishedView? view)
    {
        LatestPublishedView = view;
        CurrentView = view is null ? null : PresentedView.From(view);
        return CurrentView;
    }
}

/// <summary>
/// Per-scenario container holding the active <see cref="TestOS"/> instance, default <see cref="IBrain"/>,
/// <see cref="TestClock"/>, journaled signals, active screen sessions, and deterministic teardown.
/// </summary>
public sealed class TestOsBddContext : IAsyncDisposable
{
    private readonly List<Action<TestOSOptions>> _optionConfigurators = [];
    private readonly HashSet<string> _initializedKeys = new(StringComparer.Ordinal);
    private readonly HashSet<BrainId> _trackedBrains = [];
    private readonly Dictionary<string, BddScreenSession> _screenSessions = new(StringComparer.Ordinal);
    private readonly List<IAsyncDisposable> _asyncDisposables = [];
    private readonly List<IDisposable> _disposables = [];
    private readonly Dictionary<string, object?> _items = new(StringComparer.Ordinal);
    private TestOS? _os;
    private bool _disposed;

    /// <summary>The active in-process <see cref="TestOS"/> runtime for the scenario.</summary>
    public TestOS Os => _os ??= CreateOs(extraConfigure: null);

    /// <summary>The default <see cref="IBrain"/> of <see cref="Os"/>.</summary>
    public IBrain Brain => Os.Brain;

    /// <summary>The deterministic <see cref="TestClock"/> of <see cref="Os"/>.</summary>
    public TestClock Clock => Os.Clock;

    /// <summary>All active screen sessions keyed by <see cref="NeuronId"/> string.</summary>
    public IReadOnlyDictionary<string, BddScreenSession> ScreenSessions => _screenSessions;

    /// <summary>The most recently opened <see cref="BddScreenSession"/>, if any.</summary>
    public BddScreenSession? ActiveScreen { get; private set; }

    /// <summary>Scenario-scoped key/value state bag shared across step binding classes.</summary>
    public IDictionary<string, object?> Items => _items;

    /// <summary>Snapshot of all signals journaled on the active <see cref="TestOS"/> across known brains.</summary>
    public IReadOnlyList<JournaledSignal> JournaledSignals => ReadJournaledSignalsAsync(ct: CancellationToken.None).GetAwaiter().GetResult();

    /// <summary>Registers an <see cref="TestOSOptions"/> configurator applied whenever <see cref="Os"/> is created or reset.</summary>
    /// <param name="configure">The options configurator.</param>
    public void ConfigureOptions(Action<TestOSOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        _optionConfigurators.Add(configure);
        if (_os is not null)
        {
            configure(_os.Options);
        }
    }

    /// <summary>Runs <paramref name="initialize"/> at most once per <paramref name="key"/> on the current <see cref="Os"/> instance.</summary>
    /// <param name="key">A unique initialization key.</param>
    /// <param name="initialize">The initialization callback receiving the active <see cref="TestOS"/>.</param>
    /// <returns><see langword="true"/> if <paramref name="initialize"/> ran; <see langword="false"/> if already initialized for this <see cref="Os"/>.</returns>
    public bool EnsureInitialized(string key, Action<TestOS> initialize)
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

    /// <summary>Records an additional <see cref="BrainId"/> whose journal should be inspected for signals.</summary>
    /// <param name="brain">The brain identifier to track.</param>
    public void TrackBrain(BrainId brain) => _trackedBrains.Add(brain);

    /// <summary>Registers an <see cref="IAsyncDisposable"/> resource to be disposed at scenario teardown or reset.</summary>
    /// <param name="disposable">The resource to track.</param>
    public void TrackDisposable(IAsyncDisposable disposable)
    {
        ArgumentNullException.ThrowIfNull(disposable);
        _asyncDisposables.Add(disposable);
    }

    /// <summary>Registers an <see cref="IDisposable"/> resource to be disposed at scenario teardown or reset.</summary>
    /// <param name="disposable">The resource to track.</param>
    public void TrackDisposable(IDisposable disposable)
    {
        ArgumentNullException.ThrowIfNull(disposable);
        _disposables.Add(disposable);
    }

    /// <summary>Opens and tracks a screen session for <paramref name="neuronType"/> and <paramref name="key"/>.</summary>
    /// <param name="neuronType">The screen neuron type name.</param>
    /// <param name="key">The screen instance key.</param>
    /// <param name="brain">Optional brain identifier; defaults to <see cref="IBrain.Id"/>.</param>
    /// <param name="ct">Cancellation token.</param>
    public async Task<BddScreenSession> OpenScreenAsync(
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
        var id = new NeuronId(targetBrain, neuronType, key);
        var screen = Os.Get<IScreen>(id);
        var view = await screen.Open().ConfigureAwait(false);
        var session = new BddScreenSession(id, screen, view);
        _screenSessions[id.ToString()] = session;
        ActiveScreen = session;
        return session;
    }

    /// <summary>Waits until all queued turns, signal deliveries, and timer ticks on <see cref="Os"/> finish.</summary>
    public Task IdleAsync() => Os.Idle();

    /// <summary>Reads all journaled signals for <paramref name="brain"/> (or all tracked and active brains when omitted).</summary>
    /// <param name="brain">Optional specific brain to query.</param>
    /// <param name="ct">Cancellation token.</param>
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

        var brains = new HashSet<BrainId> { os.Options.DefaultBrain };
        foreach (var tracked in _trackedBrains)
        {
            brains.Add(tracked);
        }

        foreach (var activeBrainName in await os.Brains(ct).ConfigureAwait(false))
        {
            if (!string.IsNullOrWhiteSpace(activeBrainName))
            {
                brains.Add(new BrainId(activeBrainName));
            }
        }

        foreach (var candidate in brains)
        {
            await AppendBrainSignalsAsync(os.Journal(candidate), results, ct).ConfigureAwait(false);
        }

        return results;
    }

    /// <summary>Disposes the current <see cref="TestOS"/> (if any) and starts a clean instance for the scenario.</summary>
    /// <param name="configure">Optional per-reset options callback.</param>
    /// <param name="ct">Cancellation token.</param>
    public async Task ResetAsync(Action<TestOSOptions>? configure = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        await DisposeRuntimeStateAsync().ConfigureAwait(false);
        _disposed = false;
        _os = CreateOs(configure);
    }

    /// <summary>Returns the canonical <see cref="SignalAttribute.Alias"/> or CLR type name of <paramref name="signal"/>.</summary>
    /// <param name="signal">The signal instance.</param>
    public static string SignalAliasOf(Signal signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        var type = signal.GetType();
        return type.GetCustomAttribute<SignalAttribute>(inherit: false)?.Alias ?? type.Name;
    }

    /// <summary>Returns whether <paramref name="signal"/> matches either the <see cref="SignalAttribute.Alias"/> or CLR type name <paramref name="expected"/>.</summary>
    /// <param name="signal">The signal instance.</param>
    /// <param name="expected">The expected alias or type name.</param>
    public static bool SignalMatches(Signal signal, string expected)
    {
        ArgumentNullException.ThrowIfNull(signal);
        ArgumentException.ThrowIfNullOrWhiteSpace(expected);
        var trimmed = expected.Trim();
        return string.Equals(SignalAliasOf(signal), trimmed, StringComparison.Ordinal)
            || string.Equals(signal.GetType().Name, trimmed, StringComparison.Ordinal);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await DisposeRuntimeStateAsync().ConfigureAwait(false);
    }

    private TestOS CreateOs(Action<TestOSOptions>? extraConfigure)
    {
        return TestOS.Local(options =>
        {
            foreach (var configurator in _optionConfigurators)
            {
                configurator(options);
            }

            extraConfigure?.Invoke(options);
        });
    }

    private async Task DisposeRuntimeStateAsync()
    {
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
