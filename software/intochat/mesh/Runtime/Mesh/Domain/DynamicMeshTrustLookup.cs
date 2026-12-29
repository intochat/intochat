using IntoChat.Sdk.Cloud.Mesh;
using System.Security.Cryptography;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Sdk.AI.Ino;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Tools.Diagnostics;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.Sandbox.Catalog;

namespace IntoChat.Software.Mesh.Runtime.Mesh.Domain;

internal sealed record BrainMeshTrustEntry(
    byte[]? LocalOwnerSpki,
    long RevocationEpoch,
    byte[][] PinnedPeerSpkis,
    Dictionary<string, byte[]> FriendIssuersByBrainId,
    MeshPeerTarget[] PeerTargets);

internal static class DynamicMeshTrustLookup
{
    public static List<byte[]> CollectPeerSpkis(
        byte[]? localOwnerSigningSpki,
        MeshStatusSnapshot mesh,
        IDictionary<string, MeshPeerTarget> outboundPeersById)
    {
        var peerSpkis = new List<byte[]>();
        if (localOwnerSigningSpki is { Length: > 0 })
        {
            BrainPublicKeyValidation.ValidateNistP256SigningKey(localOwnerSigningSpki);
            peerSpkis.Add((byte[])localOwnerSigningSpki.Clone());
        }

        outboundPeersById.Clear();
        foreach (var peer in mesh.Peers ?? [])
        {
            if (string.IsNullOrWhiteSpace(peer.PeerSigningSpkiBase64)) { continue; }
            var spki = Convert.FromBase64String(peer.PeerSigningSpkiBase64);
            BrainPublicKeyValidation.ValidateNistP256SigningKey(spki);
            peerSpkis.Add(spki);
            outboundPeersById[peer.PeerId] = peer;
        }

        return peerSpkis;
    }

    public static Dictionary<string, byte[]> CollectFriendIssuers(IReadOnlyList<Friend>? friends, List<byte[]> peerSpkis)
    {
        var friendIssuers = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        if (friends is null) { return friendIssuers; }
        foreach (var friend in friends)
        {
            if (friend.PublicKeys?.SigningKey is not { Length: > 0 } fSpki) { continue; }
            BrainPublicKeyValidation.ValidateNistP256SigningKey(fSpki);
            peerSpkis.Add((byte[])fSpki.Clone());
            if (!string.IsNullOrWhiteSpace(friend.Brain.Value)) { friendIssuers[friend.Brain.Value] = (byte[])fSpki.Clone(); }
        }

        return friendIssuers;
    }

    public static bool MatchesAnyPeerSpki(IEnumerable<BrainMeshTrustEntry> entries, ReadOnlySpan<byte> candidateSpki)
    {
        foreach (var entry in entries)
        {
            foreach (var pinned in entry.PinnedPeerSpkis)
            {
                if (CryptographicOperations.FixedTimeEquals(candidateSpki, pinned)) { return true; }
            }
        }

        return false;
    }

    public static bool IsFriendOrPeerIssuer(IEnumerable<BrainMeshTrustEntry> entries, string issuerBrainId, ReadOnlySpan<byte> issuerSpki)
    {
        foreach (var entry in entries)
        {
            if (entry.FriendIssuersByBrainId.TryGetValue(issuerBrainId, out var friendSpki)
                && CryptographicOperations.FixedTimeEquals(issuerSpki, friendSpki))
            {
                return true;
            }

            if (MatchesEntryPeerIssuer(entry.PeerTargets, issuerBrainId, issuerSpki)) { return true; }
        }

        return false;
    }

    private static bool MatchesEntryPeerIssuer(MeshPeerTarget[] peers, string issuerBrainId, ReadOnlySpan<byte> issuerSpki)
    {
        foreach (var peer in peers)
        {
            if (string.Equals(peer.PeerId, issuerBrainId, StringComparison.Ordinal)
                && !string.IsNullOrWhiteSpace(peer.PeerSigningSpkiBase64)
                && CryptographicOperations.FixedTimeEquals(issuerSpki, Convert.FromBase64String(peer.PeerSigningSpkiBase64)))
            {
                return true;
            }
        }

        return false;
    }
}
