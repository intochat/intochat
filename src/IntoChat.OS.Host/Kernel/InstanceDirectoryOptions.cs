namespace IntoChat.OS.Host.Kernel;

public sealed class InstanceDirectoryOptions
{
    public const string Key = "IntoChatOS:Kernel:InstanceDirectory";

    public int Limit { get; set; } = 4096;
}
