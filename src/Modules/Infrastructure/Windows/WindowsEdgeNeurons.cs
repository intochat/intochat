using DigitalBrain;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Storage.Confinement;
using DigitalBrain.Contracts;
using DigitalBrain.Errors;
using DigitalBrain.Identity.Local.Machine;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.Infrastructure.HostEdge;

namespace IntoChat.OS.Modules.Microsoft.Windows;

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
