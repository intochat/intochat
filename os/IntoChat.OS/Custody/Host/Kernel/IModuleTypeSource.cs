using IntoChat.Kernel;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Sdk.Tools;
using IntoChat.Software;

namespace IntoChat.Host.Kernel;

public interface IModuleTypeSource
{
    IEnumerable<BrainType> TypesOf(SoftwareDescriptor software);
}
