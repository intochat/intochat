using IntoChat.OS.Host.Modules;
using IntoChat.OS.Kernel;

namespace IntoChat.OS.Host.Kernel;

public interface IModuleTypeSource
{
    IEnumerable<BrainType> TypesOf(OsModule module);
}
