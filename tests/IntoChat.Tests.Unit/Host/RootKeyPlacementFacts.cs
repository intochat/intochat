using IntoChat.Host.Custody;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Testing;
using Microsoft.Extensions.Configuration;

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
    public void AnAmnesicHomeNeverUsesTheKeychain()
    {
        var home = TestSovereignHome.Amnesic;
        var store = CustodyHosting.ResolveRootKeyStore(new ConfigurationBuilder().Build(), home);

        var keyFile = store switch
        {
            FileRootKeyStore file => file.KeyFilePath,
            DpapiRootKeyStore dpapi => dpapi.KeyFilePath,
            _ => throw new InvalidOperationException($"{store.GetType().Name} outlives an amnesic home."),
        };
        Assert.StartsWith(home.RootPath, keyFile, StringComparison.Ordinal);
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

    private sealed class ReversingProtector : IRootKeyProtector
    {
        public byte[] Protect(byte[] plaintext) => [.. Enumerable.Reverse(plaintext)];

        public byte[] Unprotect(byte[] ciphertext) => [.. Enumerable.Reverse(ciphertext)];
    }
}
