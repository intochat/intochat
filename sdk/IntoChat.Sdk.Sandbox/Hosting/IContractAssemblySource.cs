using System.Reflection;

namespace IntoChat.Sdk.Sandbox.Hosting;

public interface IContractAssemblySource
{
    IReadOnlyList<Assembly> ContractAssemblies();
}
