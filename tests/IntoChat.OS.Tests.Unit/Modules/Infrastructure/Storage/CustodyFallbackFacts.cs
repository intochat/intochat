using System.Text;
using DigitalBrain.Identity.Local.Custody;
using IntoChat.OS.Host.Boot;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Custody;
using IntoChat.OS.Kernel.Platform;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit.Modules.Infrastructure.Storage;

public sealed class CustodyFallbackFacts : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), "ic-custody-fallback-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }

    [Fact]
    public void DpapiUserMasterKeyCustody_RoundTripsSecretAcrossInstances()
    {
        var custody1 = new DpapiUserMasterKeyCustody(_tempRoot, static b => [.. b.Select(static x => (byte)(x ^ 0x5A))], static b => [.. b.Select(static x => (byte)(x ^ 0x5A))]);
        var wrapped = custody1.Wrap("owner", "ctx-1", Encoding.UTF8.GetBytes("sovereign-secret"));

        var custody2 = new DpapiUserMasterKeyCustody(_tempRoot, static b => [.. b.Select(static x => (byte)(x ^ 0x5A))], static b => [.. b.Select(static x => (byte)(x ^ 0x5A))]);
        var unwrapped = custody2.Unwrap("owner", "ctx-1", wrapped);
        Assert.Equal("sovereign-secret", Encoding.UTF8.GetString(unwrapped));
        Assert.True(File.Exists(custody1.KeyFilePath));
    }

    [Fact]
    public void LinuxUserKeyringCustody_RoundTripsSecretAcrossInstances()
    {
        var custody1 = new LinuxUserKeyringCustody(_tempRoot);
        var wrapped = custody1.Wrap("owner", "ctx-2", Encoding.UTF8.GetBytes("keyring-secret"));

        var custody2 = new LinuxUserKeyringCustody(_tempRoot);
        var unwrapped = custody2.Unwrap("owner", "ctx-2", wrapped);
        Assert.Equal("keyring-secret", Encoding.UTF8.GetString(unwrapped));
        Assert.True(File.Exists(custody1.KeyFilePath));
    }

    [Fact]
    public void HostCustodyHosting_RegistersLocalFallbackWithoutMasterKeyAndBrainStoreCustodyRejectsFallbackInSovereignMode()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [IntoChatOSNames.TopologyKey] = IntoChatOSNames.TopologyLocal,
                [IntoChatOSNames.HomeKey] = _tempRoot,
            })
            .Build();
        var services = new ServiceCollection();
        _ = HostCustodyHosting.AddHostMasterKeyCustody(services, config);
        using var provider = services.BuildServiceProvider();

        var custody = provider.GetRequiredService<IMasterKeyCustody>();
        Assert.NotNull(custody);

        _ = Assert.Throws<InvalidOperationException>(() =>
            BrainStoreCustody.ValidateBootModeCustodyMatch(
                SovereignBootMode.Installed,
                MasterKeyCustodyKind.Tpm,
                MasterKeyCustodyKind.Configured,
                new DpapiUserMasterKeyCustody(_tempRoot, static b => b, static b => b)));
    }
}
