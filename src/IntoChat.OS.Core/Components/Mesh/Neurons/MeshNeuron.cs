using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Capabilities.Mesh;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Http.Mesh;
using DigitalBrain.State;
using IntoChat.Mesh.Domain;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Installations;
using Microsoft.Extensions.Logging;

namespace IntoChat.Mesh;

[ExportableState]
internal sealed record MeshNeuronState(
    long RevocationEpoch,
    long LastReplicatedSequence,
    MeshPeerTarget[] Peers,
    MeshSharedSkillCard[]? SharedSkills = null)
{
    public MeshNeuronState() : this(0, 0, [], [])
    {
    }
}

[Neuron(MeshModule.ManifestName)]
internal sealed partial class MeshNeuron(
    ILogger<MeshNeuron> logger,
    DynamicMeshTrustStore? trustStore = null,
    UserspaceWireGuardTunnelSupervisor? tunnelSupervisor = null,
    IEgress? egress = null,
    TimeProvider? clock = null) : Neuron<MeshNeuronState>, IMesh
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly ILogger _logger = logger;

    protected override Task OnActivate(CancellationToken cancellationToken)
    {
        SyncTrustStore(State);
        return Task.CompletedTask;
    }

    public Task<MeshStatusSnapshot> Status()
    {
        SyncTrustStore(State);
        return Task.FromResult(ToSnapshot(State));
    }

    public async Task<MeshStatusSnapshot> RegisterPeer(MeshPeerTarget peer)
    {
        RequireOwnerOrModule();
        ArgumentNullException.ThrowIfNull(peer);
        ArgumentException.ThrowIfNullOrWhiteSpace(peer.PeerId);
        if (!Uri.TryCreate(peer.EndpointUri, UriKind.Absolute, out var uri)
            || !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Mesh peer EndpointUri must be an absolute https:// URI.", nameof(peer));
        }

        var nextPeers = State.Peers
            .Where(existing => !string.Equals(existing.PeerId, peer.PeerId, StringComparison.Ordinal))
            .Append(peer)
            .ToArray();
        var next = State with { Peers = nextPeers };
        await Save(next, new MeshPeerRegistered(peer.PeerId));
        SyncTrustStore(next);
        return ToSnapshot(next);
    }

    public async Task<MeshStatusSnapshot> RevokePeer(string peerId)
    {
        RequireOwnerOrModule();
        ArgumentException.ThrowIfNullOrWhiteSpace(peerId);
        var nextPeers = State.Peers
            .Where(existing => !string.Equals(existing.PeerId, peerId, StringComparison.Ordinal))
            .ToArray();
        if (nextPeers.Length == State.Peers.Length)
        {
            return ToSnapshot(State);
        }

        var next = State with { RevocationEpoch = State.RevocationEpoch + 1, Peers = nextPeers };
        await Save(next, new MeshPeerRevoked(peerId, next.RevocationEpoch));
        SyncTrustStore(next);
        return ToSnapshot(next);
    }

    public async Task<long> BumpRevocationEpoch()
    {
        RequireOwnerOrModule();
        var next = State with { RevocationEpoch = State.RevocationEpoch + 1 };
        await Save(next, new MeshPeerRevoked("*", next.RevocationEpoch));
        SyncTrustStore(next);
        return next.RevocationEpoch;
    }

    public async Task RecordReplication(long sequence)
    {
        RequireOwnerOrModule();
        if (sequence > State.LastReplicatedSequence)
        {
            var next = State with { LastReplicatedSequence = sequence };
            await Save(next, new MeshBrainReplicated("self", sequence, 0, 0));
            SyncTrustStore(next);
        }
    }

    public Task<MeshSharedSkillCard[]> ListSharedSkills()
        => Task.FromResult(State.SharedSkills ?? []);

    public async Task<MeshSharedSkillReceipt> ShareSkillToPeer(string peerId, MeshSharedSkillCard card)
    {
        RequireOwnerOrModule();
        ArgumentException.ThrowIfNullOrWhiteSpace(peerId);
        ArgumentNullException.ThrowIfNull(card);

        var (normalizedCard, rawBundleBytes) = ValidateSharedSkillCard(card);
        if (rawBundleBytes is null or { Length: 0 })
        {
            throw new InvalidOperationException(
                $"Cannot share skill '{normalizedCard.SkillId}' without a verifiable signed bundle payload.");
        }

        var normalizedPeerId = peerId.Trim();
        var peer = State.Peers.FirstOrDefault(p => string.Equals(p.PeerId, normalizedPeerId, StringComparison.OrdinalIgnoreCase));

        var deliveredDirect = false;
        string? note = null;
        var casHash = normalizedCard.BundleCasHash;

        if (peer is not null
            && rawBundleBytes is { Length: > 0 }
            && trustStore is not null
            && egress is not null
            && Uri.TryCreate(peer.EndpointUri, UriKind.Absolute, out var endpointUri))
        {
            var wireSha = Convert.ToHexStringLower(SHA256.HashData(rawBundleBytes));
            casHash = wireSha;
            var now = _clock.GetUtcNow();
            using var localKey = trustStore.ExportLocalSigningKeyCopy();
            var subjectSpki = Convert.FromBase64String(peer.PeerSigningSpkiBase64);
            var grant = CapabilityGrantVerifier.MintGrant(
                grantId: $"skill-{wireSha[..12]}-{now.ToUnixTimeMilliseconds()}",
                issuerBrainId: Id.Brain,
                issuerSigningKey: localKey,
                subjectPeerId: peer.PeerId,
                subjectPublicKeySpki: subjectSpki,
                allowedScopes: [MeshScopes.ShardReadWrite, MeshScopes.ShardRead],
                maxStorageBytes: Math.Max(peer.MaxStorageBytes, SkillBundle.MaxBundleBytes),
                maxRequestsPerMinute: Math.Max(60, peer.MaxRequestsPerMinute),
                issuedAtUtc: now.AddMinutes(-1),
                expiresAtUtc: now.AddMinutes(10),
                revocationEpoch: Math.Max(0, State.RevocationEpoch));

            var putUri = new Uri(endpointUri.AbsoluteUri.TrimEnd('/') + $"/mesh/v1/skills/{wireSha}", UriKind.Absolute);
            using var client = egress.Client(MeshPeerClient.DefaultEgressName);
            using var request = new HttpRequestMessage(HttpMethod.Put, putUri);
            request.Headers.TryAddWithoutValidation(MeshHttpEndpoints.GrantHeaderName, MeshHttpEndpoints.EncodeGrantHeader(grant));
            request.Content = new ReadOnlyMemoryContent(rawBundleBytes);
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(true);
            response.EnsureSuccessStatusCode();
            deliveredDirect = true;
            note = $"Uploaded {rawBundleBytes.LongLength} bytes directly via mTLS :7443 /mesh/v1/skills/{wireSha[..12]}.";
        }
        else
        {
            note = peer is null
                ? "Verified skill card recorded locally; peer target not registered for direct :7443 push."
                : "Verified skill card recorded locally for relay delivery.";
        }

        var sharedAt = normalizedCard.SharedAtUtc ?? _clock.GetUtcNow();
        var storedCard = normalizedCard with
        {
            SourcePeerId = string.IsNullOrWhiteSpace(normalizedCard.SourcePeerId) ? Id.Brain.Value : normalizedCard.SourcePeerId,
            BundleCasHash = casHash,
            SharedAtUtc = sharedAt,
        };

        var nextSequence = State.LastReplicatedSequence + 1;
        var nextCards = UpsertSharedCard(State.SharedSkills, storedCard);
        var nextState = State with
        {
            LastReplicatedSequence = nextSequence,
            SharedSkills = nextCards,
        };

        await Save(nextState, new MeshSkillShared(normalizedPeerId, storedCard.SkillId, storedCard.Sha256));
        SyncTrustStore(nextState);

        return new MeshSharedSkillReceipt(
            PeerId: normalizedPeerId,
            SkillId: storedCard.SkillId,
            Sha256: storedCard.Sha256,
            DeliveredDirect: deliveredDirect,
            Sequence: nextSequence,
            SharedAtUtc: sharedAt,
            Note: note);
    }

    public async Task<MeshSharedSkillReceipt> ReceiveSharedSkill(MeshSharedSkillCard card)
    {
        RequireOwnerOrModule();
        ArgumentNullException.ThrowIfNull(card);

        var (normalizedCard, rawBundleBytes) = ValidateSharedSkillCard(card);
        var sourcePeerId = normalizedCard.SourcePeerId?.Trim() ?? string.Empty;
        var deliveredDirect = false;
        var verifiedPayload = rawBundleBytes is { Length: > 0 };
        string? note = null;

        // If bundle payload was pushed out-of-band to :7443 /mesh/v1/skills/{casHash}, fetch and verify both SHA-256 hashes, Ed25519 signature, and privacy/safety.
        if (rawBundleBytes is null
            && !string.IsNullOrWhiteSpace(normalizedCard.BundleCasHash)
            && !string.IsNullOrWhiteSpace(sourcePeerId)
            && trustStore is not null
            && egress is not null)
        {
            var peer = State.Peers.FirstOrDefault(p => string.Equals(p.PeerId, sourcePeerId, StringComparison.OrdinalIgnoreCase));
            if (peer is not null && Uri.TryCreate(peer.EndpointUri, UriKind.Absolute, out var endpointUri))
            {
                var now = _clock.GetUtcNow();
                using var localKey = trustStore.ExportLocalSigningKeyCopy();
                var subjectSpki = Convert.FromBase64String(peer.PeerSigningSpkiBase64);
                var grant = CapabilityGrantVerifier.MintGrant(
                    grantId: $"skill-get-{now.ToUnixTimeMilliseconds()}",
                    issuerBrainId: Id.Brain,
                    issuerSigningKey: localKey,
                    subjectPeerId: peer.PeerId,
                    subjectPublicKeySpki: subjectSpki,
                    allowedScopes: [MeshScopes.ShardRead],
                    maxStorageBytes: Math.Max(peer.MaxStorageBytes, SkillBundle.MaxBundleBytes),
                    maxRequestsPerMinute: Math.Max(60, peer.MaxRequestsPerMinute),
                    issuedAtUtc: now.AddMinutes(-1),
                    expiresAtUtc: now.AddMinutes(10),
                    revocationEpoch: Math.Max(0, State.RevocationEpoch));

                var getUri = new Uri(endpointUri.AbsoluteUri.TrimEnd('/') + $"/mesh/v1/skills/{normalizedCard.BundleCasHash.Trim()}", UriKind.Absolute);
                using var client = egress.Client(MeshPeerClient.DefaultEgressName);
                using var request = new HttpRequestMessage(HttpMethod.Get, getUri);
                request.Headers.TryAddWithoutValidation(MeshHttpEndpoints.GrantHeaderName, MeshHttpEndpoints.EncodeGrantHeader(grant));
                using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(true);
                response.EnsureSuccessStatusCode();
                var fetchedBytes = await response.Content.ReadAsByteArrayAsync().ConfigureAwait(true);
                VerifyDownloadedBundleBytes(fetchedBytes, normalizedCard.BundleCasHash, normalizedCard.Sha256);
                normalizedCard = normalizedCard with
                {
                    BundleJsonBase64 = Convert.ToBase64String(fetchedBytes),
                    BundleSizeBytes = fetchedBytes.LongLength,
                };
                deliveredDirect = true;
                verifiedPayload = true;
                note = $"Fetched & verified {fetchedBytes.LongLength} bytes from :7443 /mesh/v1/skills/{normalizedCard.BundleCasHash[..Math.Min(12, normalizedCard.BundleCasHash.Length)]}.";
            }
        }

        if (!verifiedPayload)
        {
            throw new InvalidOperationException(
                $"Cannot accept shared skill '{normalizedCard.SkillId}' without a verifiable signed bundle payload (inline or downloaded from :7443 /mesh/v1/skills/{{sha256}}).");
        }

        var sharedAt = normalizedCard.SharedAtUtc ?? _clock.GetUtcNow();
        var storedCard = normalizedCard with { SharedAtUtc = sharedAt };
        var nextSequence = State.LastReplicatedSequence + 1;
        var nextCards = UpsertSharedCard(State.SharedSkills, storedCard);
        var nextState = State with
        {
            LastReplicatedSequence = nextSequence,
            SharedSkills = nextCards,
        };

        await Save(nextState, new MeshSkillShared(sourcePeerId, storedCard.SkillId, storedCard.Sha256));
        SyncTrustStore(nextState);
        Log_Shared_skill_received(_logger, storedCard.SkillId, storedCard.Sha256, sourcePeerId);

        return new MeshSharedSkillReceipt(
            PeerId: sourcePeerId,
            SkillId: storedCard.SkillId,
            Sha256: storedCard.Sha256,
            DeliveredDirect: deliveredDirect,
            Sequence: nextSequence,
            SharedAtUtc: sharedAt,
            Note: note ?? "Verified shared skill card stored cleanly.");
    }

    private static (MeshSharedSkillCard Card, byte[]? RawBytes) ValidateSharedSkillCard(MeshSharedSkillCard card)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(card.SkillId);
        ArgumentException.ThrowIfNullOrWhiteSpace(card.Sha256);

        if (card.BundleSizeBytes < 0 || card.BundleSizeBytes > SkillBundle.MaxBundleBytes)
        {
            throw new InvalidDataException($"Shared skill '{card.SkillId}' exceeds the {SkillBundle.MaxBundleBytes}-byte (20 MiB) limit ({card.BundleSizeBytes} bytes).");
        }

        if (string.IsNullOrWhiteSpace(card.BundleJsonBase64))
        {
            return (card, null);
        }

        byte[] rawBytes;
        try
        {
            rawBytes = Convert.FromBase64String(card.BundleJsonBase64);
        }
        catch (FormatException ex)
        {
            throw new InvalidDataException($"Shared skill '{card.SkillId}' carries invalid Base64 bundle JSON: {ex.Message}", ex);
        }

        if (rawBytes.LongLength > SkillBundle.MaxBundleBytes)
        {
            throw new InvalidDataException($"Shared skill '{card.SkillId}' decoded bundle exceeds 20 MiB ({rawBytes.LongLength} bytes).");
        }

        VerifyDownloadedBundleBytes(rawBytes, expectedCasSha256: null, expectedBundleSha256: card.Sha256);
        var wireSha = Convert.ToHexStringLower(SHA256.HashData(rawBytes));
        var normalized = string.IsNullOrWhiteSpace(card.BundleCasHash)
            ? card with { BundleCasHash = wireSha, BundleSizeBytes = rawBytes.LongLength }
            : card with { BundleSizeBytes = rawBytes.LongLength };
        return (normalized, rawBytes);
    }

    private static void VerifyDownloadedBundleBytes(byte[] rawBytes, string? expectedCasSha256, string expectedBundleSha256)
    {
        if (rawBytes.LongLength == 0 || rawBytes.LongLength > SkillBundle.MaxBundleBytes)
        {
            throw new InvalidDataException($"Skill bundle payload length {rawBytes.LongLength} violates (0, 20 MiB].");
        }

        if (!string.IsNullOrWhiteSpace(expectedCasSha256))
        {
            var actualWireSha = Convert.ToHexStringLower(SHA256.HashData(rawBytes));
            if (!string.Equals(actualWireSha, expectedCasSha256.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"Skill CAS wire SHA-256 mismatch: expected '{expectedCasSha256}', got '{actualWireSha}'.");
            }
        }

        var bundle = JsonSerializer.Deserialize(rawBytes, MarketplaceContractsJson.Default.SkillBundle)
            ?? throw new InvalidDataException("Shared skill bundle JSON deserialized to null.");

        if (bundle.Manifest is null)
        {
            throw new InvalidDataException("Shared skill bundle manifest is missing.");
        }

        var computed = SkillBundle.ComputeDigest(
            bundle.Manifest,
            bundle.CompiledHeads,
            bundle.WeightBlobs,
            bundle.Expertise,
            bundle.Scripts,
            bundle.FeatureFiles,
            bundle.OwnerRules);

        if (!string.Equals(computed, expectedBundleSha256.Trim(), StringComparison.OrdinalIgnoreCase)
            || !string.Equals(bundle.Sha256, expectedBundleSha256.Trim(), StringComparison.OrdinalIgnoreCase)
            || !string.Equals(bundle.Manifest.Sha256, expectedBundleSha256.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"Skill bundle digest mismatch: expected '{expectedBundleSha256}', computed '{computed}'.");
        }

        if (!SkillBundleSigning.VerifyBundleSignature(bundle, out var sigError))
        {
            throw new InvalidOperationException(
                $"Shared skill '{bundle.Manifest.SkillId}' failed signature verification: {sigError}");
        }

        var safetyScan = BundlePrivacyAndSafetyScanner.Scan(
            bundle,
            compiledPeBlobs: null,
            requireSigned: true,
            requireFeatureFiles: false);
        if (!safetyScan.Passed)
        {
            throw new InvalidOperationException(
                $"Shared skill '{bundle.Manifest.SkillId}' failed privacy/safety verification: {string.Join("; ", safetyScan.Findings)}");
        }
    }

    private static MeshSharedSkillCard[] UpsertSharedCard(MeshSharedSkillCard[]? existing, MeshSharedSkillCard card)
    {
        var list = (existing ?? [])
            .Where(c => !(string.Equals(c.SkillId, card.SkillId, StringComparison.OrdinalIgnoreCase)
                && string.Equals(c.Sha256, card.Sha256, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        list.Add(card);
        return [.. list.OrderByDescending(static c => c.SharedAtUtc ?? DateTimeOffset.UnixEpoch)];
    }

    private void SyncTrustStore(MeshNeuronState state)
    {
        if (trustStore is not null && !Id.Brain.IsSystem && !string.IsNullOrWhiteSpace(Id.Brain.Value))
        {
            trustStore.UpdateMeshStateOnly(Id.Brain, ToSnapshot(state));
        }

        if (tunnelSupervisor is not null && !Id.Brain.IsSystem)
        {
            _ = tunnelSupervisor.ReconcilePeersAsync(state.Peers, probeStun: false);
        }
    }

    private void RequireOwnerOrModule()
    {
        var caller = Context.Caller;
        if (caller is null)
        {
            throw new UnauthorizedAccessException("Mesh mutations require an authenticated owner or module caller.");
        }

        if (caller.Actor is Actor.Kernel or Actor.Module { Id: MeshModule.ManifestName })
        {
            return;
        }

        if (!caller.IsOwnerPresent || caller.Brain != Id.Brain)
        {
            throw new UnauthorizedAccessException("Only the present brain owner may mutate Mesh peer trust or revocation epochs.");
        }
    }

    private static MeshStatusSnapshot ToSnapshot(MeshNeuronState state)
        => new(state.RevocationEpoch, state.Peers, state.LastReplicatedSequence);

    [LoggerMessage(Level = LogLevel.Information, Message = "Verified and stored shared skill '{SkillId}' ({Sha256}) from peer '{SourcePeerId}'.")]
    private static partial void Log_Shared_skill_received(ILogger logger, string skillId, string sha256, string sourcePeerId);
}
