using DigitalBrain.Testing;
using IntoChat.OS.Apps.Settings;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Devices.Link;

namespace IntoChat.OS.Apps.Tests.Unit.Settings;

public sealed class SettingsBrowserPairingFacts
{
    [Fact]
    public async Task LaunchBrowserPairingWithoutOpenBrowserActionUpdatesFeedbackWithoutSpawningProcess()
    {
        await using var os = TestOS.Local().RegisterCatalog();
        var installed = await os.Install<SettingsApp>();
        await installed.Request("navigate", new SettingsNavigate("devices"));
        await installed.Request("launch-browser-pairing", new SettingsLaunchBrowserPairing());

        var expectedTarget = $"{DeviceEnrollUri.DefaultCloudUrl}/account/link-device";
        var devicesJson = await installed.ReadChildJsonAsync("devices");
        Assert.Contains($"Open {expectedTarget} in your browser to sign in and pair this PC.", devicesJson, StringComparison.Ordinal);
        Assert.DoesNotContain("\"tone\":\"error\"", devicesJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LaunchBrowserPairingWithoutOpenBrowserActionUsesExplicitCloudUrlOverride()
    {
        await using var os = TestOS.Local().RegisterCatalog();
        var installed = await os.Install<SettingsApp>();
        await installed.Request("navigate", new SettingsNavigate("devices"));
        await installed.Request("launch-browser-pairing", new SettingsLaunchBrowserPairing("https://cloud.intochat.io/"));

        var devicesJson = await installed.ReadChildJsonAsync("devices");
        Assert.Contains("Open https://cloud.intochat.io/account/link-device in your browser to sign in and pair this PC.", devicesJson, StringComparison.Ordinal);
        Assert.DoesNotContain("\"tone\":\"error\"", devicesJson, StringComparison.Ordinal);
    }
}
