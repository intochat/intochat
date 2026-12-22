using IntoChat.Aspire;
using IntoChat.Host.Kernel;
using IntoChat.Host.Modules;
using IntoChat.Kernel;

namespace IntoChat.Tests.Unit.Components.Aspire;

public sealed class AspireDiscoveryFacts
{
    [Fact]
    public void TheKernelDiscoversTheAspireModuleInItsComponentAssembly()
    {
        var aspire = Assert.Single(OperatingSystemModules.Modules, module => module.Id.ToString() == "aspire");

        Assert.Equal(typeof(AspireModule), aspire.ModuleType);
        Assert.Equal("IntoChat.Modules.Aspire", aspire.ModuleType.Assembly.GetName().Name);
        Assert.True(OperatingSystemModules.DeclaresModule(aspire.ModuleType.Assembly));
        Assert.Same(typeof(IAspire).Assembly, aspire.ContractsAssembly);
        Assert.Equal("IntoChat.Modules.Aspire.Contracts", aspire.ContractsAssembly!.GetName().Name);
        Assert.True(aspire.SupportsTopology("local"));
        Assert.False(aspire.RequiresContainer);
        Assert.Contains(OperatingSystemModules.InProcessModules, module => module.ModuleType == typeof(AspireModule));
        Assert.Contains(typeof(AspireModule).Assembly, OperatingSystemModules.ComponentAssemblies);
    }

    [Theory]
    [InlineData("aspire", typeof(IAspire))]
    public void TheComposedTypeLayerListsTheAspireContractsUnderTheModule(string alias, Type contract)
    {
        var compiled = new CompiledTypes(new ModuleInventory(OperatingSystemModules.Modules), []);

        var entry = Assert.Single(compiled.Entries, entry => entry.Alias == alias);
        Assert.Equal(contract.FullName, entry.Name);
        Assert.Equal("aspire", entry.Origin);
        Assert.Same(contract, compiled.Contract(entry.Name));
    }

    [Fact]
    public void TheComposedTypeLayerListsTheAspireSignals()
    {
        var compiled = new CompiledTypes(new ModuleInventory(OperatingSystemModules.Modules), []);

        foreach (var signal in new[] { typeof(AspireTelemetryChanged), typeof(AspireResourceChanged), typeof(AspireCommandRequested), typeof(AspireCommandExecuted), typeof(AspireCommandRefused) })
        {
            Assert.Contains(compiled.Entries, entry => entry.Name == signal.FullName);
        }
    }
}
