using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using IntoChat.Sdk.Secrets;
using ModelContextProtocol;
using ModelContextProtocol.Authentication;

namespace IntoChat.Mcp;

public interface ISealedTokenStore
{
    Task<SealedSecret?> LoadAsync(CancellationToken ct = default);
    Task SaveAsync(SealedSecret secret, CancellationToken ct = default);
}

/// <summary>
/// Persists ModelContextProtocol.Core 2.5.0 OAuth 2.1 <see cref="TokenContainer"/> blobs
/// sealed via Ring-0 <see cref="ISecretSealer"/> into Orleans grain state so remote MCP
/// sessions survive Kernel restarts without re-prompting.
/// </summary>
public sealed class GrainVaultTokenCache(
    string brainId,
    string serverId,
    ISecretSealer sealer,
    ISealedTokenStore store) : ITokenCache
{
    private static readonly JsonTypeInfo<TokenContainer> TokenContainerJson =
        (JsonTypeInfo<TokenContainer>)McpJsonUtilities.DefaultOptions.GetTypeInfo(typeof(TokenContainer));

    private readonly string _secretName = $"mcp.oauth:{serverId}";

    public async ValueTask StoreTokensAsync(TokenContainer tokens, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tokens);
        var json = JsonSerializer.Serialize(tokens, TokenContainerJson);
        var sealedBlob = await sealer.Seal(brainId, _secretName, json).ConfigureAwait(false);
        await store.SaveAsync(sealedBlob, cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask<TokenContainer?> GetTokensAsync(CancellationToken cancellationToken = default)
    {
        var sealedBlob = await store.LoadAsync(cancellationToken).ConfigureAwait(false);
        if (sealedBlob is null)
        {
            return null;
        }

        var json = await sealer.Open(brainId, sealedBlob).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        return JsonSerializer.Deserialize(json, TokenContainerJson);
    }
}
