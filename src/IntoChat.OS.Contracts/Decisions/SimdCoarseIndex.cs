using System.Buffers;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace IntoChat.OS.Contracts.Decisions;

internal static class SimdCoarseIndex
{
    public static void EncodeHadamardSignBits(ReadOnlySpan<float> vec, Span<ulong> dstWords)
    {
        dstWords.Clear();
        var len = vec.Length;
        var rented = len <= 2048 ? null : ArrayPool<float>.Shared.Rent(len);
        Span<float> work = rented is null ? stackalloc float[len] : rented.AsSpan(0, len);
        try
        {
            vec.CopyTo(work);
            ApplyWalshHadamard(work);
            PackSignBits(work, dstWords);
        }
        finally { if (rented is not null) { ArrayPool<float>.Shared.Return(rented); } }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void ApplyWalshHadamard(Span<float> work)
    {
        var len = work.Length;
        for (var stride = 1; stride <= 256 && stride < len; stride <<= 1)
        {
            var step = stride << 1;
            for (var block = 0; block < len; block += step)
            {
                var end = Math.Min(block + stride, len - stride);
                for (var i = block; i < end; i++)
                {
                    var a = work[i];
                    var b = work[i + stride];
                    work[i] = a + b;
                    work[i + stride] = a - b;
                }
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void PackSignBits(Span<float> work, Span<ulong> dstWords)
    {
        var bitCapacity = dstWords.Length * 64;
        for (var i = bitCapacity; i < work.Length; i++) { work[i % bitCapacity] += work[i]; }
        var effectiveLen = Math.Min(work.Length, bitCapacity);
        for (int w = 0, idx = 0; w < dstWords.Length; w++, idx += 64)
        {
            var word = 0UL;
            var bitLimit = Math.Min(64, effectiveLen - idx);
            for (var b = 0; b < bitLimit; b++) { if (work[idx + b] >= 0f) { word |= 1UL << b; } }
            dstWords[w] = word;
        }
    }

    public static SimdSlabHit[] ScoreTopKCoarseThenExact(
        float[] queryArr, int d, int k, int count, int signWordsPerRow,
        ulong[] signBits, float[] vectors, string[] actions, double[] outcomes)
    {
        Span<ulong> qBits = stackalloc ulong[signWordsPerRow];
        EncodeHadamardSignBits(queryArr.AsSpan(0, d), qBits);
        var candCount = Math.Min(count, Math.Max(32, k * 6));
        var candIdxArr = ArrayPool<int>.Shared.Rent(candCount);
        var candHamArr = ArrayPool<int>.Shared.Rent(candCount);
        try
        {
            var candIdx = candIdxArr.AsSpan(0, candCount);
            var candScore = candHamArr.AsSpan(0, candCount);
            candIdx.Fill(-1);
            candScore.Fill(int.MinValue);
            CollectHammingCandidates(qBits, count, signWordsPerRow, signBits, candIdx, candScore);
            return RerankCandidates(queryArr.AsSpan(0, d), d, k, candIdx, vectors, actions, outcomes);
        }
        finally { ArrayPool<int>.Shared.Return(candIdxArr); ArrayPool<int>.Shared.Return(candHamArr); }
    }

    private static void CollectHammingCandidates(
        Span<ulong> qBits, int count, int wpr, ulong[] signBits, Span<int> candIdx, Span<int> candScore)
    {
        if (wpr == 4) { CollectHamming4(qBits, count, signBits, candIdx, candScore); return; }
        CollectHammingGeneric(qBits, count, wpr, signBits, candIdx, candScore);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void CollectHamming4(
        Span<ulong> qBits, int count, ulong[] signBits, Span<int> candIdx, Span<int> candScore)
    {
        ref var bBase = ref MemoryMarshal.GetArrayDataReference(signBits);
        ulong q0 = qBits[0], q1 = qBits[1], q2 = qBits[2], q3 = qBits[3];
        var minAccept = int.MinValue;
        var candCount = candIdx.Length;
        for (var i = 0; i < count; i++)
        {
            ref var r = ref Unsafe.Add(ref bBase, i * 4);
            var neg = -(BitOperations.PopCount(q0 ^ r)
                + BitOperations.PopCount(q1 ^ Unsafe.Add(ref r, 1))
                + BitOperations.PopCount(q2 ^ Unsafe.Add(ref r, 2))
                + BitOperations.PopCount(q3 ^ Unsafe.Add(ref r, 3)));
            if (neg > minAccept) { InsertTopKInt(candIdx, candScore, candCount, i, neg); minAccept = candScore[candCount - 1]; }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void CollectHammingGeneric(
        Span<ulong> qBits, int count, int wpr, ulong[] signBits, Span<int> candIdx, Span<int> candScore)
    {
        ref var bBase = ref MemoryMarshal.GetArrayDataReference(signBits);
        ref var qBase = ref MemoryMarshal.GetReference(qBits);
        var minAccept = int.MinValue;
        var candCount = candIdx.Length;
        for (var i = 0; i < count; i++)
        {
            ref var r = ref Unsafe.Add(ref bBase, i * wpr);
            var hamming = 0;
            for (var j = 0; j < wpr; j++) { hamming += BitOperations.PopCount(Unsafe.Add(ref qBase, j) ^ Unsafe.Add(ref r, j)); }
            if (-hamming > minAccept) { InsertTopKInt(candIdx, candScore, candCount, i, -hamming); minAccept = candScore[candCount - 1]; }
        }
    }

    private static SimdSlabHit[] RerankCandidates(
        ReadOnlySpan<float> qSpan, int d, int k, ReadOnlySpan<int> candIdx, float[] slab, string[] actions, double[] outcomes)
    {
        var topIdx = new int[k];
        var topScr = new float[k];
        Array.Fill(topIdx, -1);
        Array.Fill(topScr, float.NegativeInfinity);
        foreach (var idx in candIdx)
        {
            if (idx < 0) { break; }
            InsertTopK(topIdx, topScr, k, idx, VectorKernels.Dot(qSpan, slab.AsSpan(idx * d, d)));
        }
        return MaterializeHits(topIdx, topScr, actions, outcomes);
    }

    public static SimdSlabHit[] ScoreTopKParallelExact(
        float[] queryArr, int d, int k, int count, float[] slab, string[] actions, double[] outcomes)
    {
        var workers = Math.Min(Environment.ProcessorCount, Math.Max(1, count / 1024));
        var chunk = (count + workers - 1) / workers;
        var workerIdx = new int[workers * k];
        var workerScr = new float[workers * k];
        Array.Fill(workerIdx, -1);
        Array.Fill(workerScr, float.NegativeInfinity);
        Parallel.For(0, workers, w => ScoreWorkerSlice(w, chunk, count, d, k, queryArr, slab, workerIdx, workerScr));
        return MergeWorkerTopK(workerIdx, workerScr, k, actions, outcomes);
    }

    private static void ScoreWorkerSlice(
        int w, int chunk, int count, int d, int k, float[] queryArr, float[] slab, int[] workerIdx, float[] workerScr)
    {
        var start = w * chunk;
        var end = Math.Min(count, start + chunk);
        if (start >= end) { return; }
        var localIdx = workerIdx.AsSpan(w * k, k);
        var localScr = workerScr.AsSpan(w * k, k);
        var qSpan = queryArr.AsSpan(0, d);
        ref var qRef = ref MemoryMarshal.GetReference(qSpan);
        ref var slabBase = ref MemoryMarshal.GetArrayDataReference(slab);
        var i = start;
        for (; i < end - 3; i += 4)
        {
            VectorKernels.Dot4(ref qRef, ref Unsafe.Add(ref slabBase, i * d), ref Unsafe.Add(ref slabBase, (i + 1) * d),
                ref Unsafe.Add(ref slabBase, (i + 2) * d), ref Unsafe.Add(ref slabBase, (i + 3) * d), d,
                out var s0, out var s1, out var s2, out var s3);
            InsertTopK(localIdx, localScr, k, i, s0);
            InsertTopK(localIdx, localScr, k, i + 1, s1);
            InsertTopK(localIdx, localScr, k, i + 2, s2);
            InsertTopK(localIdx, localScr, k, i + 3, s3);
        }
        for (; i < end; i++)
        {
            InsertTopK(localIdx, localScr, k, i, VectorKernels.Dot(qSpan, MemoryMarshal.CreateReadOnlySpan(ref Unsafe.Add(ref slabBase, i * d), d)));
        }
    }

    private static SimdSlabHit[] MergeWorkerTopK(int[] workerIdx, float[] workerScr, int k, string[] actions, double[] outcomes)
    {
        var finalIdx = new int[k];
        var finalScr = new float[k];
        Array.Fill(finalIdx, -1);
        Array.Fill(finalScr, float.NegativeInfinity);
        for (var i = 0; i < workerIdx.Length; i++) { if (workerIdx[i] >= 0) { InsertTopK(finalIdx, finalScr, k, workerIdx[i], workerScr[i]); } }
        return MaterializeHits(finalIdx, finalScr, actions, outcomes);
    }

    public static SimdSlabHit[] SelectTopKFromScores(float[] scores, int count, int k, string[] actions, double[] outcomes)
    {
        var topIndices = new int[k];
        var topScores = new float[k];
        Array.Fill(topIndices, -1);
        Array.Fill(topScores, float.NegativeInfinity);
        for (var i = 0; i < count; i++) { InsertTopK(topIndices, topScores, k, i, scores[i]); }
        return MaterializeHits(topIndices, topScores, actions, outcomes);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void InsertTopKInt(Span<int> topIndices, Span<int> topScores, int count, int idx, int score)
    {
        var pos = count - 1;
        while (pos > 0 && score > topScores[pos - 1])
        {
            topScores[pos] = topScores[pos - 1];
            topIndices[pos] = topIndices[pos - 1];
            pos--;
        }
        topScores[pos] = score;
        topIndices[pos] = idx;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void InsertTopK(Span<int> topIndices, Span<float> topScores, int k, int idx, float score)
    {
        if (score <= topScores[k - 1]) { return; }
        var pos = k - 1;
        while (pos > 0 && score > topScores[pos - 1])
        {
            topScores[pos] = topScores[pos - 1];
            topIndices[pos] = topIndices[pos - 1];
            pos--;
        }
        topScores[pos] = score;
        topIndices[pos] = idx;
    }

    private static SimdSlabHit[] MaterializeHits(int[] topIndices, float[] topScores, string[] actions, double[] outcomes)
    {
        var valid = 0;
        while (valid < topIndices.Length && topIndices[valid] >= 0) { valid++; }
        var hits = new SimdSlabHit[valid];
        for (var i = 0; i < valid; i++) { var idx = topIndices[i]; hits[i] = new SimdSlabHit(idx, actions[idx], outcomes[idx], topScores[i]); }
        return hits;
    }
}
