using IntoChat.Access;
using IntoChat.Host;
using IntoChat.Neurons;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Devices;
using IntoChat.Sdk.Identity.Friends;

namespace IntoChat.Identity.Devices;

[OwnerSurface]
[Neuron("identity.device-consent")]
public sealed class DeviceConsentNeuron(NeuronId id, IServiceProvider services)
    : OsStateServiceBase<DeviceConsentState>(id, services), IDeviceAuthority
{
    public Task<DeviceConsentState> Read()
    {
        RequireSameBrain();
        return Task.FromResult(State);
    }

    public async Task<DeviceConsentState> SetConsent(string consentKey, bool allowed)
    {
        RequireSameBrain();
        ArgumentException.ThrowIfNullOrWhiteSpace(consentKey);

        var normalized = consentKey.Trim().ToLowerInvariant();
        var next = normalized switch
        {
            DeviceConsentKeys.AllowClientCodeSandbox => State with { AllowClientCodeSandbox = allowed, MigratedFromLegacy = true },
            DeviceConsentKeys.AllowWindowsFolderGateway => State with { AllowWindowsFolderGateway = allowed, MigratedFromLegacy = true },
            DeviceConsentKeys.AllowConsole => State with { AllowConsole = allowed, MigratedFromLegacy = true },
            DeviceConsentKeys.AllowConnectedEngineering => State with { AllowConnectedEngineering = allowed, MigratedFromLegacy = true },
            DeviceConsentKeys.AllowLanMobile => State with { AllowLanMobile = allowed, MigratedFromLegacy = true },
            _ => throw new ArgumentOutOfRangeException(nameof(consentKey), $"Unknown device consent key '{consentKey}'."),
        };

        await Save(next, Changed(next));
        return next;
    }

    public async Task<DeviceConsentState> MigrateFromLegacy(DeviceConsentState legacySnapshot)
    {
        RequireSameBrain();
        ArgumentNullException.ThrowIfNull(legacySnapshot);

        if (State.MigratedFromLegacy)
        {
            return State;
        }

        var next = legacySnapshot with { MigratedFromLegacy = true };
        await Save(next, Changed(next));
        return next;
    }

    private static DeviceConsentChanged Changed(DeviceConsentState next) => new(
        next.AllowClientCodeSandbox,
        next.AllowWindowsFolderGateway,
        next.AllowConsole,
        next.AllowConnectedEngineering,
        next.AllowLanMobile);
}
