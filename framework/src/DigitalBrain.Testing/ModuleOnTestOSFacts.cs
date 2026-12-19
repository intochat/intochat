using System.Reflection;
using DigitalBrain.Contracts;
using DigitalBrain.Modules;
using DigitalBrain.Neurons;
using Xunit;

namespace DigitalBrain.Testing;

public abstract class ModuleOnTestOSFacts<TModule> where TModule : DigitalBrain.Modules.Module
{
    private static readonly MethodInfo GetProxy = typeof(TestOS).GetMethod(nameof(TestOS.Get))!;

    [Fact]
    public async Task EveryNeuronClassRegistersAndEveryContractBindsOnTestOS()
    {
        var assembly = typeof(TModule).Assembly;
        var neurons = assembly.GetTypes()
            .Where(type => type is { IsAbstract: false, IsClass: true } && typeof(Neuron).IsAssignableFrom(type) && type.IsDefined(typeof(NeuronAttribute), false))
            .ToArray();
        Assert.NotEmpty(neurons);

        await using var os = TestOS.Local();
        os.Register(assembly);
        var brain = new BrainId("unit");
        foreach (var neuron in neurons)
        {
            var id = new NeuronId(brain, neuron.GetCustomAttribute<NeuronAttribute>(false)!.Type, "probe");
            foreach (var contract in neuron.GetInterfaces().Where(Contract))
            {
                var proxy = GetProxy.MakeGenericMethod(contract).Invoke(os, [id]);
                Assert.IsAssignableFrom(contract, proxy);
            }
            Assert.False(os.IsActive(id));
        }
    }

    private static bool Contract(Type type)
        => type is { IsInterface: true, IsPublic: true, IsGenericTypeDefinition: false }
            && (type.IsDefined(typeof(NeuronAliasAttribute), inherit: false)
                || (type.Namespace is { } ns
                    && !ns.StartsWith("System", StringComparison.Ordinal)
                    && !ns.StartsWith("Microsoft", StringComparison.Ordinal)
                    && !ns.StartsWith("DigitalBrain.Neurons", StringComparison.Ordinal)
                    && !ns.StartsWith("DigitalBrain.Kernel", StringComparison.Ordinal)))
            && type.GetMethods().Length > 0
            && type.GetMethods().All(method => typeof(Task).IsAssignableFrom(method.ReturnType) || method.ReturnType.Name.StartsWith("IAsyncEnumerable", StringComparison.Ordinal));
}
