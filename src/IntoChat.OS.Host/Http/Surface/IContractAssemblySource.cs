using System.Reflection;

namespace IntoChat.OS.Host.Http.Surface;

public interface IContractAssemblySource
{
    IReadOnlyList<Assembly> ContractAssemblies();
}
