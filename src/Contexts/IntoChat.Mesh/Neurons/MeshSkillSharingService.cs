using System.Net.Http.Headers;
using System.Security.Cryptography;
using DigitalBrain;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Capabilities.Mesh;
using DigitalBrain.Runtime.Http.Mesh;
using IntoChat.Mesh.Domain;
using IntoChat.OS.Modules.Apps;

namespace IntoChat.Mesh.Neurons;

internal static class MeshSkillSharingService
{
    public static (MeshSharedSkillCard Card, byte[]? RawBytes) ValidateSharedSkillCard(MeshSharedSkillCard card)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(card.SkillId);
        ArgumentException.ThrowIfNullOrWhiteSpace(card.Sha256);
        if (card.BundleSizeBytes < 0 || card.BundleSizeBytes > SkillBundle.MaxBundleBytes)
        {
            throw new InvalidDataException($"Shared skill '{card.SkillId}' exceeds the {SkillBundle.MaxBundleBytes}-byte (20 MiB) limit ({card.BundleSizeBytes} bytes).");
        }

        if (string.IsNullOrWhiteSpace(card.BundleJsonBase64)) { return (card, null); }
        var rawBytes = DecodeBase64Bundle(card);
        MeshSkillBundleVerifier.VerifyDownloadedBundleBytes(rawBytes, expectedCasSha256: null, expectedBundleSha256: card.Sha256);
        var wireSha = Convert.ToHexStringLower(SHA256.HashData(rawBytes));
        var normalized = string.IsNullOrWhiteSpace(card.BundleCasHash)
            ? card with { BundleCasHash = wireSha, BundleSizeBytes = rawBytes.LongLength }
            : card with { BundleSizeBytes = rawBytes.LongLength };
        return (normalized, rawBytes);
    }

    private static byte[] DecodeBase64Bundle(MeshSharedSkillCard card)
    {
        byte[] rawBytes;
        try { rawBytes = Convert.FromBase64String(card.BundleJsonBase64!); }
        catch (FormatException ex) { throw new InvalidDataException($"Shared skill '{card.SkillId}' carries invalid Base64 bundle JSON: {ex.Message}", ex); }
        if (rawBytes.LongLength > SkillBundle.MaxBundleBytes)
        {
            throw new InvalidDataException($"Shared skill '{card.SkillId}' decoded bundle exceeds 20 MiB ({rawBytes.LongLength} bytes).");
        }

        return rawBytes;
    }

    public static async Task<(bool DeliveredDirect, string CasHash, string Note)> TryPushDirectToPeerAsync(
        BrainId localBrain, MeshPeerTarget? peer, byte[] rawBundleBytes, string defaultCasHash,
        long revocationEpoch, DynamicMeshTrustStore? trustStore, IEgress? egress, DateTimeOffset now)
    {
        if (peer is null || trustStore is null || egress is null || !Uri.TryCreate(peer.EndpointUri, UriKind.Absolute, out var endpointUri))
        {
            var note = peer is null ? "Verified skill card recorded locally; peer target not registered for direct :7443 push." : "Verified skill card recorded locally for relay delivery.";
            return (false, defaultCasHash, note);
        }

        var wireSha = Convert.ToHexStringLower(SHA256.HashData(rawBundleBytes));
        var grant = MintSkillGrant($"skill-{wireSha[..12]}-{now.ToUnixTimeMilliseconds()}", localBrain, peer, [MeshScopes.ShardReadWrite, MeshScopes.ShardRead], revocationEpoch, trustStore, now);
        var putUri = new Uri(endpointUri.AbsoluteUri.TrimEnd('/') + $"/mesh/v1/skills/{wireSha}", UriKind.Absolute);
        using var client = egress.Client(MeshPeerClient.DefaultEgressName);
        using var request = new HttpRequestMessage(HttpMethod.Put, putUri) { Content = new ReadOnlyMemoryContent(rawBundleBytes) };
        request.Headers.TryAddWithoutValidation(MeshHttpEndpoints.GrantHeaderName, MeshHttpEndpoints.EncodeGrantHeader(grant));
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(true);
        _ = response.EnsureSuccessStatusCode();
        return (true, wireSha, $"Uploaded {rawBundleBytes.LongLength} bytes directly via mTLS :7443 /mesh/v1/skills/{wireSha[..12]}.");
    }

    public static async Task<(MeshSharedSkillCard Card, bool DeliveredDirect, string? Note)> TryFetchOutOfBandAsync(
        BrainId localBrain, MeshPeerTarget[] peers, MeshSharedSkillCard normalizedCard,
        long revocationEpoch, DynamicMeshTrustStore? trustStore, IEgress? egress, DateTimeOffset now)
    {
        var sourcePeerId = normalizedCard.SourcePeerId?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(normalizedCard.BundleCasHash) || string.IsNullOrWhiteSpace(sourcePeerId) || trustStore is null || egress is null)
        {
            return (normalizedCard, false, null);
        }

        var peer = peers.FirstOrDefault(p => string.Equals(p.PeerId, sourcePeerId, StringComparison.OrdinalIgnoreCase));
        if (peer is null || !Uri.TryCreate(peer.EndpointUri, UriKind.Absolute, out var endpointUri)) { return (normalizedCard, false, null); }

        var fetched = await DownloadVerifiedFromPeerAsync(localBrain, peer, endpointUri, normalizedCard.BundleCasHash.Trim(), normalizedCard.Sha256, revocationEpoch, trustStore, egress, now);
        var updated = normalizedCard with { BundleJsonBase64 = Convert.ToBase64String(fetched), BundleSizeBytes = fetched.LongLength };
        var shortHash = normalizedCard.BundleCasHash[..Math.Min(12, normalizedCard.BundleCasHash.Length)];
        return (updated, true, $"Fetched & verified {fetched.LongLength} bytes from :7443 /mesh/v1/skills/{shortHash}.");
    }

    private static async Task<byte[]> DownloadVerifiedFromPeerAsync(
        BrainId localBrain, MeshPeerTarget peer, Uri endpointUri, string casHash, string bundleSha,
        long revocationEpoch, DynamicMeshTrustStore trustStore, IEgress egress, DateTimeOffset now)
    {
        var grant = MintSkillGrant($"skill-get-{now.ToUnixTimeMilliseconds()}", localBrain, peer, [MeshScopes.ShardRead], revocationEpoch, trustStore, now);
        var getUri = new Uri(endpointUri.AbsoluteUri.TrimEnd('/') + $"/mesh/v1/skills/{casHash}", UriKind.Absolute);
        using var client = egress.Client(MeshPeerClient.DefaultEgressName);
        using var request = new HttpRequestMessage(HttpMethod.Get, getUri);
        request.Headers.TryAddWithoutValidation(MeshHttpEndpoints.GrantHeaderName, MeshHttpEndpoints.EncodeGrantHeader(grant));
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(true);
        _ = response.EnsureSuccessStatusCode();
        var fetchedBytes = await response.Content.ReadAsByteArrayAsync().ConfigureAwait(true);
        MeshSkillBundleVerifier.VerifyDownloadedBundleBytes(fetchedBytes, casHash, bundleSha);
        return fetchedBytes;
    }

    private static PeerCapabilityGrant MintSkillGrant(
        string grantId, BrainId localBrain, MeshPeerTarget peer, string[] scopes, long revocationEpoch, DynamicMeshTrustStore trustStore, DateTimeOffset now)
    {
        using var localKey = trustStore.ExportLocalSigningKeyCopy();
        return CapabilityGrantVerifier.MintGrant(
            grantId, localBrain, localKey, peer.PeerId, Convert.FromBase64String(peer.PeerSigningSpkiBase64),
            scopes, Math.Max(peer.MaxStorageBytes, SkillBundle.MaxBundleBytes), Math.Max(60, peer.MaxRequestsPerMinute),
            now.AddMinutes(-1), now.AddMinutes(10), Math.Max(0, revocationEpoch));
    }

    public static MeshSharedSkillCard[] UpsertSharedCard(MeshSharedSkillCard[]? existing, MeshSharedSkillCard card)
    {
        var list = (existing ?? [])
            .Where(c => !(string.Equals(c.SkillId, card.SkillId, StringComparison.OrdinalIgnoreCase) && string.Equals(c.Sha256, card.Sha256, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        list.Add(card);
        return [.. list.OrderByDescending(static c => c.SharedAtUtc ?? DateTimeOffset.UnixEpoch)];
    }
}
