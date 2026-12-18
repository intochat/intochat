using DigitalBrain.Access;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.Identity.Contracts.Devices;

namespace IntoChat.OS.Modules.Identity.Devices;

/// <summary>
/// Owner-governed device consent authority neuron (Plane 4).
/// Enforces same-brain owner access and idempotent one-time migration from legacy consent state.
/// </summary>
[Neuron("identity.device-consent"), OwnerSurface]
public sealed class DeviceConsentNeuron : Neuron<DeviceConsentState>, IDeviceAuthority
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
