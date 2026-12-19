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

public sealed class ConfidentialCloudEnclaveBackend(
    MeshPeerClient peerClient,
    DualSiliconAttestationVerifier verifier,
    IReadOnlySet<string> trustedLaunchMeasurementsHex,
    Func<CancellationToken, ValueTask<EnclavePeerTarget?>> resolveEnclaveTarget,
    ICostMeter? costMeter = null,
    Funding funding = default,
    TimeProvider? clock = null,
    TimeSpan? attestationCacheTtl = null) : IComputeBackend
{
    public static readonly TimeSpan DefaultAttestationCacheTtl = TimeSpan.FromMinutes(15);

    private readonly MeshPeerClient _peerClient = peerClient ?? throw new ArgumentNullException(nameof(peerClient));
    private readonly DualSiliconAttestationVerifier _verifier = verifier ?? throw new ArgumentNullException(nameof(verifier));
    private readonly IReadOnlySet<string> _trustedLaunchMeasurementsHex = trustedLaunchMeasurementsHex ?? throw new ArgumentNullException(nameof(trustedLaunchMeasurementsHex));
    private readonly Func<CancellationToken, ValueTask<EnclavePeerTarget?>> _resolveEnclaveTarget = resolveEnclaveTarget ?? throw new ArgumentNullException(nameof(resolveEnclaveTarget));
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly TimeSpan _cacheTtl = attestationCacheTtl ?? DefaultAttestationCacheTtl;
    private readonly ConcurrentDictionary<string, VerifiedEnclaveAttestationReceipt> _spkiSessionCache = new(StringComparer.Ordinal);
    private volatile VerifiedEnclaveAttestationReceipt? _lastVerifiedReceipt;

    public ComputeBackendKind Kind => ComputeBackendKind.CloudEnclave;

    public VerifiedEnclaveAttestationReceipt? LastVerifiedReceipt => _lastVerifiedReceipt;

    public async ValueTask<ComputeBackendHealth> ProbeAsync(CancellationToken ct = default)
    {
        var target = await _resolveEnclaveTarget(ct).ConfigureAwait(false);
        return target is null
            ? new ComputeBackendHealth(Kind, Reachable: false, "tee://unconfigured", [], "No Confidential Cloud enclave configured.")
            : new ComputeBackendHealth(Kind, Reachable: true, target.EnclaveEndpoint.AbsoluteUri, ["confidential-llama-3.3-70b-h200", "confidential-qwen3-coder-b200"]);
    }

    public async Task<VerifiedEnclaveAttestationReceipt> EnsureAttestedSessionOrThrowAsync(EnclavePeerTarget target, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (target.ObservedTlsPeerSpki is not { Length: > 0 })
        {
            throw new CryptographicException("Confidential Cloud enclave TLS connection did not present a verifiable server SPKI.");
        }

        var spkiHashHex = Convert.ToHexStringLower(SHA256.HashData(target.ObservedTlsPeerSpki));
        if (_spkiSessionCache.TryGetValue(spkiHashHex, out var cached) && _clock.GetUtcNow() - cached.VerifiedAtUtc < _cacheTtl)
        {
            return cached;
        }

        var nonce32 = RandomNumberGenerator.GetBytes(32);
        var bundle = await _peerClient.GetAttestationQuoteAsync(target.EnclaveEndpoint, target.Grant, new ConfidentialAttestationChallenge(nonce32), ct).ConfigureAwait(false);
        var verification = _verifier.Verify(bundle, nonce32, target.ObservedTlsPeerSpki, _trustedLaunchMeasurementsHex);
        if (!verification.IsValid)
        {
            _ = _spkiSessionCache.TryRemove(spkiHashHex, out _);
            throw new CryptographicException($"Confidential Cloud TEE pre-flight attestation FAILED CLOSED (0 prompt bytes sent): {verification.FailureReason}");
        }

        var receipt = BuildReceipt(verification, spkiHashHex);
        _spkiSessionCache[spkiHashHex] = receipt;
        _lastVerifiedReceipt = receipt;
        return receipt;
    }

    public async Task<ComputeExecutionResult> ExecuteAsync(ComputeWorkItem item, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        var target = await ResolveAndAttestTargetAsync(ct).ConfigureAwait(false);
        var request = new MeshComputeRequest(item.RequestId, item.Scope, item.ModelId, item.Inputs, Math.Clamp(item.MaxTokens, 1, 4096));
        var reply = await _peerClient.ExecuteComputeAsync(target.EnclaveEndpoint, target.Grant, request, ct).ConfigureAwait(false);
        var promptTokens = reply.PromptTokens ?? 0;
        var completionTokens = reply.CompletionTokens ?? Math.Max(0, reply.TokensUsed - promptTokens);
        await RecordEnclaveTokenMeteringAsync(item.ModelId, item.RequestId, promptTokens, completionTokens, ct).ConfigureAwait(false);
        return new ComputeExecutionResult(reply.RequestId, Kind, reply.OutputText, reply.Embeddings, promptTokens, completionTokens);
    }

    public async IAsyncEnumerable<string> StreamTextAsync(
        ComputeWorkItem item,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        var target = await ResolveAndAttestTargetAsync(ct).ConfigureAwait(false);
        var request = new MeshComputeRequest(item.RequestId, MeshScopes.ComputeLlm, item.ModelId, item.Inputs, Math.Clamp(item.MaxTokens, 1, 4096));
        var (promptTokens, completionTokens) = (0, 0);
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

    private async Task<EnclavePeerTarget> ResolveAndAttestTargetAsync(CancellationToken ct)
    {
        var target = await _resolveEnclaveTarget(ct).ConfigureAwait(false)
            ?? throw new DeviceUnavailableException("No Confidential Cloud enclave endpoint is configured.");
        _ = await EnsureAttestedSessionOrThrowAsync(target, ct).ConfigureAwait(false);
        return target;
    }

    private static VerifiedEnclaveAttestationReceipt BuildReceipt(AttestationVerificationResult verification, string spkiHashHex)
    {
        var summaryJson =
            $"{{\"cpuTee\":\"{verification.CpuTeeKind}\",\"gpuTee\":\"{verification.GpuTeeKind}\"," +
            $"\"launchDigest\":\"{verification.LaunchMeasurementHex}\",\"dmVerityRoot\":\"{verification.DmVerityRootHash}\"," +
            $"\"boundSpkiSha256\":\"{spkiHashHex}\",\"verifiedUtc\":\"{verification.VerifiedAtUtc:O}\"}}";
        return new VerifiedEnclaveAttestationReceipt(
            verification.CpuTeeKind,
            verification.GpuTeeKind,
            verification.LaunchMeasurementHex ?? string.Empty,
            verification.DmVerityRootHash ?? string.Empty,
            spkiHashHex,
            verification.VerifiedAtUtc,
            summaryJson);
    }

    private async Task RecordEnclaveTokenMeteringAsync(
        string modelId,
        string requestId,
        int promptTokens,
        int completionTokens,
        CancellationToken ct)
    {
        if (costMeter is null) { return; }
        var sku = string.IsNullOrWhiteSpace(modelId) ? "confidential-llama-3.3-70b-h200" : modelId;
        if (promptTokens > 0)
        {
            _ = await costMeter.RecordAsync(CostKind.Model, $"{sku}:input", promptTokens / 1_000_000m, "mtok", funding, $"{requestId}:input", ct).ConfigureAwait(false);
        }

        if (completionTokens > 0)
        {
            _ = await costMeter.RecordAsync(CostKind.Model, $"{sku}:output", completionTokens / 1_000_000m, "mtok", funding, $"{requestId}:output", ct).ConfigureAwait(false);
        }
    }
}
