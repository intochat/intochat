using IntoChat.Kernel;
using IntoChat.Software;

namespace IntoChat.Host.Kernel;

public interface IModuleTypeSource
{
    IEnumerable<BrainType> TypesOf(SoftwareDescriptor software);
}
