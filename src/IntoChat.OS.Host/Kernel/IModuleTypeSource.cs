using DigitalBrain.Kernel;
using IntoChat.OS.Host.Modules;

namespace IntoChat.OS.Host.Kernel;

public interface IModuleTypeSource
{
    IEnumerable<BrainType> TypesOf(OsModule module);
}
