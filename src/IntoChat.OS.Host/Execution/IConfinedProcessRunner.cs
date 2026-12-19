namespace IntoChat.OS.Host.Execution;

public enum NetworkPolicy
{
    None = 0,
    PublicInternetOnly = 1,
    LoopbackOnly = 2,
}

public enum ConfinementMode
{
    JobObject = 0,
    AppContainer = 1,
    LessPrivilegedAppContainer = 2,
    Bubblewrap = 3,
    Seatbelt = 4,
    PosixSanitizedProcess = 5,
}

public sealed record ConfinementSpec(
    string SandboxId,
    string ExecutablePath,
    IReadOnlyList<string> Arguments,
    string WorkingDirectory,
    IReadOnlyList<string> ReadOnlyPaths,
    IReadOnlyList<string> ReadWritePaths,
    IReadOnlyDictionary<string, string> CleanEnvironment,
    NetworkPolicy Network = NetworkPolicy.None,
    long MaxMemoryBytes = 1024L * 1024 * 1024,
    int MaxProcesses = 16,
    TimeSpan Timeout = default,
    bool PreferAppContainer = false,
    bool UseLessPrivilegedAppContainer = false)
{
    public TimeSpan EffectiveTimeout => Timeout <= TimeSpan.Zero ? TimeSpan.FromSeconds(30) : Timeout;
}

public sealed record ConfinedProcessResult(
    int ExitCode,
    string StandardOutput,
    string StandardError,
    bool TimedOut,
    TimeSpan Duration,
    ConfinementMode EffectiveMode);

public abstract class ConfinedProcessSession : IAsyncDisposable
{
    public abstract int ProcessId { get; }

    public abstract ConfinementMode EffectiveMode { get; }

    public abstract string TempDirectory { get; }

    public abstract StreamWriter StandardInput { get; }

    public abstract StreamReader StandardOutput { get; }

    public abstract StreamReader StandardError { get; }

    public abstract bool HasExited { get; }

    public abstract int ExitCode { get; }

    public abstract Task WaitForExitAsync(CancellationToken cancellationToken = default);

    public abstract void Kill();

    public abstract ValueTask DisposeAsync();
}

public interface IConfinedProcessRunner
{
    Task<ConfinedProcessResult> RunAsync(ConfinementSpec spec, CancellationToken cancellationToken = default);

    ConfinedProcessSession StartSession(ConfinementSpec spec);
}
