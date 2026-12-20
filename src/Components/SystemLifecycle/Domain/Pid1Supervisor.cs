namespace IntoChat.SystemLifecycle.Domain;

public enum SupervisedServiceStatus
{
    Stopped,
    Starting,
    Running,
    Backoff,
    Faulted,
    Stopping,
}

public sealed record SupervisedServiceSpec(
    string Name,
    string ExecutablePath,
    IReadOnlyList<string> Arguments,
    int StartOrder,
    int MaxRestarts = 5,
    TimeSpan? InitialBackoff = null,
    TimeSpan? MaxBackoff = null);

public sealed record SupervisedServiceState(
    string Name,
    SupervisedServiceStatus Status,
    int RestartCount,
    TimeSpan CurrentBackoff,
    int? LastExitCode,
    DateTimeOffset UpdatedAtUtc);

public sealed class Pid1Supervisor
{
    private static readonly TimeSpan DefaultInitialBackoff = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan DefaultMaxBackoff = TimeSpan.FromSeconds(30);

    private readonly Dictionary<string, SupervisedServiceSpec> _specs;
    private readonly Dictionary<string, SupervisedServiceState> _states;
    private readonly Dictionary<string, IDisposable?> _handles;
    private readonly Func<DateTimeOffset> _clock;
    private readonly ISupervisedProcessSpawner? _spawner;

    public Pid1Supervisor(
        IEnumerable<SupervisedServiceSpec> specs,
        Func<DateTimeOffset>? clock = null,
        ISupervisedProcessSpawner? spawner = null)
    {
        ArgumentNullException.ThrowIfNull(specs);
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _spawner = spawner;
        _specs = new Dictionary<string, SupervisedServiceSpec>(StringComparer.Ordinal);
        _states = new Dictionary<string, SupervisedServiceState>(StringComparer.Ordinal);
        _handles = new Dictionary<string, IDisposable?>(StringComparer.Ordinal);

        var now = _clock();
        foreach (var spec in specs)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(spec.Name);
            _specs[spec.Name] = spec;
            _states[spec.Name] = new SupervisedServiceState(spec.Name, SupervisedServiceStatus.Stopped, 0, TimeSpan.Zero, null, now);
        }
    }

    public static IReadOnlyList<SupervisedServiceSpec> CreateDefaultSovereignServices() =>
    [
        new SupervisedServiceSpec("seatd", "/usr/bin/seatd", ["-u", "root"], 10),
        new SupervisedServiceSpec("iwd", "/usr/libexec/iwd", [], 20),
        new SupervisedServiceSpec("bluetoothd", "/usr/libexec/bluetooth/bluetoothd", ["--nodetach"], 30),
        new SupervisedServiceSpec("pipewire", "/usr/bin/pipewire", [], 40),
        new SupervisedServiceSpec("ui/drm", "/usr/lib/intochat/shell/intochat_drm_shell", ["--uds", "/run/intochat/neurons.sock"], 50),
    ];

    public static ISupervisedProcessSpawner CreateLinuxDaemonSpawner() => LinuxDaemonProcessSpawner.Instance;

    public IReadOnlyList<SupervisedServiceSpec> GetStartupOrder() =>
        [.. _specs.Values.OrderBy(static s => s.StartOrder).ThenBy(static s => s.Name, StringComparer.Ordinal)];

    public IReadOnlyList<SupervisedServiceSpec> GetShutdownOrder() =>
        [.. _specs.Values.OrderByDescending(static s => s.StartOrder).ThenByDescending(static s => s.Name, StringComparer.Ordinal)];

    public SupervisedServiceState GetState(string serviceName)
        => _states.TryGetValue(serviceName, out var state)
            ? state
            : throw new KeyNotFoundException($"Unknown supervised service '{serviceName}'.");

    public IReadOnlyList<SupervisedServiceState> GetAllStates() =>
        [.. GetStartupOrder().Select(s => _states[s.Name])];

    public SupervisedServiceState StartService(string serviceName)
    {
        var current = GetState(serviceName);
        if (current.Status == SupervisedServiceStatus.Faulted)
        {
            return current;
        }

        if (_spawner is not null)
        {
            _handles[serviceName] = _spawner.TrySpawn(_specs[serviceName]);
        }

        var next = current with { Status = SupervisedServiceStatus.Running, CurrentBackoff = TimeSpan.Zero, UpdatedAtUtc = _clock() };
        _states[serviceName] = next;
        return next;
    }

    public IReadOnlyList<SupervisedServiceState> StartAll() =>
        [.. GetStartupOrder().Select(s => StartService(s.Name))];

    public SupervisedServiceState RecordCrashAndComputeBackoff(string serviceName, int exitCode)
    {
        var spec = _specs[serviceName];
        var current = GetState(serviceName);
        var nextRestartCount = current.RestartCount + 1;
        var now = _clock();
        var next = nextRestartCount > spec.MaxRestarts
            ? current with { Status = SupervisedServiceStatus.Faulted, RestartCount = nextRestartCount, CurrentBackoff = TimeSpan.Zero, LastExitCode = exitCode, UpdatedAtUtc = now }
            : current with { Status = SupervisedServiceStatus.Backoff, RestartCount = nextRestartCount, CurrentBackoff = ComputeExponentialBackoff(spec, nextRestartCount), LastExitCode = exitCode, UpdatedAtUtc = now };
        _states[serviceName] = next;
        return next;
    }

    public SupervisedServiceState CompleteRestart(string serviceName)
    {
        var current = GetState(serviceName);
        if (current.Status != SupervisedServiceStatus.Backoff)
        {
            return current;
        }

        if (_spawner is not null)
        {
            _handles[serviceName] = _spawner.TrySpawn(_specs[serviceName]);
        }

        var running = current with { Status = SupervisedServiceStatus.Running, CurrentBackoff = TimeSpan.Zero, UpdatedAtUtc = _clock() };
        _states[serviceName] = running;
        return running;
    }

    public IReadOnlyList<string> ShutdownAllGracefully(Action<string>? onStop = null)
    {
        var stoppedOrder = new List<string>(_specs.Count);
        foreach (var spec in GetShutdownOrder())
        {
            _states[spec.Name] = _states[spec.Name] with { Status = SupervisedServiceStatus.Stopping, UpdatedAtUtc = _clock() };
            if (_spawner is not null && _handles.Remove(spec.Name, out var handle))
            {
                _spawner.StopProcess(spec.Name, handle);
            }

            onStop?.Invoke(spec.Name);
            _states[spec.Name] = _states[spec.Name] with { Status = SupervisedServiceStatus.Stopped, CurrentBackoff = TimeSpan.Zero, UpdatedAtUtc = _clock() };
            stoppedOrder.Add(spec.Name);
        }

        return stoppedOrder;
    }

    private static TimeSpan ComputeExponentialBackoff(SupervisedServiceSpec spec, int restartAttempt)
    {
        var initial = spec.InitialBackoff ?? DefaultInitialBackoff;
        var max = spec.MaxBackoff ?? DefaultMaxBackoff;
        var scaledMs = initial.TotalMilliseconds * (1 << Math.Min(restartAttempt - 1, 20));
        return TimeSpan.FromMilliseconds(Math.Min(scaledMs, max.TotalMilliseconds));
    }
}
