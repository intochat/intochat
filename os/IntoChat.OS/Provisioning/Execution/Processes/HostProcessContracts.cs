using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.Host.Execution;

public sealed partial record HostProcessRequest(string FileName, IReadOnlyList<string>? Arguments = null)
{
    public string? RawArguments { get; init; }

    public string? WorkingDirectory { get; init; }

    public IReadOnlyDictionary<string, string>? BaseEnvironment { get; init; }

    public IReadOnlyDictionary<string, string>? Environment { get; init; }

    public IReadOnlyList<string> RemoveVariables { get; init; } = [];

    public IReadOnlyList<string> Forward { get; init; } = [];

    public TimeSpan? Timeout { get; init; }

    public bool InheritConsole { get; init; }

    public Encoding? OutputEncoding { get; init; }

    public Action<string>? OnOutputLine { get; init; }

    public Action<string>? OnErrorLine { get; init; }

    public bool KeepOutput { get; init; } = true;

    public bool KillWithParent { get; init; }

    public Action<int, DateTime>? OnStarted { get; init; }

    public bool CreateNoWindow { get; init; } = true;

    public string? StandardInput { get; init; }
}

public sealed partial record HostProcessResult(int ExitCode, string Output, string Error)
{
    public string Detail => string.IsNullOrWhiteSpace(Error) ? Output.Trim() : Error.Trim();
}

public interface IProcessRunner
{
    Task<HostProcessResult> RunAsync(
        string file,
        string[] args,
        string workingDirectory,
        IReadOnlyDictionary<string, string>? environment,
        CancellationToken ct);

    int Detach(string file, string[] args, string workingDirectory);
}

public sealed partial class SystemProcessRunner(ILogger<SystemProcessRunner>? logger = null) : IProcessRunner
{
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<SystemProcessRunner>.Instance;

    public Task<HostProcessResult> RunAsync(
        string file,
        string[] args,
        string workingDirectory,
        IReadOnlyDictionary<string, string>? environment,
        CancellationToken ct)
        => HostProcess.RunAsync(
            new HostProcessRequest(file, args) { WorkingDirectory = workingDirectory, Environment = environment },
            ct,
            _logger);

    public int Detach(string file, string[] args, string workingDirectory)
        => HostProcess.Detach(new HostProcessRequest(file, args) { WorkingDirectory = workingDirectory });
}
