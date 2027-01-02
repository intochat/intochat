using System.Security.Cryptography;
using IntoChat.Host.Configuration;
using IntoChat.Host.Custody;
using IntoChat.Host.Custody.Ephemeral;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Tests.Unit.Host;

public sealed class RootKeyPlacementFacts : IDisposable
{
    private readonly SovereignHome _home = TestSovereignHome.Temporary();

    public void Dispose()
    {
        if (Directory.Exists(_home.RootPath)) { Directory.Delete(_home.RootPath, recursive: true); }
    }

    // Selecting a store reads and writes nothing, so this runs on a Mac without touching its Keychain.
    [Fact]
    public void EachSystemPutsTheKeyOfAnOrdinaryHomeInItsOwnPlace()
    {
        var store = CustodyHosting.ResolveRootKeyStore(new ConfigurationBuilder().Build(), _home);
        var custody = Path.Combine(_home.RootPath, "custody");

        if (OperatingSystem.IsMacOS())
        {
            Assert.IsType<MacOsKeychainRootKeyStore>(store);
        }
        else if (OperatingSystem.IsWindows())
        {
            Assert.Equal(custody, Path.GetDirectoryName(Assert.IsType<DpapiRootKeyStore>(store).KeyFilePath));
        }
        else
        {
            Assert.Equal(custody, Path.GetDirectoryName(Assert.IsType<FileRootKeyStore>(store).KeyFilePath));
        }
    }

    [Fact]
    public void AnAmnesicHomeKeepsItsKeyInMemoryAndForgetsIt()
    {
        var home = TestSovereignHome.Amnesic with { RootPath = _home.RootPath };
        using var firstRun = Custody(home);
        using var secondRun = Custody(home);
        var custody = Assert.IsType<EphemeralRamMasterKeyCustody>(firstRun.GetRequiredService<IMasterKeyCustody>());

        var sealedSecret = custody.Wrap("owner", "secret", "value"u8.ToArray());

        Assert.Equal("value"u8.ToArray(), custody.Unwrap("owner", "secret", sealedSecret));
        Assert.ThrowsAny<CryptographicException>(
            () => secondRun.GetRequiredService<IMasterKeyCustody>().Unwrap("owner", "secret", sealedSecret));
        Assert.False(Path.Exists(home.RootPath));
    }

    [Fact]
    public void AMasterKeyThatAPersonSetIsUsedByAnAmnesicHomeToo()
    {
        var home = TestSovereignHome.Amnesic with { RootPath = _home.RootPath };
        using var firstRun = Custody(home, "a-key-of-their-own");
        using var secondRun = Custody(home, "a-key-of-their-own");

        var sealedSecret = firstRun.GetRequiredService<IMasterKeyCustody>().Wrap("owner", "secret", "value"u8.ToArray());

        Assert.Equal("value"u8.ToArray(), secondRun.GetRequiredService<IMasterKeyCustody>().Unwrap("owner", "secret", sealedSecret));
        Assert.False(Path.Exists(home.RootPath));
    }

    // The key is read on first use only, so this does not touch the Keychain either.
    [Fact]
    public void AnOrdinaryHomeUsesItsRootKeyStore()
    {
        using var services = Custody(_home);

        Assert.IsType<MasterKeyCustody>(services.GetRequiredService<IMasterKeyCustody>());
    }

    [Fact]
    public void TheFileStoreWritesTheKeyUnderTheHome()
    {
        var store = new FileRootKeyStore(Path.Combine(_home.RootPath, "custody"));

        var key = store.GetOrCreateRootKey();

        Assert.StartsWith(_home.RootPath, store.KeyFilePath, StringComparison.Ordinal);
        Assert.Equal(key, File.ReadAllBytes(store.KeyFilePath));
    }

    [Fact]
    public void TheDpapiStoreWritesASealedBlobUnderTheHome()
    {
        var store = new DpapiRootKeyStore(Path.Combine(_home.RootPath, "custody"), new ReversingProtector());

        var key = store.GetOrCreateRootKey();

        var blob = File.ReadAllBytes(store.KeyFilePath);
        Assert.StartsWith(_home.RootPath, store.KeyFilePath, StringComparison.Ordinal);
        Assert.NotEqual(key, blob);
        Assert.Equal(key, new ReversingProtector().Unprotect(blob));
    }

    private static ServiceProvider Custody(SovereignHome home, string? masterKey = null)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection([new KeyValuePair<string, string?>(IntoChatOSNames.MasterKeyConfigurationKey, masterKey)])
            .Build();
        return new ServiceCollection().AddSingleton(home).AddIntoChatCustody(configuration).BuildServiceProvider();
    }

    private sealed class ReversingProtector : IRootKeyProtector
    {
        public byte[] Protect(byte[] plaintext) => [.. Enumerable.Reverse(plaintext)];

        public byte[] Unprotect(byte[] ciphertext) => [.. Enumerable.Reverse(ciphertext)];
    }
}
