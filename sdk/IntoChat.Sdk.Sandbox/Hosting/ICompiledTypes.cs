using IntoChat.Kernel;

namespace IntoChat.Host.Kernel;

public interface ICompiledTypes
{
    BrainType[] Addressed(Func<Type, string?> stillGrainType);
}
