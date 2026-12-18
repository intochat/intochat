using DigitalBrain;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.Identity.Contracts.Devices;

/// <summary>Canonical device consent capability keys governed by <see cref="IDeviceAuthority"/>.</summary>
public static class DeviceConsentKeys
{
    public const string AllowClientCodeSandbox = "allow-client-code-sandbox";
    public const string AllowWindowsFolderGateway = "allow-windows-folder-gateway";
    public const string AllowConsole = "allow-console";
    public const string AllowConnectedEngineering = "allow-connected-engineering";
    public const string AllowLanMobile = "allow-lan-mobile";
}

/// <summary>
/// Persisted device consent authority state for a brain (Plane 4 — strictly separated from <c>os.settings</c>).
/// </summary>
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

/// <summary>
/// Plane 4 device consent authority governed by IdentityModule.
/// Replaces legacy <c>IUserSettings.Variables</c> (<c>settings.toggle.*</c>) consent writes.
/// </summary>
[NeuronAlias("identity.device-consent"), DefaultNeuronType("identity.device-consent"), DefaultNeuronKey(DefaultKey)]
public interface IDeviceAuthority
{
    const string DefaultKey = "device-consent";

    static string Key(BrainId brainId) => $"{brainId.Value}/{DefaultKey}";

    [ReadOnlyCall]
    Task<DeviceConsentState> Read();

    Task<DeviceConsentState> SetConsent(string consentKey, bool allowed);

    /// <summary>
    /// Idempotent one-time migration from legacy consent state. Subsequent calls after migration are no-ops.
    /// </summary>
    Task<DeviceConsentState> MigrateFromLegacy(DeviceConsentState legacySnapshot);
}
