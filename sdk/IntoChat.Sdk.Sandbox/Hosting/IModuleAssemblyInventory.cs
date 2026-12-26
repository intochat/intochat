using System.Reflection;
using IntoChat.Host.Http.Surface;

namespace IntoChat.Software;

public interface IModuleAssemblyInventory : IContractAssemblySource
{
    IReadOnlyList<SoftwareDescriptor> Modules { get; }
    IReadOnlyList<Assembly> ModuleAssemblies();
}
