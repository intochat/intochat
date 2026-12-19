using System.ComponentModel;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Contracts;
using IntoChat.Sdk;

namespace IntoChat.OS.Modules.Microsoft.Windows;

[NeuronAlias("windows.console"), DefaultNeuronType("windows.console")]
public interface IConsole
{
    [Description("Run one cmd.exe command line on this Windows machine and return its exit code, standard output and standard error. workingDirectory defaults to the first allowed root.")]
    [Interleaves, CallTimeout(300_000)]
    Task<CommandResult> Run(string command, string? workingDirectory = null, int timeoutSeconds = 60, CancellationToken cancellationToken = default);
}

[GenerateSerializer, Alias("windows.command-result")]
public sealed record CommandResult(
    [property: Id(0)] int ExitCode,
    [property: Id(1)] string StandardOutput,
    [property: Id(2)] string StandardError);

[NeuronAlias("windows.files"), DefaultNeuronType("windows.files")]
public interface IFileSystem
{
    [Description("Read a text file on this Windows machine. path is absolute or relative to the first allowed root.")]
    [ReadOnlyCall, Interleaves]
    Task<string> Read(string path, CancellationToken cancellationToken = default);

    [Description("List the file and folder paths in a folder on this Windows machine.")]
    [ReadOnlyCall, Interleaves]
    Task<string[]> List(string path, CancellationToken cancellationToken = default);
}

[NeuronAlias("windows"), DefaultNeuronType("windows")]
public interface IWindows
{
    [Description("Facts about this Windows machine: id, name, Windows version, processors and memory.")]
    [ReadOnlyCall, Interleaves]
    Task<WindowsFacts> Facts();

    [Description("The folders on this machine that files and console commands may use.")]
    [ReadOnlyCall, Interleaves]
    Task<string[]> Roots();

    [Description("Allow files and console commands inside a folder on this machine.")]
    Task AllowRoot(string path);

    [Description("Stop allowing a folder on this machine.")]
    Task RevokeRoot(string path);
}

[GenerateSerializer, Alias("windows.facts")]
public sealed record WindowsFacts(
    [property: Id(0)] string MachineId,
    [property: Id(1)] string MachineName,
    [property: Id(2)] string WindowsVersion,
    [property: Id(3)] int ProcessorCount,
    [property: Id(4)] long TotalMemoryBytes);

[GenerateSerializer, Alias("windows.folder-grant")]
public sealed record WindowsFolderGrant(
    [property: Id(0)] string AppKey,
    [property: Id(1)] string Slot,
    [property: Id(2)] string HostPath,
    [property: Id(3)] FolderAccess Access,
    [property: Id(4)] bool Enabled = true);

[Shared]
[NeuronAlias(TypeName), DefaultNeuronType(TypeName), DefaultNeuronKey(DefaultKey)]
public interface IWindowsFolderGateway
{
    const string TypeName = "windows.folder";
    const string DefaultKey = "folders";

    static NeuronId Key(string brainId) => new(new BrainId(brainId), TypeName, DefaultKey);

    Task GrantSlotAsync(WindowsFolderGrant grant, CancellationToken cancellationToken = default);

    Task RevokeAppAsync(string appKey, CancellationToken cancellationToken = default);

    [ReadOnlyCall]
    Task<WindowsFolderGrant[]> ListGrantsAsync(CancellationToken cancellationToken = default);

    [ReadOnlyCall]
    Task<FolderEntry[]> ListAsync(string slot, string relativePath = "", CancellationToken cancellationToken = default);

    [ReadOnlyCall]
    Task<string> ReadTextAsync(string slot, string relativePath, CancellationToken cancellationToken = default);

    [ReadOnlyCall]
    Task<byte[]> ReadBytesAsync(string slot, string relativePath, CancellationToken cancellationToken = default);

    Task WriteTextAsync(string slot, string relativePath, string content, CancellationToken cancellationToken = default);

    Task WriteBytesAsync(string slot, string relativePath, byte[] content, CancellationToken cancellationToken = default);

    [ReadOnlyCall]
    Task<bool> ExistsAsync(string slot, string relativePath, CancellationToken cancellationToken = default);

    Task DeleteAsync(string slot, string relativePath, CancellationToken cancellationToken = default);

    Task MoveAsync(string slot, string sourceRelativePath, string destinationRelativePath, CancellationToken cancellationToken = default);
}

public static class WindowsKeys
{
    public static string Files(string connectionKey) => connectionKey + "/files";

    public static string Console(string connectionKey) => connectionKey + "/console";

    public static string Connection(string childKey) => childKey[..childKey.LastIndexOf('/')];
}
