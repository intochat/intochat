using IntoChat.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Modules.AI.Tests;

// Unit tier: the plain AI neurons on TestOS only, the model neurons over a gated fake inference.
public sealed class AiFixture : IAsyncDisposable
{
    private TestHost? _os;

    public GatedInference Inference { get; } = new();

    public TestHost Runtime => _os ??= CreateLocal();

    private TestHost CreateLocal()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IntoChat.Modules.AI.Models.IModelInference>(Inference);
        services.AddSingleton<IntoChat.Modules.AI.Memory.IMemoryEmbedder>(new IntoChat.Modules.AI.Memory.HybridMemoryEmbedder());
        var os = TestHost.Local(options => options.Services = services.BuildServiceProvider());
        os.Register(typeof(InoSoftware).Assembly);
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
