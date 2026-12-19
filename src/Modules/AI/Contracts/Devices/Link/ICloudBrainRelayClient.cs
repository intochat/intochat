namespace IntoChat.OS.Modules.Devices.Link;

public interface ICloudBrainRelayClient
{
    ValueTask<bool> IsConfiguredAsync(CancellationToken ct = default);

    Task<BrainDevicesResponse> BrainModelsAsync(string brain, CancellationToken ct = default);

    Task<HttpResponseMessage> BrainChatAsync(BrainChatRequest chat, CancellationToken ct = default);

    Task<BrainComputeNodesResponse?> BrainComputeNodesAsync(string brain, CancellationToken ct = default);
}
