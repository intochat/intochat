using System.Text;
using IntoChat.Host.Configuration;
using IntoChat.Host.Custody;
using IntoChat.Host.Custody.Ephemeral;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace IntoChat.Tests.Unit.Modules.Infrastructure.Storage;

public sealed class CustodyFallbackFacts
{
    [Fact]
    public void ConfiguredRootKeyStoreWrapsAndUnwrapsPerAccount()
    {
        var custody = new MasterKeyCustody(new ConfiguredRootKeyStore("cloud-test-master-key-32-bytes!!"));
        var plaintext = Encoding.UTF8.GetBytes("secret-payload");

        var wrapped = custody.Wrap("acct-1", "vault:test", plaintext);
        var unwrapped = custody.Unwrap("acct-1", "vault:test", wrapped);

        Assert.Equal(plaintext, unwrapped);
    }

    [Fact]
    public void FileRootKeyStorePersistsAndReloadsRootKey()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"intochat-custody-test-{Guid.NewGuid():N}");
        try
        {
            var store1 = new FileRootKeyStore(dir);
            var key1 = store1.GetOrCreateRootKey();
            var store2 = new FileRootKeyStore(dir);
            var key2 = store2.GetOrCreateRootKey();

            Assert.Equal(FileRootKeyStore.RootKeyBytes, key1.Length);
            Assert.Equal(key1, key2);
        }
        finally
        {
            if (Directory.Exists(dir)) { Directory.Delete(dir, recursive: true); }
        }
    }

    [Fact]
    public void AddIntoChatCustodyUsesConfiguredKeyWhenPresent()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [IntoChatOSNames.MasterKeyConfigurationKey] = "configured-cloud-key-value",
            })
            .Build();

        var services = new ServiceCollection();
        services.AddIntoChatCustody(config);
        using var sp = services.BuildServiceProvider();

        var custody = sp.GetRequiredService<IMasterKeyCustody>();
        var data = "hello-cloud"u8.ToArray();
        Assert.Equal(data, custody.Unwrap("u1", "ctx", custody.Wrap("u1", "ctx", data)));
    }

    [Fact]
    public void AddIntoChatCustodyUsesEphemeralRamWhenRequested()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [IntoChatOSNames.CustodyConfigurationKey] = nameof(MasterKeyCustodyKind.EphemeralRam),
            })
            .Build();

        var services = new ServiceCollection();
        services.AddIntoChatCustody(config);
        using var sp = services.BuildServiceProvider();

        Assert.IsType<EphemeralRamMasterKeyCustody>(sp.GetRequiredService<IMasterKeyCustody>());
    }
}
