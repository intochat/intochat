using IntoChat.Capabilities.Connections;
using IntoChat.Capabilities.Storage.Confinement;
using IntoChat.Contracts;
using IntoChat.Errors;
using IntoChat.Host.Machine;
using IntoChat.Modules.Infrastructure.HostEdge;
using IntoChat.Neurons;

namespace IntoChat.Modules.Microsoft.Windows;

[Neuron("windows.console")]
internal sealed class ConsoleNeuron(MachineId thisMachine) : Neuron, IConsole
{
    public async Task<CommandResult> Run(string command, string? workingDirectory = null, int timeoutSeconds = 60, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(command);
        var connection = WindowsKeys.Connection(Id.FullKey());
        if (ConnectionKeys.Parse(connection).ConnectionId != thisMachine.Value)
        {
            throw new ServiceUnavailableException("This Windows machine is not this silo's machine.");
        }

        var roots = await Brain.Get<IWindows>(PlainNeuronContracts.IdOf(typeof(IWindows), connection)).Roots().ConfigureAwait(true);
        var directory = PathConfinement.Resolve(roots, string.IsNullOrWhiteSpace(workingDirectory) ? (roots.Length > 0 ? roots[0] : ".") : workingDirectory);
        var shellResult = await HostEdgeShellRunner.RunAsync(command, "cmd", directory, environment: null, timeoutSeconds, cancellationToken).ConfigureAwait(true);
        if (shellResult.TimedOut)
        {
            throw new TimeoutException(shellResult.StandardError);
        }

        return new CommandResult(shellResult.ExitCode, shellResult.StandardOutput, shellResult.StandardError);
    }
}

[Neuron("windows.files")]
internal sealed class FileSystemNeuron(MachineId thisMachine) : Neuron, IFileSystem
{
    public async Task<string> Read(string path, CancellationToken cancellationToken = default)
        => await File.ReadAllTextAsync(await ResolveAsync(path).ConfigureAwait(true), cancellationToken).ConfigureAwait(true);

    public async Task<string[]> List(string path, CancellationToken cancellationToken = default)
        => Directory.GetFileSystemEntries(await ResolveAsync(path).ConfigureAwait(true));

    private async Task<string> ResolveAsync(string path)
    {
        var connection = WindowsKeys.Connection(Id.FullKey());
        if (ConnectionKeys.Parse(connection).ConnectionId != thisMachine.Value)
        {
            throw new ServiceUnavailableException("This Windows machine is not this silo's machine.");
        }
        var roots = await Brain.Get<IWindows>(PlainNeuronContracts.IdOf(typeof(IWindows), connection)).Roots().ConfigureAwait(true);
        return PathConfinement.Resolve(roots, path);
    }
}
