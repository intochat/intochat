using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using DigitalBrain.State;

namespace IntoChat.OS.Modules.Apps;

/// <summary>
/// Content-addressed store for Marketplace payloads (experience bundles and app packages). The Marketplace grain keeps only
/// listing metadata and pointers (the SHA-256 <see cref="CasHash"/>); payload bytes live here, under the existing
/// <see cref="IBrainCasStore"/> when one is registered, otherwise in memory for minimal hosts. A publisher's own brain
/// borrows the platform's system-brain blob namespace so every reader sees the same blob.
/// </summary>
internal sealed class MarketplaceBlobStore(IBrainCasStore? cas = null)
{
    private const string SystemScope = "system";
    private static readonly ConcurrentDictionary<string, byte[]> Memory = new(StringComparer.OrdinalIgnoreCase);

    public async ValueTask<string> PutAsync(ReadOnlyMemory<byte> content, CancellationToken ct = default)
    {
        var hash = Convert.ToHexStringLower(SHA256.HashData(content.Span));
        Memory[hash] = content.ToArray();
        if (cas is not null)
        {
            _ = await cas.PutContentAsync(new DigitalBrain.BrainId(SystemScope), content, ct).ConfigureAwait(false);
        }

        return hash;
    }

    public async ValueTask<byte[]?> GetAsync(string casHash, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(casHash))
        {
            return null;
        }

        if (cas is not null)
        {
            var stored = await cas.GetContentAsync(new DigitalBrain.BrainId(SystemScope), casHash, ct).ConfigureAwait(false);
            if (stored is not null)
            {
                return stored;
            }
        }

        return Memory.TryGetValue(casHash, out var bytes) ? bytes : null;
    }

    public async ValueTask<string> PutJsonAsync<T>(T value, JsonTypeInfo<T> typeInfo, CancellationToken ct = default)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(value, typeInfo);
        return await PutAsync(bytes, ct).ConfigureAwait(false);
    }

    public async ValueTask<T?> GetJsonAsync<T>(string? casHash, JsonTypeInfo<T> typeInfo, CancellationToken ct = default)
    {
        var bytes = await GetAsync(casHash ?? string.Empty, ct).ConfigureAwait(false);
        if (bytes is null || bytes.Length == 0)
        {
            return default;
        }

        try
        {
            return JsonSerializer.Deserialize(bytes, typeInfo);
        }
        catch (JsonException)
        {
            return default;
        }
    }

    public static string HashOf(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}

/// <summary>
/// Metadata index for Experience payloads: the manifest and CAS pointer, never the bundle's scripts/rules/features inline.
/// Stored in the Marketplace grain state alongside the listings.
/// </summary>
[GenerateSerializer, Alias("apps.experience-index-entry")]
public sealed record ExperienceIndexEntry(
    [property: Id(0)] ExperienceManifest Manifest,
    [property: Id(1)] string CasHash,
    [property: Id(2)] string Digest);

/// <summary>
/// Metadata index for <c>.intochatskill</c> payloads: the manifest and CAS pointer, keeping weight blobs and
/// scripts out of the Marketplace grain state.
/// </summary>
[GenerateSerializer, Alias("apps.skill-index-entry")]
public sealed record SkillIndexEntry(
    [property: Id(0)] SkillManifest Manifest,
    [property: Id(1)] string CasHash,
    [property: Id(2)] string Digest);
