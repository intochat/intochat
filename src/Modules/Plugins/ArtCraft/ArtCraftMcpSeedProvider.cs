using IntoChat.OS.Modules.Mcp;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.ArtCraft;

internal sealed class ArtCraftMcpSeedProvider(
    StudioId studio,
    IOptions<ArtCraftModuleOptions> options) : IMcpConnectionSeedProvider
{
    public ValueTask<McpConnectionSeed?> ResolveAsync(string ownerBrainId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var opts = options.Value;
        if (!opts.Host)
        {
            return ValueTask.FromResult<McpConnectionSeed?>(null);
        }

        var (descriptor, mcpUrl, _) = opts.For(studio);
        if (string.IsNullOrWhiteSpace(mcpUrl))
        {
            return ValueTask.FromResult<McpConnectionSeed?>(null);
        }

        return ValueTask.FromResult<McpConnectionSeed?>(new McpConnectionSeed(
            Name: studio.Value,
            Config: new McpConnectionConfig(
                Url: mcpUrl,
                Title: descriptor.Title,
                ConfirmationMode: McpConfirmationMode.None)));
    }
}
