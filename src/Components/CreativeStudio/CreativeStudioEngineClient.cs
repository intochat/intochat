using DigitalBrain;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.ArtCraft;
using Microsoft.Extensions.Logging;

namespace IntoChat.CreativeStudio;

internal static class CreativeStudioEngineClient
{
    public static async Task<(bool Connected, string? McpKey, string? WebUrl)> TryOpenStudioSessionAsync(
        INeuronContext context,
        IBrain brain,
        string studioId,
        string studioTitle,
        ILogger log)
    {
        var type = DefaultNeuronTypeAttribute.Of(typeof(IArtCraftStudio));
        if (type is null || context.ClassOf(type) is null)
        {
            return (false, null, null);
        }

        try
        {
            var session = await brain.Get<IArtCraftStudio>(IArtCraftStudio.StudioKey).Open(studioId);
            return (true, session.McpKey, session.WebUrl);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            log.LogDebug(error, "ArtCraft studio MCP endpoint is optional when opening {Studio} in local mode.", studioTitle);
            return (false, null, null);
        }
    }
}
