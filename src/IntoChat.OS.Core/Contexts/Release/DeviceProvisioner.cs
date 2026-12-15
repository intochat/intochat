using IntoChat.OS.Modules.Flutter;
using IntoChat.OS.Release.Devices;

namespace IntoChat.OS.Release;

// Device provisioning port: Android adb wireless/reverse setup and iOS devicectl/simctl target resolution,
// previously AppHost-owned implementations. The AppHost command adapters and Flutter client target wiring
// call this through DI.
public interface IDeviceProvisioner
{
    Task<string?> PrepareAndroidAsync(AndroidDebugTransport transport, string? explicitDevice, int kernelPort, CancellationToken cancellationToken = default);

    Task<(string? Device, string Message)> ConnectAndroidWirelessAsync(string? explicitDevice, int kernelPort, CancellationToken cancellationToken = default);

    Task<IosDeviceCandidate?> ResolveIosDeviceAsync(IosDebugTransport transport, string? explicitDevice, CancellationToken cancellationToken = default);
}

public sealed partial class DeviceProvisioner(
    AndroidDeviceProvisioner android,
    IosDeviceProvisioner ios) : IDeviceProvisioner
{
    public Task<string?> PrepareAndroidAsync(AndroidDebugTransport transport, string? explicitDevice, int kernelPort, CancellationToken cancellationToken = default)
        => android.PrepareAsync(transport, explicitDevice, kernelPort, cancellationToken);

    public Task<(string? Device, string Message)> ConnectAndroidWirelessAsync(string? explicitDevice, int kernelPort, CancellationToken cancellationToken = default)
        => android.ConnectWirelessAndReverseAsync(explicitDevice, kernelPort, cancellationToken);

    public Task<IosDeviceCandidate?> ResolveIosDeviceAsync(IosDebugTransport transport, string? explicitDevice, CancellationToken cancellationToken = default)
        => ios.ResolveTargetDeviceAsync(transport, explicitDevice, cancellationToken);
}
