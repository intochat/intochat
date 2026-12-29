using System.Collections.Concurrent;
using System.Text.Json.Serialization.Metadata;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Software.Marketplace.Runtime.Workspace.Apps;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Marketplace;

internal sealed class MarketplaceBlobStore
{
    private static readonly ConcurrentDictionary<string, byte[]> Memory = new(StringComparer.OrdinalIgnoreCase);

    public ValueTask<string> PutAsync(ReadOnlyMemory<byte> content, CancellationToken _ = default)
    {
        var hash = CanonicalSha256.Hex(content.Span);
        Memory[hash] = content.ToArray();
        return ValueTask.FromResult(hash);
    }

    public ValueTask<byte[]?> GetAsync(string casHash, CancellationToken _ = default)
    {
        if (string.IsNullOrWhiteSpace(casHash)) { return ValueTask.FromResult<byte[]?>(null); }
        return ValueTask.FromResult(Memory.TryGetValue(casHash, out var bytes) ? bytes : null);
    }

    public ValueTask<string> PutJsonAsync<T>(T value, JsonTypeInfo<T> typeInfo, CancellationToken ct = default)
        => PutAsync(JsonSerializer.SerializeToUtf8Bytes(value, typeInfo), ct);

    public async ValueTask<T?> GetJsonAsync<T>(string? casHash, JsonTypeInfo<T> typeInfo, CancellationToken ct = default)
    {
        var bytes = await GetAsync(casHash ?? string.Empty, ct).ConfigureAwait(false);
        if (bytes is null || bytes.Length == 0) { return default; }
        try { return JsonSerializer.Deserialize(bytes, typeInfo); }
        catch (JsonException) { return default; }
    }

    public static string HashOf(string text) => CanonicalSha256.Hex(text);
}

[GenerateSerializer, Alias("apps.skill-index-entry")]
public sealed record SkillIndexEntry(
    [property: Id(0)] SoftwareSkillManifest Manifest,
    [property: Id(1)] string CasHash,
    [property: Id(2)] string Digest);
