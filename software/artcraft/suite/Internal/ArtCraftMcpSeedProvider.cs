using IntoChat.Sdk.Tools;
using Microsoft.Extensions.Options;

namespace ArtCraft.Software.Suite.Internal;

internal sealed class ArtCraftMcpSeedProvider(
    string studioId,
    string title,
    IOptions<ArtCraftOptions> options) : IMcpConnectionSeedProvider
{
    public ValueTask<McpConnectionSeed?> ResolveAsync(string ownerBrainId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var mcpUrl = options.Value.ResolveMcpUrl(studioId);
        if (string.IsNullOrWhiteSpace(mcpUrl))
        {
            return ValueTask.FromResult<McpConnectionSeed?>(null);
        }

        return ValueTask.FromResult<McpConnectionSeed?>(new McpConnectionSeed(
            Name: studioId,
            Config: new McpConnectionConfig(
                Url: mcpUrl,
                Title: title,
                ConfirmationMode: McpConfirmationMode.None)));
    }
}
