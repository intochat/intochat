using IntoChat.Software;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Tools;
using System.Reflection;
using IntoChat.Sdk.Identity.Http;

namespace IntoChat.Sdk.Sandbox.Hosting;

public interface IModuleAssemblyInventory : IContractAssemblySource
{
    IReadOnlyList<SoftwareDescriptor> Modules { get; }
    IReadOnlyList<Assembly> ModuleAssemblies();
}
