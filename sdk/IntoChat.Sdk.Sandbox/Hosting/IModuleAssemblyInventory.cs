using System.Reflection;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Identity.Http;
using IntoChat.Sdk.Tools;
using IntoChat.Software;

namespace IntoChat.Sdk.Sandbox.Hosting;

public interface IModuleAssemblyInventory : IContractAssemblySource
{
    IReadOnlyList<SoftwareDescriptor> Modules { get; }
    IReadOnlyList<Assembly> ModuleAssemblies();
}
