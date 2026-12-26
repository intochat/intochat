using IntoChat.Host.Kernel;
using IntoChat.Sdk.Orleans.Runtime;
using IntoChat.Kernel;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Sandbox;

namespace IntoChat.Sdk.Sandbox.Hosting;

public interface ICompiledTypes
{
    BrainType[] Addressed(Func<Type, string?> stillGrainType);
}
