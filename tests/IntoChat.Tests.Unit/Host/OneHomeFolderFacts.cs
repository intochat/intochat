using IntoChat.Host.Configuration;
using IntoChat.Identity.Accounts;
using IntoChat.Kernel.Platform;
using IntoChat.Runtime.Hosting;
using IntoChat.Sdk.Cloud.Boot;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Sdk.Storage.Cas;
using IntoChat.Sdk.Storage.Mesh;
using IntoChat.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace IntoChat.Tests.Unit.Host;

public sealed class OneHomeFolderFacts : IDisposable
{
    private readonly string _root = TestSovereignHome.Temporary().RootPath;

    public void Dispose()
    {
        if (Directory.Exists(_root)) { Directory.Delete(_root, recursive: true); }
    }

    [Fact]
    public async Task TheRuntimeRegistersTheHomeAndItsStoresWriteUnderIt()
    {
        var ct = TestContext.Current.CancellationToken;
        using var host = Runtime(_root).Build();

        Assert.Equal(_root, host.Services.GetRequiredService<SovereignHome>().RootPath);
        Assert.Equal(Path.Combine(_root, "state"), host.Services.GetRequiredService<IOptions<OsBrainStoreOptions>>().Value.Directory);

        _ = await host.Services.GetRequiredService<IFastCdcInformationStore>().PutAsync("blob"u8.ToArray(), "text/plain", ct);
        byte[] shard = [1, 2, 3];
        await host.Services.GetRequiredService<IMeshShardStore>().PutShardAsync("brain", ShardCid.Compute(shard), shard, 1024, ct);

        Assert.NotEmpty(Directory.GetFiles(Path.Combine(_root, "state", "cas"), "*", SearchOption.AllDirectories));
        Assert.NotEmpty(Directory.GetFiles(Path.Combine(_root, "state", "mesh"), "*", SearchOption.AllDirectories));
    }

    [Fact]
    public void TheRawHomeSettingIsNeverOverwritten()
    {
        var builder = Runtime(SovereignHome.AmnesicToken);
        using var host = builder.Build();

        Assert.True(host.Services.GetRequiredService<SovereignHome>().IsInMemory);
        Assert.Equal(SovereignHome.AmnesicToken, builder.Configuration[IntoChatOSNames.HomeKey]);
    }

    [Fact]
    public void AnAmnesicHomeMintsAPresenceTokenWithoutAFile()
    {
        var home = TestSovereignHome.Amnesic with { RootPath = _root };

        Assert.NotEmpty(new PresenceProofValidator(new ConfigurationBuilder().Build(), home).Token);

        Assert.False(Directory.Exists(_root));
        Assert.False(Path.Exists(SovereignHome.AmnesicToken));
    }

    [Fact]
    public void AnOrdinaryHomeKeepsItsPresenceToken()
    {
        var token = new PresenceProofValidator(new ConfigurationBuilder().Build(), TestSovereignHome.At(_root)).Token;

        Assert.Equal(token, PresenceFile.ReadToken(Path.Combine(_root, "run", "presence")));
    }

    private static HostApplicationBuilder Runtime(string home)
    {
        var builder = Microsoft.Extensions.Hosting.Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [IntoChatOSNames.HomeKey] = home,
            [IntoChatOSNames.MasterKeyConfigurationKey] = "one-home-folder-facts",
        });
        _ = builder.AddIntoChatRuntime([]);
        return builder;
    }
}
