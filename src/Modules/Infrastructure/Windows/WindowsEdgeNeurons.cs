using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Storage.Confinement;
using DigitalBrain.Contracts;
using DigitalBrain.Errors;
using DigitalBrain.Identity.Local.Machine;
using DigitalBrain.Neurons;
using IntoChat.OS.Host.Execution;

namespace IntoChat.OS.Modules.Microsoft.Windows;

[Neuron("windows.console")]
internal sealed class ConsoleNeuron(MachineId thisMachine) : Neuron, IConsole
{
    private const int MaxOutputChars = 20_000;
    private const int MaxTimeoutSeconds = 270;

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
        var seconds = Math.Clamp(timeoutSeconds, 1, MaxTimeoutSeconds);
        HostProcessResult result;
        try
        {
            result = await HostProcess.RunAsync(new HostProcessRequest("cmd.exe")
            {
                RawArguments = "/c " + command,
                WorkingDirectory = directory,
                Timeout = TimeSpan.FromSeconds(seconds),
            }, cancellationToken).ConfigureAwait(true);
        }
        catch (TimeoutException) { throw new TimeoutException($"The command ran longer than {seconds} seconds."); }
        return new CommandResult(result.ExitCode, Clip(result.Output), Clip(result.Error));
    }

    private static string Clip(string text) => text.Length <= MaxOutputChars ? text : text[..MaxOutputChars];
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
