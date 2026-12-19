namespace IntoChat.SystemLifecycle.Domain;

public sealed record KernelSupervisorHealthSnapshot(
    string Platform,
    bool IsLinuxCgroupV2,
    bool IsWindowsJobObject,
    IReadOnlyList<SupervisedServiceState> Services,
    DateTimeOffset CapturedAtUtc);

public interface IKernelSupervisor
{
    Task StartAsync(CancellationToken ct = default);
    Task StopAsync(CancellationToken ct = default);
    Task<SupervisedServiceState> RestartChildAsync(string serviceName, int lastExitCode = 0, CancellationToken ct = default);
    KernelSupervisorHealthSnapshot GetHealthSnapshot();
}

public sealed class KernelSupervisor(Pid1Supervisor pid1Supervisor, TimeProvider? timeProvider = null) : IKernelSupervisor
{
    private readonly Pid1Supervisor _pid1Supervisor = pid1Supervisor ?? throw new ArgumentNullException(nameof(pid1Supervisor));
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    public static bool IsLinuxCgroupV2Available => OperatingSystem.IsLinux() && Directory.Exists("/sys/fs/cgroup");

    public static bool IsWindowsJobObjectAvailable => OperatingSystem.IsWindows();

    public Task StartAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        _ = _pid1Supervisor.StartAll();
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        _ = _pid1Supervisor.ShutdownAllGracefully();
        return Task.CompletedTask;
    }

    public async Task<SupervisedServiceState> RestartChildAsync(string serviceName, int lastExitCode = 0, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serviceName);
        ct.ThrowIfCancellationRequested();

        var state = _pid1Supervisor.RecordCrashAndComputeBackoff(serviceName, lastExitCode);
        if (state.Status != SupervisedServiceStatus.Backoff)
        {
            return state;
        }

        if (state.CurrentBackoff > TimeSpan.Zero)
        {
            await Task.Delay(state.CurrentBackoff, _timeProvider, ct).ConfigureAwait(false);
        }

        return _pid1Supervisor.CompleteRestart(serviceName);
    }

    public KernelSupervisorHealthSnapshot GetHealthSnapshot()
    {
        var platform = OperatingSystem.IsLinux() ? "linux" : OperatingSystem.IsWindows() ? "windows" : "other";
        return new KernelSupervisorHealthSnapshot(
            platform,
            IsLinuxCgroupV2Available,
            IsWindowsJobObjectAvailable,
            _pid1Supervisor.GetAllStates(),
            _timeProvider.GetUtcNow());
    }
}
