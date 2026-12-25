using System.Reflection;

namespace IntoChat.Host.Http.Surface;

public interface IContractAssemblySource
{
    IReadOnlyList<Assembly> ContractAssemblies();
}
