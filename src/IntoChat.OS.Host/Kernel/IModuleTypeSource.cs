using IntoChat.OS.Kernel;
using IntoChat.OS.Modules;

namespace IntoChat.OS.Host.Kernel;

public interface IModuleTypeSource
{
    IEnumerable<BrainType> TypesOf(ModuleDescriptor module);
}
