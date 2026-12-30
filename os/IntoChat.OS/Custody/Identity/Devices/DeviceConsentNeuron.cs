using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Host;
using IntoChat.Sdk.Identity.Devices;
using IntoChat.Neurons;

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
            DeviceConsentKeys.AllowClientCodeSandbox => State with { AllowClientCodeSandbox = allowed },
            DeviceConsentKeys.AllowWindowsFolderGateway => State with { AllowWindowsFolderGateway = allowed },
            DeviceConsentKeys.AllowConsole => State with { AllowConsole = allowed },
            DeviceConsentKeys.AllowConnectedEngineering => State with { AllowConnectedEngineering = allowed },
            DeviceConsentKeys.AllowLanMobile => State with { AllowLanMobile = allowed },
            _ => throw new ArgumentOutOfRangeException(nameof(consentKey), $"Unknown device consent key '{consentKey}'."),
        };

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
