using Xunit;

namespace DigitalBrain.Testing;

public abstract class ModuleOnTestOSFacts<TModule> where TModule : class
{
    protected virtual void Configure(TestOS os)
    {
    }

    protected TestOS BootModule()
    {
        var os = TestOS.Local().WithModule<TModule>();
        Configure(os);
        return os;
    }

    [Fact]
    public async Task ModuleBootsCleanlyOnTestOS()
    {
        await using var os = BootModule();
        Assert.NotNull(os.Services);
        Assert.NotNull(os.Catalog);
    }
}
