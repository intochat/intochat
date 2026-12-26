using IntoChat.Host.Kernel;
using IntoChat.Sdk.Orleans.Runtime;
namespace IntoChat.Sdk.Sandbox.Hosting;

public interface IHostedAppTypes
{
    bool IsHostLoaded(string appKey);
}
