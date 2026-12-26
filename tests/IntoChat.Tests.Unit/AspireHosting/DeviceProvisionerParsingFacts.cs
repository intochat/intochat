using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Host.Protocol;
using IntoChat.Sdk.UI.Host.Protocol.Shared;
using IntoChat.Sdk.UI.Protocol;
using IntoChat.Release.Devices;

namespace IntoChat.Aspire.Hosting.Tests.Unit;

public sealed class DeviceProvisionerParsingFacts
{
    [Fact]
    public void ParsesMdnsConnectEndpointsOnly()
    {
        const string output = """
            List of discovered mdns services
            adb-47041FDAS002XE-npOx1b	_adb-tls-connect._tcp	192.168.0.164:44495
            adb-47041FDAS002XE-pair	_adb-tls-pairing._tcp	192.168.0.164:39123
            """;

        var endpoints = AndroidDeviceProvisioner.ParseMdnsConnectEndpoints(output);

        Assert.Single(endpoints);
        Assert.Equal("192.168.0.164:44495", endpoints[0]);
    }

    [Fact]
    public void ParsesOnlineDevicesAndDistinguishesWirelessFromUsb()
    {
        const string output = """
            List of devices attached
            47041FDAS002XE         device product:komodo model:Pixel_9_Pro_XL
            192.168.0.164:44495    device product:komodo model:Pixel_9_Pro_XL
            offline-serial         offline
            unauth-serial          unauthorized
            """;

        var serials = AndroidDeviceProvisioner.ParseOnlineDeviceSerials(output);

        Assert.Equal(["47041FDAS002XE", "192.168.0.164:44495"], serials);
        Assert.False(AndroidDeviceProvisioner.IsWirelessSerial("47041FDAS002XE"));
        Assert.True(AndroidDeviceProvisioner.IsWirelessSerial("192.168.0.164:44495"));
        Assert.True(AndroidDeviceProvisioner.IsWirelessSerial("adb-47041FDAS002XE._adb-tls-connect._tcp"));
    }

    [Fact]
    public void ParsesDevicectlAndSimctlAndSelectsIosTransport()
    {
        const string devicectlJson = """
            {
              "result": {
                "devices": [
                  {
                    "hardwareProperties": { "udid": "UDID-WIFI", "platform": "iOS" },
                    "deviceProperties": { "name": "iPhone 17 Pro" },
                    "connectionProperties": { "transportType": "localNetwork", "pairingState": "paired" }
                  },
                  {
                    "hardwareProperties": { "udid": "UDID-USB", "platform": "iOS" },
                    "deviceProperties": { "name": "iPhone 17 Pro USB" },
                    "connectionProperties": { "transportType": "wired", "pairingState": "paired" }
                  },
                  {
                    "hardwareProperties": { "udid": "UDID-UNPAIRED", "platform": "iOS" },
                    "deviceProperties": { "name": "Unpaired iPhone" },
                    "connectionProperties": { "transportType": "localNetwork", "pairingState": "unpaired" }
                  }
                ]
              }
            }
            """;

        const string simctlJson = """
            {
              "devices": {
                "com.apple.CoreSimulator.SimRuntime.iOS-19-0": [
                  { "udid": "SIM-BOOTED", "name": "iPhone 17 Pro", "state": "Booted" },
                  { "udid": "SIM-SHUTDOWN", "name": "iPhone 16", "state": "Shutdown" }
                ]
              }
            }
            """;

        var physical = IosDeviceProvisioner.ParseDevicectlDevices(devicectlJson);
        var sims = IosDeviceProvisioner.ParseSimctlBootedDevices(simctlJson);
        var all = physical.Concat(sims).ToArray();

        Assert.Equal(2, physical.Count);
        Assert.Single(sims);
        Assert.Equal("UDID-WIFI", IosDeviceProvisioner.SelectIosDevice(all, IosDebugTransport.Wireless)?.Id);
        Assert.Equal("UDID-USB", IosDeviceProvisioner.SelectIosDevice(all, IosDebugTransport.Usb)?.Id);
        Assert.Equal("SIM-BOOTED", IosDeviceProvisioner.SelectIosDevice(all, IosDebugTransport.Simulator)?.Id);
        Assert.Equal("UDID-WIFI", IosDeviceProvisioner.SelectIosDevice(all, IosDebugTransport.Auto)?.Id);
        Assert.Equal("http://127.0.0.1:5080", IosDeviceProvisioner.ResolveIosUiBase(null, 5080, isSimulator: true));
        Assert.Equal("http://192.168.1.5:5080", IosDeviceProvisioner.ResolveIosUiBase("http://192.168.1.5:5080", 5080, isSimulator: false));
    }
}
