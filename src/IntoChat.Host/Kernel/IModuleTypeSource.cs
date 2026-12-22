using IntoChat.Kernel;
using IntoChat.Modules;

namespace IntoChat.Host.Kernel;

public interface IModuleTypeSource
{
    IEnumerable<BrainType> TypesOf(ModuleDescriptor module);
}
