using IntoChat.OS.Access;
using IntoChat.OS.Contracts;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.Infrastructure.Workspace;
using IntoChat.OS.Neurons;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Infrastructure.HostEdge;

[Neuron("os.shell")]
internal sealed class HostEdgeShellNeuron(
    HostEdgeRootResolver rootResolver,
    IToolEnvironmentProbe? environmentProbe = null,
    EdgeAuthority? edge = null,
    ILogger<HostEdgeShellNeuron>? logger = null) : Neuron, IShell
{
    [Interleaves, CallTimeout(300_000)]
    public async Task<ShellRunResult> Run(
        string command,
        string? shell = null,
        string? workingDirectory = null,
        Dictionary<string, string>? environment = null,
        int timeoutSeconds = 60,
        bool background = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(command);
        var caller = RequireSameBrain();
        var directory = await rootResolver.ResolveWorkingDirectoryAsync(
            Id.Brain.Value, caller.Conversation, workingDirectory, cancellationToken).ConfigureAwait(true);

        try
        {
            return background
                ? await StartBackgroundRunAsync(command, shell, directory, environment, timeoutSeconds, caller, cancellationToken).ConfigureAwait(true)
                : await RunForegroundAsync(command, shell, directory, environment, timeoutSeconds, cancellationToken).ConfigureAwait(true);
        }
        finally
        {
            rootResolver.ConsumeReadLeaseIfSingleUse(Id.Brain.Value, caller.Conversation, directory);
        }
    }

    [ReadOnlyCall, Interleaves]
    public Task<ShellWhichResult> Which(string command, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(command);
        var caller = RequireSameBrain();
        var found = ExecutableLocator.TryResolve(command, out var resolvedPath);
        if (found)
        {
            rootResolver.ConsumeReadLeaseIfSingleUse(Id.Brain.Value, caller.Conversation, resolvedPath);
        }

        return Task.FromResult(new ShellWhichResult(command.Trim(), found, found ? resolvedPath : null));
    }

    private async Task<ShellRunResult> RunForegroundAsync(
        string command,
        string? shell,
        string directory,
        Dictionary<string, string>? environment,
        int timeoutSeconds,
        CancellationToken cancellationToken)
    {
        var result = await HostEdgeShellRunner.RunAsync(
            command, shell, directory, environment, timeoutSeconds, cancellationToken).ConfigureAwait(true);
        if (result.ExitCode != 0 && IsCommandNotFound(result.StandardError))
        {
            environmentProbe?.InvalidateCache(Id.Brain.Value);
        }

        return result;
    }

    private async Task<ShellRunResult> StartBackgroundRunAsync(
        string command,
        string? shell,
        string directory,
        Dictionary<string, string>? environment,
        int timeoutSeconds,
        Caller caller,
        CancellationToken cancellationToken)
    {
        var resolvedShell = HostEdgeShellRunner.ResolveShellMode(shell);
        var hasOrchestrator = Context.ClassOf("ai.orchestrator") is not null;
        var workId = $"shell-{Guid.NewGuid():N}";
        IOrchestrator? runProxy = null;
        if (hasOrchestrator)
        {
            var started = await Brain.Get<IOrchestrator>().Start("os.shell", workId, command, caller.Conversation ?? "system/os-shell", ct: cancellationToken).ConfigureAwait(true);
            workId = started.Id;
            runProxy = Brain.Get<IOrchestrator>(workId);
        }

        _ = Task.Run(() => HostEdgeShellRunner.ExecuteBackgroundAsync(
            runProxy, edge, caller, workId, command, resolvedShell, directory, environment, timeoutSeconds, logger), CancellationToken.None);

        return new ShellRunResult(0, string.Empty, string.Empty, false, workId, resolvedShell, Backgrounded: true);
    }

    private static bool IsCommandNotFound(string standardError)
        => standardError.Contains("is not recognized", StringComparison.OrdinalIgnoreCase)
            || standardError.Contains("command not found", StringComparison.OrdinalIgnoreCase)
            || standardError.Contains("No such file", StringComparison.OrdinalIgnoreCase);
}
