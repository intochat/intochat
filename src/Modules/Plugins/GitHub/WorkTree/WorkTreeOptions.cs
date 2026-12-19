namespace IntoChat.OS.Modules.Microsoft.GitHub.WorkTree;

public sealed class WorkTreeOptions
{
    public string? HomeDirectory { get; set; }
    public string? VolumeMountRoot { get; set; }
    public WorkTreeBackendKind Backend { get; set; } = WorkTreeBackendKind.LocalGit;
    public string? ReposConfigPath { get; set; }

    public int MaxChangedFiles
    {
        get => Policy.MaxChangedFiles;
        set => Policy = new ChangePolicy(value, Policy.AllowedExtensions, Policy.BlockedFileNames);
    }

    public ChangePolicy Policy { get; set; } = ChangePolicy.Default;
    public TimeSpan CommandTimeout { get; set; } = TimeSpan.FromSeconds(60);
    public bool VerifyFormatting { get; set; } = true;
    public string? ToolPath { get; set; }
}
