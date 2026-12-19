using DigitalBrain;
using IntoChat.OS.Modules.AI.Models;
using Microsoft.Extensions.AI;

namespace IntoChat.OS.Modules.Devices;

public interface IDeviceChatRoute
{
    Task<ModelCard[]> Models(BrainId owner, CancellationToken ct);

    Task<IChatClient?> Chat(BrainId owner, DeviceModelRef model, CancellationToken ct);
}

public sealed class DeviceUnavailableException(string reason) : Exception(reason);
