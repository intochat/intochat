using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;

namespace IntoChat.Mesh.Domain;

public sealed record FeldmanShare(byte Index, byte[] ShareBytes, byte[] CommitmentHash);

public sealed record FeldmanSplitResult(FeldmanShare[] Shares, byte[][] Commitments, string SasCode);

public sealed record RecoveryRequest(
    string RequestId,
    string TargetBrainId,
    DateTimeOffset RequestedAtUtc,
    DateTimeOffset UnlockAtUtc,
    bool Vetoed);

public sealed class FeldmanVssRecovery(TimeProvider? clock = null)
{
    public const int MinThreshold = 3;
    public const int MinTotalShares = 5;
    public static readonly TimeSpan TimelockDuration = TimeSpan.FromHours(72);

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly ConcurrentDictionary<string, RecoveryRequest> _requests = new(StringComparer.Ordinal);

    public FeldmanSplitResult SplitSecret(ReadOnlySpan<byte> secret, int thresholdM, int totalSharesN)
    {
        if (secret.Length == 0) { throw new ArgumentException("Secret must not be empty.", nameof(secret)); }
        if (thresholdM < MinThreshold) { throw new ArgumentOutOfRangeException(nameof(thresholdM)); }
        if (totalSharesN < MinTotalShares || totalSharesN < thresholdM || totalSharesN > 255) { throw new ArgumentOutOfRangeException(nameof(totalSharesN)); }

        var rawShares = EvaluatePolynomialShares(secret, thresholdM, totalSharesN);
        var shares = new FeldmanShare[totalSharesN];
        var commitments = new byte[totalSharesN][];
        for (var i = 0; i < totalSharesN; i++)
        {
            var idx = (byte)(i + 1);
            var commitment = ComputeShareCommitment(idx, rawShares[i]);
            commitments[i] = commitment;
            shares[i] = new FeldmanShare(idx, rawShares[i], commitment);
        }

        return new FeldmanSplitResult(shares, commitments, ComputeSasCode(commitments));
    }

    public static bool VerifyShare(FeldmanShare share, ReadOnlySpan<byte[]> commitments)
    {
        if (share is null || share.Index == 0 || share.Index > commitments.Length || share.ShareBytes.Length == 0)
        {
            return false;
        }

        var expected = commitments[share.Index - 1];
        var computed = ComputeShareCommitment(share.Index, share.ShareBytes);
        return CryptographicOperations.FixedTimeEquals(expected, share.CommitmentHash)
            && CryptographicOperations.FixedTimeEquals(expected, computed);
    }

    public static byte[] ReconstructSecret(ReadOnlySpan<FeldmanShare> shares, int thresholdM)
    {
        if (thresholdM < MinThreshold || shares.Length < thresholdM)
        {
            throw new ArgumentException("Insufficient shares to reconstruct secret.", nameof(shares));
        }

        var secretLen = shares[0].ShareBytes.Length;
        var result = new byte[secretLen];
        for (var b = 0; b < secretLen; b++)
        {
            result[b] = InterpolateAtZero(shares[..thresholdM], b);
        }

        return result;
    }

    public RecoveryRequest InitiateRecovery(string targetBrainId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetBrainId);
        var now = _clock.GetUtcNow();
        var req = new RecoveryRequest(Guid.NewGuid().ToString("N"), targetBrainId, now, now + TimelockDuration, false);
        _requests[req.RequestId] = req;
        return req;
    }

    public bool VetoRecovery(string requestId)
    {
        if (!_requests.TryGetValue(requestId, out var existing)) { return false; }
        _requests[requestId] = existing with { Vetoed = true };
        return true;
    }

    public bool CanFinalizeRecovery(string requestId)
        => _requests.TryGetValue(requestId, out var req) && !req.Vetoed && _clock.GetUtcNow() >= req.UnlockAtUtc;

    private static byte[][] EvaluatePolynomialShares(ReadOnlySpan<byte> secret, int thresholdM, int totalSharesN)
    {
        var shares = new byte[totalSharesN][];
        for (var i = 0; i < totalSharesN; i++) { shares[i] = new byte[secret.Length]; }
        var coeffs = new byte[thresholdM];
        for (var b = 0; b < secret.Length; b++)
        {
            coeffs[0] = secret[b];
            RandomNumberGenerator.Fill(coeffs.AsSpan(1));
            for (var i = 0; i < totalSharesN; i++)
            {
                shares[i][b] = EvaluateHorner(coeffs, (byte)(i + 1));
            }
        }

        CryptographicOperations.ZeroMemory(coeffs);
        return shares;
    }

    private static byte EvaluateHorner(ReadOnlySpan<byte> coeffs, byte x)
    {
        byte acc = 0;
        for (var i = coeffs.Length - 1; i >= 0; i--)
        {
            acc = (byte)(Gf256MatrixOps.GfMul(acc, x) ^ coeffs[i]);
        }

        return acc;
    }

    private static byte InterpolateAtZero(ReadOnlySpan<FeldmanShare> shares, int byteIndex)
    {
        byte sum = 0;
        for (var i = 0; i < shares.Length; i++)
        {
            byte num = 1;
            byte den = 1;
            for (var j = 0; j < shares.Length; j++)
            {
                if (i == j) { continue; }
                num = Gf256MatrixOps.GfMul(num, shares[j].Index);
                den = Gf256MatrixOps.GfMul(den, (byte)(shares[i].Index ^ shares[j].Index));
            }

            var lagrange = Gf256MatrixOps.GfMul(num, Gf256MatrixOps.GfInv(den));
            sum ^= Gf256MatrixOps.GfMul(shares[i].ShareBytes[byteIndex], lagrange);
        }

        return sum;
    }

    private static byte[] ComputeShareCommitment(byte index, byte[] shareBytes)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        sha.AppendData([index]);
        sha.AppendData(shareBytes);
        return sha.GetHashAndReset();
    }

    private static string ComputeSasCode(byte[][] commitments)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var c in commitments) { sha.AppendData(c); }
        var digest = sha.GetHashAndReset();
        var value = BinaryPrimitives.ReadUInt32BigEndian(digest) % 1_000_000U;
        return value.ToString("D6", CultureInfo.InvariantCulture);
    }
}
