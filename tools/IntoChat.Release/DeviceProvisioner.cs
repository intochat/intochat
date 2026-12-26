using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Host.Protocol;
using IntoChat.Sdk.UI.Host.Protocol.Shared;
using IntoChat.Sdk.UI.Protocol;
using IntoChat.Release.Devices;

namespace IntoChat.Release;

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
