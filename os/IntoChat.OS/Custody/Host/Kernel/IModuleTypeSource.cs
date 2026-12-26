using IntoChat.Kernel;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Sandbox;
using IntoChat.Software;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Sdk.Tools;

namespace IntoChat.Host.Kernel;

public interface IModuleTypeSource
{
    IEnumerable<BrainType> TypesOf(SoftwareDescriptor software);
}
