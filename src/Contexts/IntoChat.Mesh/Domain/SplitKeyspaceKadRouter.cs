using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using DigitalBrain;
using DigitalBrain.Capabilities.Mesh;

namespace IntoChat.Mesh.Domain;

public enum KadKeyspace
{
    PublicDht = 0,
    PrivateRendezvous = 1,
}

public sealed record KadPeerContact(
    BrainId BrainId,
    string DeviceId,
    byte[] NodeId32,
    string EndpointUri,
    DateTimeOffset LastSeenUtc);

public sealed class SplitKeyspaceKadRouter
{
    private const int NodeIdBytes = 32;
    private const int BucketCount = NodeIdBytes * 8;
    private static readonly byte[] RendezvousDomainPrefix = Encoding.UTF8.GetBytes("intochat:kad:private-rendezvous:v1:");

    private readonly Lock _gate = new();
    private readonly byte[] _localNodeId32;
    private readonly int _kBucketSize;
    private readonly List<KadPeerContact>[] _publicBuckets = CreateBuckets();
    private readonly List<KadPeerContact>[] _privateBuckets = CreateBuckets();
    private readonly Dictionary<ShardCid, HashSet<string>> _publicCidProviders = [];
    private readonly Dictionary<string, HashSet<string>> _privateRendezvousProviders = new(StringComparer.Ordinal);

    public SplitKeyspaceKadRouter(byte[] localNodeId32, int kBucketSize = 20)
    {
        ArgumentNullException.ThrowIfNull(localNodeId32);
        if (localNodeId32.Length != NodeIdBytes)
        {
            throw new ArgumentException("Local node ID must be exactly 32 bytes.", nameof(localNodeId32));
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(kBucketSize);
        _localNodeId32 = [.. localNodeId32];
        _kBucketSize = kBucketSize;
    }

    public static byte[] ComputePrivateRendezvousKey(ReadOnlySpan<byte> pairwiseSharedSecret, long epochNumber)
    {
        if (pairwiseSharedSecret.Length < 16)
        {
            throw new ArgumentException("Pairwise shared secret must be at least 16 bytes.", nameof(pairwiseSharedSecret));
        }

        Span<byte> message = stackalloc byte[RendezvousDomainPrefix.Length + sizeof(long)];
        RendezvousDomainPrefix.CopyTo(message);
        BinaryPrimitives.WriteInt64BigEndian(message[RendezvousDomainPrefix.Length..], epochNumber);
        return HMACSHA256.HashData(pairwiseSharedSecret, message);
    }

    public void UpsertContact(KadKeyspace keyspace, KadPeerContact contact)
    {
        ArgumentNullException.ThrowIfNull(contact);
        if (contact.NodeId32.Length != NodeIdBytes)
        {
            throw new ArgumentException("Contact node ID must be exactly 32 bytes.", nameof(contact));
        }

        var bucketIndex = ComputeBucketIndex(_localNodeId32, contact.NodeId32);
        lock (_gate)
        {
            var bucket = GetBuckets(keyspace)[bucketIndex];
            var existingIdx = bucket.FindIndex(c => c.NodeId32.AsSpan().SequenceEqual(contact.NodeId32));
            if (existingIdx >= 0)
            {
                bucket.RemoveAt(existingIdx);
            }
            else if (bucket.Count >= _kBucketSize)
            {
                bucket.RemoveAt(0);
            }

            bucket.Add(contact);
        }
    }

    public IReadOnlyList<KadPeerContact> FindClosestPeers(KadKeyspace keyspace, ReadOnlySpan<byte> targetId32, int count)
    {
        if (targetId32.Length != NodeIdBytes)
        {
            throw new ArgumentException("Target ID must be exactly 32 bytes.", nameof(targetId32));
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        var targetCopy = targetId32.ToArray();
        List<KadPeerContact> candidates = [];
        lock (_gate)
        {
            foreach (var bucket in GetBuckets(keyspace))
            {
                candidates.AddRange(bucket);
            }
        }

        candidates.Sort((a, b) => CompareXorDistance(a.NodeId32, b.NodeId32, targetCopy));
        return candidates.Count <= count ? candidates : candidates.GetRange(0, count);
    }

    public void PublishPublicKnowledgePack(ShardCid cid, ShardProtectionMode protectionMode, string providerEndpoint)
    {
        if (protectionMode != ShardProtectionMode.PublicSignedV1)
        {
            throw new InvalidOperationException("Only PublicSignedV1 knowledge packs may be published to the Public DHT.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(providerEndpoint);
        lock (_gate)
        {
            if (!_publicCidProviders.TryGetValue(cid, out var providers))
            {
                providers = new HashSet<string>(StringComparer.Ordinal);
                _publicCidProviders[cid] = providers;
            }

            _ = providers.Add(providerEndpoint);
        }
    }

    public IReadOnlyList<string> LookupPublicKnowledgePack(ShardCid cid)
    {
        lock (_gate)
        {
            return _publicCidProviders.TryGetValue(cid, out var providers) ? [.. providers] : [];
        }
    }

    public void AnnouncePrivateRendezvous(ReadOnlySpan<byte> blindedEpochHash32, string providerEndpoint)
    {
        if (blindedEpochHash32.Length != NodeIdBytes)
        {
            throw new ArgumentException("Blinded epoch hash must be exactly 32 bytes.", nameof(blindedEpochHash32));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(providerEndpoint);
        var key = Convert.ToHexStringLower(blindedEpochHash32);
        lock (_gate)
        {
            if (!_privateRendezvousProviders.TryGetValue(key, out var providers))
            {
                providers = new HashSet<string>(StringComparer.Ordinal);
                _privateRendezvousProviders[key] = providers;
            }

            _ = providers.Add(providerEndpoint);
        }
    }

    public IReadOnlyList<string> LookupPrivateRendezvous(ReadOnlySpan<byte> blindedEpochHash32)
    {
        if (blindedEpochHash32.Length != NodeIdBytes)
        {
            throw new ArgumentException("Blinded epoch hash must be exactly 32 bytes.", nameof(blindedEpochHash32));
        }

        var key = Convert.ToHexStringLower(blindedEpochHash32);
        lock (_gate)
        {
            return _privateRendezvousProviders.TryGetValue(key, out var providers) ? [.. providers] : [];
        }
    }

    private List<KadPeerContact>[] GetBuckets(KadKeyspace keyspace) => keyspace switch
    {
        KadKeyspace.PublicDht => _publicBuckets,
        KadKeyspace.PrivateRendezvous => _privateBuckets,
        _ => throw new ArgumentOutOfRangeException(nameof(keyspace)),
    };

    private static List<KadPeerContact>[] CreateBuckets()
    {
        var buckets = new List<KadPeerContact>[BucketCount];
        for (var i = 0; i < BucketCount; i++)
        {
            buckets[i] = [];
        }

        return buckets;
    }

    private static int ComputeBucketIndex(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b)
    {
        for (var i = 0; i < NodeIdBytes; i++)
        {
            var xor = (byte)(a[i] ^ b[i]);
            if (xor != 0)
            {
                var leadingZeros = BitOperations.LeadingZeroCount(xor) - 24;
                return BucketCount - 1 - ((i * 8) + leadingZeros);
            }
        }

        return 0;
    }

    private static int CompareXorDistance(byte[] a, byte[] b, byte[] target)
    {
        for (var i = 0; i < NodeIdBytes; i++)
        {
            var da = (byte)(a[i] ^ target[i]);
            var db = (byte)(b[i] ^ target[i]);
            if (da != db)
            {
                return da.CompareTo(db);
            }
        }

        return 0;
    }
}
