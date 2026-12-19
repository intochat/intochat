namespace IntoChat.OS.Modules.Devices.Link;

public interface IDeviceLinkCredentialsProvider
{
    Uri? TryGetServerUri();

    ValueTask<bool> TryAuthorizeRequestAsync(HttpRequestMessage request, CancellationToken ct = default);

    ValueTask<DeviceStreamCredentials?> TryCreateStreamCredentialsAsync(
        Uri httpStreamUri,
        bool forceRefresh = false,
        CancellationToken ct = default);
}

public sealed record DeviceStreamCredentials(
    string AccessToken,
    string MachineProof,
    DateTimeOffset ExpiresAt);
