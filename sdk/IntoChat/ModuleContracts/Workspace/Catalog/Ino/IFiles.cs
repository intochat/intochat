using IntoChat.Contracts;

namespace IntoChat.Modules.Apps;

public sealed record InoFileWrite(string Operation, string Conversation, string Name, string Folder, string? Outcome = null);

public sealed record InoFilesState(InoFileWrite[] Writes)
{
    public InoFilesState() : this([]) { }
}

[IntoChat.Signal("ino.files.write-requested")]
public sealed record InoFileWriteRequested(string Operation, string Conversation, string Name) : DigitalBrain.Signal;

[IntoChat.Signal("ino.files.write-reported")]
public sealed record InoFileWriteReported(string Operation, string Outcome) : DigitalBrain.Signal;

[NeuronAlias("files", Formerly = ["ino.files", "IntoChat.OS.Modules.Apps.IInoFiles", "IntoChat.Modules.Apps.IInoFiles"]), DefaultNeuronType("ino.files"), DefaultNeuronKey(DefaultKey)]
public interface IFiles
{
    const string DefaultKey = "ino/files";

    [IntoChat.Contracts.ReadOnlyCall]
    Task<InoToolResult> Find(string pattern);

    [IntoChat.Contracts.ReadOnlyCall]
    Task<InoToolResult> Open(string path);

    [IntoChat.Contracts.ReadOnlyCall]
    Task<InoToolResult> Summarize(string path);

    [System.ComponentModel.Description("Create a new text file in the owner's Documents folder. The owner approves it first. name is a file name only, e.g. hello.txt.")]
    Task<InoToolResult> Write(string name, string content);
}
