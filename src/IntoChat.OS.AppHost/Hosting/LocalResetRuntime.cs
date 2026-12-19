using IntoChat.OS.Host.Execution;

namespace IntoChat.OS.Aspire.Hosting;

public interface IResetFileSystem
{
    bool DirectoryExists(string path);
    bool FileExists(string path);
    IReadOnlyList<(string Name, long Bytes)> Children(string directory);
    bool IsReparsePoint(string path);
    void Delete(string path);
}

public interface IDockerCli
{
    Task<IReadOnlyList<string>> ContainerNamesAsync(CancellationToken cancellationToken);
    Task<IReadOnlyList<string>> VolumeNamesAsync(CancellationToken cancellationToken);
    Task RemoveContainerAsync(string name, CancellationToken cancellationToken);
    Task RemoveVolumeAsync(string name, CancellationToken cancellationToken);
}

public sealed record ResetTarget(string Kind, string Description, string Reference);

public sealed class RealResetFileSystem : IResetFileSystem
{
    public bool DirectoryExists(string path) => Directory.Exists(path);
    public bool FileExists(string path) => File.Exists(path);
    public IReadOnlyList<(string Name, long Bytes)> Children(string directory) =>
        [.. new DirectoryInfo(directory).EnumerateFileSystemInfos().Select(info => (info.Name, info is FileInfo file ? file.Length : 0L))];
    public bool IsReparsePoint(string path) => (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
    public void Delete(string path)
    {
        if (Directory.Exists(path)) { Directory.Delete(path, recursive: true); } else { File.Delete(path); }
    }
}

public sealed class RealDockerCli : IDockerCli
{
    public Task<IReadOnlyList<string>> ContainerNamesAsync(CancellationToken cancellationToken) => LinesAsync(["ps", "-a", "--format", "{{.Names}}"], cancellationToken);
    public Task<IReadOnlyList<string>> VolumeNamesAsync(CancellationToken cancellationToken) => LinesAsync(["volume", "ls", "--format", "{{.Name}}"], cancellationToken);
    public async Task RemoveContainerAsync(string name, CancellationToken cancellationToken) => await LinesAsync(["rm", "-f", name], cancellationToken);
    public async Task RemoveVolumeAsync(string name, CancellationToken cancellationToken) => await LinesAsync(["volume", "rm", name], cancellationToken);

    private static async Task<IReadOnlyList<string>> LinesAsync(string[] arguments, CancellationToken cancellationToken)
    {
        try
        {
            var result = await HostProcess.RunCheckedAsync(new HostProcessRequest("docker", arguments), cancellationToken);
            return result.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            throw new InvalidOperationException(
                $"Command 'docker {string.Join(' ', arguments)}' did not start; is Docker installed and on PATH?", ex);
        }
    }
}
