using IntoChat.Tests.Support;

namespace IntoChat.Tests.E2E.Kernel;

[CollectionDefinition(Name)]
public sealed class KernelProcessCollection : ICollectionFixture<KernelProcessFixture>
{
    public const string Name = "kernel-process";
}

public sealed class KernelProcessFixture : IAsyncLifetime
{
    public KernelProcessHarness Kernel { get; private set; } = null!;

    public HttpClient Client => Kernel.Client;

    public Uri BaseAddress => Kernel.BaseAddress;

    public string Scope => Kernel.Scope;

    public async ValueTask InitializeAsync()
        => Kernel = await KernelProcessHarness.StartAsync(
            new KernelProcessOptions
            {
                ExtraConfiguration = new Dictionary<string, string?>
                {
                    ["IntoChatOS:Edge:TrustLoopbackAgents"] = "true",
                },
            },
            CancellationToken.None);

    public async ValueTask DisposeAsync()
    {
        if (Kernel is not null)
        {
            await Kernel.DisposeAsync();
        }
    }
}
