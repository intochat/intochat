using System.Text.RegularExpressions;
using DigitalBrain;
using IntoChat.Testing;
using IntoChat.Apps.Settings;
using IntoChat.Apps.Settings.Fields;
using IntoChat.Host.Custody.PinVault;
using IntoChat.Modules.Apps;
using IntoChat.Modules.Infrastructure.Secrets.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Apps.Tests.Unit.Settings;

public sealed class PinVaultSettingsFacts
{
    private static readonly BrainId Brain = new("local");

    [Fact]
    public void CredentialVaultProviders_IncludesPinVault()
    {
        var info = CredentialVaultProviders.Find(CredentialVaultProvider.PinVault);
        Assert.NotNull(info);
        Assert.Equal("pinvault://", info.Scheme);
        Assert.Equal(CredentialVaultProviders.PinVaultConfigSection, info.ConfigSection);
    }

    [Fact]
    public async Task SettingsVaultPage_SurfacesZeroSecretPinVaultStatusChips()
    {
        using var _ = PinVaultZeroizationRegistry.EnterIsolatedTestScope();
        using var receiverVault = new PinnedSecretReceiverVault();
        receiverVault.StoreSecret("ci-gate", "secret-never-rendered-in-settings"u8);

        const string CliJson = """
            {"version":1,"entries":[{"name":"ci-gate","receiver_present":true},{"name":"deploy-key","receiver_present":false}]}
            """;
        var reader = new PinVaultStatusReader(
            receiverVault,
            statusJsonReader: _ => Task.FromResult<string?>(CliJson));

        await using var services = new ServiceCollection()
            .AddSingleton(receiverVault)
            .AddSingleton<ICredentialVault>(receiverVault)
            .AddSingleton(reader)
            .BuildServiceProvider();

        await using var os = TestHost.Local(o => o.Services = services).RegisterCatalog();
        os.RegisterSettingsSubScreens();
        var settings = await os.Install<SettingsApp>();
        await settings.Request("navigate", new SettingsNavigate("vault", null));

        var json = Regex.Unescape(await settings.ReadChildJsonAsync("models", Brain));
        Assert.Contains("PinVault (Hardware PIN)", json, StringComparison.Ordinal);
        Assert.Contains("PinVault status", json, StringComparison.Ordinal);
        Assert.Contains("ci-gate", json, StringComparison.Ordinal);
        Assert.Contains("deploy-key", json, StringComparison.Ordinal);
        Assert.Contains("Unlocked in RAM", json, StringComparison.Ordinal);
        Assert.Contains("Locked", json, StringComparison.Ordinal);
        Assert.Contains("Receiver ready", json, StringComparison.Ordinal);
        Assert.Contains("No receiver", json, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-never-rendered-in-settings", json, StringComparison.Ordinal);
    }
}
