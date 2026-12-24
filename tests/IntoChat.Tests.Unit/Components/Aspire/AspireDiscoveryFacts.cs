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
        var aspire = AspireModule.Descriptor;

        Assert.Equal("aspire", aspire.RuntimeId.ToString());
        Assert.Equal(typeof(AspireModule), aspire.SoftwareType);
        Assert.Equal("IntoChat.Aspire", aspire.SoftwareType!.Assembly.GetName().Name);
        Assert.True(RuntimeModules.DeclaresModule(aspire.SoftwareType.Assembly));
        Assert.Same(typeof(IAspire).Assembly, aspire.ContractsAssembly);
        Assert.Equal("IntoChat.Software", aspire.ContractsAssembly!.GetName().Name);
        Assert.True(aspire.SupportsTopology("local"));
        Assert.False(aspire.RequiresContainer);
    }

    [Theory]
    [InlineData("aspire", typeof(IAspire))]
    public void TheComposedTypeLayerListsTheAspireContractsUnderTheModule(string alias, Type contract)
    {
        var compiled = new CompiledTypes(new ModuleInventory([.. RuntimeModules.All, AspireModule.Descriptor]), []);

        var entry = Assert.Single(compiled.Entries, entry => entry.Alias == alias);
        Assert.Equal(contract.FullName, entry.Name);
        Assert.Equal("aspire", entry.Origin);
        Assert.Same(contract, compiled.Contract(entry.Name));
    }

    [Fact]
    public void TheComposedTypeLayerListsTheAspireSignals()
    {
        var compiled = new CompiledTypes(new ModuleInventory([.. RuntimeModules.All, AspireModule.Descriptor]), []);

        foreach (var signal in new[] { typeof(AspireTelemetryChanged), typeof(AspireResourceChanged), typeof(AspireCommandRequested), typeof(AspireCommandExecuted), typeof(AspireCommandRefused) })
        {
            Assert.Contains(compiled.Entries, entry => entry.Name == signal.FullName);
        }
    }
}
