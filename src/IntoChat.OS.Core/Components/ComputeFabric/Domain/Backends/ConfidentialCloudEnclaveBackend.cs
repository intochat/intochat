using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using DigitalBrain.Capabilities.Compute;
using DigitalBrain.Capabilities.Mesh;
using DigitalBrain.Runtime.Http.Mesh;
using IntoChat.ComputeFabric.Domain.Attestation;
using IntoChat.OS.Modules.Devices;

namespace IntoChat.ComputeFabric.Domain.Backends;

public sealed record EnclavePeerTarget(
    Uri EnclaveEndpoint,
    PeerCapabilityGrant Grant,
    byte[] ObservedTlsPeerSpki);

/// <summary>
/// Tier-2 Operator-Blind Confidential Cloud TEE backend (#976, #979, #980):
/// <list type="bullet">
/// <item>Issues a fresh 32-byte random nonce to <c>POST /mesh/v1/attestation/quote</c> and verifies <see cref="DualSiliconAttestationVerifier"/> (<c>AMD SEV-SNP</c> or <c>Intel TDX</c> + <c>NVIDIA H200/B200 CC</c> bound to <see cref="EnclavePeerTarget.ObservedTlsPeerSpki"/>) BEFORE serializing or transmitting 1 byte of user prompt!</item>
/// <item>Caches the verified session strictly for that pinned TLS peer SPKI for at most 15 minutes (re-attesting immediately on SPKI key rotation or TTL expiry).</item>
/// <item>Records exact <c>input</c> and <c>output</c> <c>mtok</c> rows via <see cref="ICostMeter"/> (<see cref="CostKind.Model"/>) with zero plaintext logging.</item>
/// </list>
/// </summary>
public sealed class ConfidentialCloudEnclaveBackend : IComputeBackend
{
    public static readonly TimeSpan DefaultAttestationCacheTtl = TimeSpan.FromMinutes(15);

    private readonly MeshPeerClient _peerClient;
    private readonly DualSiliconAttestationVerifier _verifier;
    private readonly IReadOnlySet<string> _trustedLaunchMeasurementsHex;
    private readonly Func<CancellationToken, ValueTask<EnclavePeerTarget?>> _resolveEnclaveTarget;
    private readonly ICostMeter? _costMeter;
    private readonly Funding _funding;
    private readonly TimeProvider _clock;
    private readonly TimeSpan _cacheTtl;
    private readonly ConcurrentDictionary<string, VerifiedEnclaveAttestationReceipt> _spkiSessionCache = new(StringComparer.Ordinal);

    private volatile VerifiedEnclaveAttestationReceipt? _lastVerifiedReceipt;

    public ConfidentialCloudEnclaveBackend(
        MeshPeerClient peerClient,
        DualSiliconAttestationVerifier verifier,
        IReadOnlySet<string> trustedLaunchMeasurementsHex,
        Func<CancellationToken, ValueTask<EnclavePeerTarget?>> resolveEnclaveTarget,
        ICostMeter? costMeter = null,
        Funding funding = default,
        TimeProvider? clock = null,
        TimeSpan? attestationCacheTtl = null)
    {
        _peerClient = peerClient ?? throw new ArgumentNullException(nameof(peerClient));
        _verifier = verifier ?? throw new ArgumentNullException(nameof(verifier));
        _trustedLaunchMeasurementsHex = trustedLaunchMeasurementsHex ?? throw new ArgumentNullException(nameof(trustedLaunchMeasurementsHex));
        _resolveEnclaveTarget = resolveEnclaveTarget ?? throw new ArgumentNullException(nameof(resolveEnclaveTarget));
        _costMeter = costMeter;
        _funding = funding;
        _clock = clock ?? TimeProvider.System;
        _cacheTtl = attestationCacheTtl ?? DefaultAttestationCacheTtl;
    }

    public ComputeBackendKind Kind => ComputeBackendKind.CloudEnclave;

    public VerifiedEnclaveAttestationReceipt? LastVerifiedReceipt => _lastVerifiedReceipt;

    public async ValueTask<ComputeBackendHealth> ProbeAsync(CancellationToken ct = default)
    {
        var target = await _resolveEnclaveTarget(ct).ConfigureAwait(false);
        if (target is null)
        {
            return new ComputeBackendHealth(Kind, Reachable: false, "tee://unconfigured", [], "No Confidential Cloud enclave configured.");
        }

        return new ComputeBackendHealth(
            Kind,
            Reachable: true,
            target.EnclaveEndpoint.AbsoluteUri,
            ["confidential-llama-3.3-70b-h200", "confidential-qwen3-coder-b200"]);
    }

