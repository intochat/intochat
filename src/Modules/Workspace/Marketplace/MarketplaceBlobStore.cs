using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using DigitalBrain;
using DigitalBrain.State;

namespace IntoChat.OS.Modules.Apps;

internal sealed class MarketplaceBlobStore(IBrainCasStore? cas = null)
{
    private const string SystemScope = "system";
    private static readonly ConcurrentDictionary<string, byte[]> Memory = new(StringComparer.OrdinalIgnoreCase);

    public async ValueTask<string> PutAsync(ReadOnlyMemory<byte> content, CancellationToken ct = default)
    {
        var hash = CanonicalSha256.Hex(content.Span);
        Memory[hash] = content.ToArray();
        if (cas is not null) { _ = await cas.PutContentAsync(new BrainId(SystemScope), content, ct).ConfigureAwait(false); }
        return hash;
    }

    public async ValueTask<byte[]?> GetAsync(string casHash, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(casHash)) { return null; }
        if (cas is not null && await cas.GetContentAsync(new BrainId(SystemScope), casHash, ct).ConfigureAwait(false) is { } stored)
        { return stored; }
        return Memory.TryGetValue(casHash, out var bytes) ? bytes : null;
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

[GenerateSerializer, Alias("apps.experience-index-entry")]
public sealed record ExperienceIndexEntry(
    [property: Id(0)] ExperienceManifest Manifest,
    [property: Id(1)] string CasHash,
    [property: Id(2)] string Digest);

[GenerateSerializer, Alias("apps.skill-index-entry")]
public sealed record SkillIndexEntry(
    [property: Id(0)] SkillManifest Manifest,
    [property: Id(1)] string CasHash,
    [property: Id(2)] string Digest);
