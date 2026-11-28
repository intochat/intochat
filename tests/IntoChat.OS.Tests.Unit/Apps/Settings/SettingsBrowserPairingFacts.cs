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
        var app = installed.App;

        await app.LaunchBrowserPairing(new SettingsLaunchBrowserPairing());

        var expectedTarget = $"{DeviceEnrollUri.DefaultCloudUrl}/account/link-device";
        Assert.Equal(DeviceEnrollUri.DefaultCloudUrl, app.State.CloudLinkUrl);
        Assert.Equal($"Open {expectedTarget} in your browser to sign in and pair this PC.", app.State.DevicePairingFeedback);
        Assert.False(app.State.DevicePairingFeedbackIsError);
        Assert.Equal("Ready to pair in browser.", app.State.Status);
    }

    [Fact]
    public async Task LaunchBrowserPairingWithoutOpenBrowserActionUsesExplicitCloudUrlOverride()
    {
        await using var os = TestOS.Local().RegisterCatalog();
        var installed = await os.Install<SettingsApp>();
        var app = installed.App;

        await app.LaunchBrowserPairing(new SettingsLaunchBrowserPairing("https://cloud.intochat.io/"));

        Assert.Equal("https://cloud.intochat.io", app.State.CloudLinkUrl);
        Assert.Equal("Open https://cloud.intochat.io/account/link-device in your browser to sign in and pair this PC.", app.State.DevicePairingFeedback);
        Assert.False(app.State.DevicePairingFeedbackIsError);
        Assert.Equal("Ready to pair in browser.", app.State.Status);
    }
}
