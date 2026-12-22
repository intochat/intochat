using IntoChat.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Modules.ArtCraft.Tests;

// Unit tier: the module's plain neurons on TestOS only.
public sealed partial class ArtCraftFixture : IAsyncDisposable
{
    private TestHost? _os;

    public TestHost Runtime => _os ??= CreateLocal();

    private TestHost CreateLocal()
    {
        var services = new ServiceCollection();
        ConfigureBoth(services);
        var os = TestHost.Local(options => options.Services = services.BuildServiceProvider());
        os.Register(typeof(IntoChat.Modules.Plugins.PluginsModule).Assembly);
        return os;
    }

    public async ValueTask DisposeAsync()
    {
        if (_os is not null)
        {
            await _os.DisposeAsync();
        }
    }
}
