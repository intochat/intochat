using DigitalBrain;
using IntoChat.Contracts;

namespace IntoChat.Modules.Devices.Contracts;

public static class DeviceConsentKeys
{
    public const string AllowClientCodeSandbox = "allow-client-code-sandbox";
    public const string AllowWindowsFolderGateway = "allow-windows-folder-gateway";
    public const string AllowConsole = "allow-console";
    public const string AllowConnectedEngineering = "allow-connected-engineering";
    public const string AllowLanMobile = "allow-lan-mobile";
}

public sealed record DeviceConsentState(
    bool AllowClientCodeSandbox = false,
    bool AllowWindowsFolderGateway = false,
    bool AllowConsole = false,
    bool AllowConnectedEngineering = false,
    bool AllowLanMobile = false,
    bool MigratedFromLegacy = false)
{
    public DeviceConsentState() : this(false, false, false, false, false, false) { }
}

[Signal("identity.device-consent.changed")]
public sealed record DeviceConsentChanged(
    bool AllowClientCodeSandbox,
    bool AllowWindowsFolderGateway,
    bool AllowConsole,
    bool AllowConnectedEngineering,
    bool AllowLanMobile) : Signal;

[NeuronAlias("identity.device-consent"), DefaultNeuronType("identity.device-consent"), DefaultNeuronKey(DefaultKey)]
public interface IDeviceAuthority
{
    const string DefaultKey = "device-consent";

    static string Key(BrainId brainId) => $"{brainId.Value}/{DefaultKey}";

    [Orleans.Concurrency.ReadOnly]
    Task<DeviceConsentState> Read();

    Task<DeviceConsentState> SetConsent(string consentKey, bool allowed);

    Task<DeviceConsentState> MigrateFromLegacy(DeviceConsentState legacySnapshot);
}
