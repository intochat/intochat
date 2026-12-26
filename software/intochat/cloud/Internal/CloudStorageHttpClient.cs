using System.Security.Cryptography;

namespace IntoChat.Software.Cloud.Internal;

internal sealed class CloudStorageHttpClient(HttpClient http)
{
    public Task<string> ComputeShardCidAsync(ReadOnlyMemory<byte> payload, CancellationToken ct)
    {
        _ = http;
        ct.ThrowIfCancellationRequested();
        var hash = SHA256.HashData(payload.Span);
        return Task.FromResult($"cid:sha256:{Convert.ToHexString(hash).ToLowerInvariant()}");
    }
}
