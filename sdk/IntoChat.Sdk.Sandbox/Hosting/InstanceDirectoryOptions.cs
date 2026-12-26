using IntoChat.Host.Kernel;
using IntoChat.Sdk.Orleans.Runtime;
namespace IntoChat.Sdk.Sandbox.Hosting;

public sealed class InstanceDirectoryOptions
{
    public const string Key = "IntoChatOS:Kernel:InstanceDirectory";

    public int Limit { get; set; } = 4096;
}
