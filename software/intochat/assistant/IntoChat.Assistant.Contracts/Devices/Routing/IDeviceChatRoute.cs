using IntoChat.AI.Models;
using Microsoft.Extensions.AI;

namespace IntoChat.Devices;

public interface IDeviceChatRoute
{
    Task<ModelCard[]> Models(BrainId owner, CancellationToken ct);

    Task<IChatClient?> Chat(BrainId owner, DeviceModelRef model, CancellationToken ct);
}
