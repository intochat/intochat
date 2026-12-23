using IntoChat.Contracts;

namespace IntoChat.Modules.Apps;

public sealed record WorkspaceFile(string Path, string Name, bool IsFolder, long? Size, DateTimeOffset? Modified);

public static class WorkspaceFilesDefaults
{
    public const string TypeName = "workspace.files";
    public const string Key = "workspace/files";
    public const long MaxReadBytes = 16 * 1024 * 1024;
    public const int MaxWriteBytes = 1024 * 1024;
    public static DigitalBrain.NeuronId Id(DigitalBrain.BrainId brain) => new(brain, TypeName, Key);
}

[NeuronAlias(WorkspaceFilesDefaults.TypeName), DefaultNeuronType(WorkspaceFilesDefaults.TypeName)]
public interface IWorkspaceFiles
{
    [Orleans.Concurrency.ReadOnly] Task<WorkspaceFile?> Find(string path);

    [Orleans.Concurrency.ReadOnly] Task<WorkspaceFile[]> List(string folder);

    [Orleans.Concurrency.ReadOnly] Task<byte[]?> Read(string path);

    Task<WorkspaceFile> Write(string path, byte[] content);
}
