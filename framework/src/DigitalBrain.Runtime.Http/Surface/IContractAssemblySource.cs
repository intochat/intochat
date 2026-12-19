using System.Reflection;

namespace DigitalBrain.Runtime.Http.Surface;

public interface IContractAssemblySource
{
    IReadOnlyList<Assembly> ContractAssemblies();
}