    public async Task<VerifiedEnclaveAttestationReceipt> EnsureAttestedSessionOrThrowAsync(
        EnclavePeerTarget target,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (target.ObservedTlsPeerSpki is not { Length: > 0 })
        {
            throw new CryptographicException("Confidential Cloud enclave TLS connection did not present a verifiable server SPKI.");
        }

        var spkiHashHex = Convert.ToHexStringLower(SHA256.HashData(target.ObservedTlsPeerSpki));
        var now = _clock.GetUtcNow();
        if (_spkiSessionCache.TryGetValue(spkiHashHex, out var cached)
            && now - cached.VerifiedAtUtc < _cacheTtl)
        {
            return cached;
        }

        var nonce32 = RandomNumberGenerator.GetBytes(32);
        var bundle = await _peerClient.GetAttestationQuoteAsync(
            target.EnclaveEndpoint,
            target.Grant,
            new ConfidentialAttestationChallenge(nonce32),
            ct).ConfigureAwait(false);

        var verification = _verifier.Verify(bundle, nonce32, target.ObservedTlsPeerSpki, _trustedLaunchMeasurementsHex);
        if (!verification.IsValid)
        {
            _spkiSessionCache.TryRemove(spkiHashHex, out _);
            throw new CryptographicException(
                $"Confidential Cloud TEE pre-flight attestation FAILED CLOSED (0 prompt bytes sent): {verification.FailureReason}");
        }

        var summaryJson =
            $"{{\"cpuTee\":\"{verification.CpuTeeKind}\",\"gpuTee\":\"{verification.GpuTeeKind}\"," +
            $"\"launchDigest\":\"{verification.LaunchMeasurementHex}\",\"dmVerityRoot\":\"{verification.DmVerityRootHash}\"," +
            $"\"boundSpkiSha256\":\"{spkiHashHex}\",\"verifiedUtc\":\"{verification.VerifiedAtUtc:O}\"}}";

        var receipt = new VerifiedEnclaveAttestationReceipt(
            CpuTeeKind: verification.CpuTeeKind,
            GpuTeeKind: verification.GpuTeeKind,
            LaunchMeasurementHex: verification.LaunchMeasurementHex ?? string.Empty,
            DmVerityRootHash: verification.DmVerityRootHash ?? string.Empty,
            BoundSpkiSha256Hex: spkiHashHex,
            VerifiedAtUtc: verification.VerifiedAtUtc,
            RawQuoteSummaryJson: summaryJson);

        _spkiSessionCache[spkiHashHex] = receipt;
        _lastVerifiedReceipt = receipt;
        return receipt;
    }

    public async Task<ComputeExecutionResult> ExecuteAsync(ComputeWorkItem item, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        var target = await _resolveEnclaveTarget(ct).ConfigureAwait(false)
            ?? throw new DeviceUnavailableException("No Confidential Cloud enclave endpoint is configured.");

        // HARD SECURITY INVARIANT: Verify hardware silicon attestation BEFORE constructing or serializing MeshComputeRequest!
        _ = await EnsureAttestedSessionOrThrowAsync(target, ct).ConfigureAwait(false);

        var request = new MeshComputeRequest(
            RequestId: item.RequestId,
            Scope: item.Scope,
            ModelHint: item.ModelId,
            Inputs: item.Inputs,
            MaxTokens: Math.Clamp(item.MaxTokens, 1, 4096));

        var reply = await _peerClient.ExecuteComputeAsync(target.EnclaveEndpoint, target.Grant, request, ct).ConfigureAwait(false);
        var promptTokens = reply.PromptTokens ?? 0;
        var completionTokens = reply.CompletionTokens ?? Math.Max(0, reply.TokensUsed - promptTokens);

        await RecordEnclaveTokenMeteringAsync(item.ModelId, item.RequestId, promptTokens, completionTokens, ct).ConfigureAwait(false);

        return new ComputeExecutionResult(
            RequestId: reply.RequestId,
            ExecutedBy: Kind,
            OutputText: reply.OutputText,
            Embeddings: reply.Embeddings,
            PromptTokens: promptTokens,
            CompletionTokens: completionTokens);
    }

    public async IAsyncEnumerable<string> StreamTextAsync(
        ComputeWorkItem item,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        var target = await _resolveEnclaveTarget(ct).ConfigureAwait(false)
            ?? throw new DeviceUnavailableException("No Confidential Cloud enclave endpoint is configured.");

        // HARD SECURITY INVARIANT: Verify hardware silicon attestation BEFORE streaming 1 byte of prompt!
        _ = await EnsureAttestedSessionOrThrowAsync(target, ct).ConfigureAwait(false);

        var request = new MeshComputeRequest(
            RequestId: item.RequestId,
            Scope: MeshScopes.ComputeLlm,
            ModelHint: item.ModelId,
            Inputs: item.Inputs,
            MaxTokens: Math.Clamp(item.MaxTokens, 1, 4096));

        var promptTokens = 0;
        var completionTokens = 0;
        try
        {
            await foreach (var delta in _peerClient.StreamComputeAsync(target.EnclaveEndpoint, target.Grant, request, ct).ConfigureAwait(false))
            {
                if (delta.PromptTokens is { } pt) { promptTokens = pt; }
                if (delta.CompletionTokens is { } cpt) { completionTokens = cpt; }

                if (!string.IsNullOrEmpty(delta.TextDelta))
                {
                    if (delta.CompletionTokens is null) { completionTokens++; }
                    yield return delta.TextDelta;
                }
            }
        }
        finally
        {
            await RecordEnclaveTokenMeteringAsync(item.ModelId, item.RequestId, promptTokens, completionTokens, CancellationToken.None).ConfigureAwait(false);
        }
    }

    private async Task RecordEnclaveTokenMeteringAsync(
        string modelId,
        string requestId,
        int promptTokens,
        int completionTokens,
        CancellationToken ct)
    {
        if (_costMeter is null)
        {
            return;
        }

        var sku = string.IsNullOrWhiteSpace(modelId) ? "confidential-llama-3.3-70b-h200" : modelId;
        if (promptTokens > 0)
        {
            _ = await _costMeter.RecordAsync(
                CostKind.Model,
                $"{sku}:input",
                promptTokens / 1_000_000m,
                "mtok",
                _funding,
                $"{requestId}:input",
                ct).ConfigureAwait(false);
        }

        if (completionTokens > 0)
        {
            _ = await _costMeter.RecordAsync(
                CostKind.Model,
                $"{sku}:output",
                completionTokens / 1_000_000m,
                "mtok",
                _funding,
                $"{requestId}:output",
                ct).ConfigureAwait(false);
        }
    }
}
