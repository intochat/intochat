using System.Reflection;

namespace IntoChat.Neurons;

public interface INeuronTypeCatalog
{
    void RegisterAssemblies(IEnumerable<Assembly> assemblies);

    void RegisterNeuron(string neuronType, Type clrType);

    Type? ResolveClass(string neuronType);

    IReadOnlyDictionary<string, Type> GetNeuronClasses();

    IReadOnlyCollection<Type> GetSignalTypes();
}
