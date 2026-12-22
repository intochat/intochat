using Xunit;

namespace IntoChat.Testing;

public abstract class ModuleOnTestHostFacts<TModule> where TModule : class
{
    protected virtual void Configure(TestHost os)
    {
    }

    protected TestHost BootModule()
    {
        var os = TestHost.Local().WithModule<TModule>();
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
