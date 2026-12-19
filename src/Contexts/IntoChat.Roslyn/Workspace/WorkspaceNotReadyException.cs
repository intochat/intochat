namespace IntoChat.OS.Modules.Microsoft.Roslyn;

[GenerateSerializer]
[Alias("coding.workspace-not-ready")]
internal sealed class WorkspaceNotReadyException : InvalidOperationException
{
    public WorkspaceNotReadyException(WorkspaceStatus status)
        : base(status.Advice)
    {
    }

    public WorkspaceNotReadyException(string advice)
        : base(advice)
    {
    }
}
