using System.Buffers;
using System.Collections.Concurrent;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace DigitalBrain.Decisions;

public readonly record struct SimdSlabHit(
    int Index,
    string Action,
    double OutcomeScore,
    float Similarity);

/// <summary>
/// Contiguous <c>float[]</c> <c>[N * D]</c> SIMD outcome slab guarded by <see cref="VectorTag"/> provenance.
/// Stores L2-normalized row vectors for sub-millisecond hardware-accelerated <see cref="Dot"/> / <see cref="CosineSimilarity"/>
/// top-K scoring without scalar boxing or mixed-space contamination.
/// </summary>
public sealed class SimdOutcomeSlab
{
    private const int ParallelThresholdRows = 4096;
    private const int CoarseIndexThresholdRows = 16384;

    private float[] _vectors;
    private ulong[] _signBits;
    private string[] _actions;
    private double[] _outcomes;
    private readonly int _signWordsPerRow;
    private int _count;

    public SimdOutcomeSlab(VectorTag tag, int initialCapacity = 64)
    {
        Tag = tag ?? throw new ArgumentNullException(nameof(tag));
        if (tag.Dimensions <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(tag), "VectorTag.Dimensions must be positive.");
        }

        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(initialCapacity, 0);
        _signWordsPerRow = Math.Min(4, (tag.Dimensions + 63) / 64);
        _vectors = new float[initialCapacity * tag.Dimensions];
        _signBits = new ulong[initialCapacity * _signWordsPerRow];
        _actions = new string[initialCapacity];
        _outcomes = new double[initialCapacity];
    }

    public VectorTag Tag { get; }

    public int Count => _count;

    public int Dimensions => Tag.Dimensions;

    public ReadOnlySpan<float> RawSlabSpan => _vectors.AsSpan(0, _count * Tag.Dimensions);

    public ReadOnlySpan<float> GetRow(int index)
    {
        if ((uint)index >= (uint)_count)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }

        return _vectors.AsSpan(index * Tag.Dimensions, Tag.Dimensions);
    }

    public string GetAction(int index)
    {
        if ((uint)index >= (uint)_count)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }

        return _actions[index];
    }

    public double GetOutcomeScore(int index)
    {
        if ((uint)index >= (uint)_count)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }

        return _outcomes[index];
    }

    public void Add(ReadOnlySpan<float> vector, string action, double outcomeScore, VectorTag? vectorTag = null)
    {
        if (vectorTag is not null)
        {
            Tag.EnsureCompatible(vectorTag);
        }

        if (vector.Length != Tag.Dimensions)
        {
            throw new ArgumentException(
                $"Vector dimensionality mismatch: expected {Tag.Dimensions}, got {vector.Length}.",
                nameof(vector));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(action);

        EnsureCapacity(_count + 1);
        var offset = _count * Tag.Dimensions;
        var dest = _vectors.AsSpan(offset, Tag.Dimensions);
        vector.CopyTo(dest);
        NormalizeInPlace(dest);
        EncodeHadamardSignBits(dest, _signBits.AsSpan(_count * _signWordsPerRow, _signWordsPerRow));
        _actions[_count] = action;
        _outcomes[_count] = outcomeScore;
        _count++;
    }

    public void AddPreNormalizedBatch(
        ReadOnlySpan<float> contiguousNormalizedVectors,
        ReadOnlySpan<string> actions,
        ReadOnlySpan<double> outcomeScores,
        VectorTag? batchTag = null)
    {
        if (batchTag is not null)
        {
            Tag.EnsureCompatible(batchTag);
        }

        var d = Tag.Dimensions;
        if (actions.Length != outcomeScores.Length || contiguousNormalizedVectors.Length != actions.Length * d)
        {
            throw new ArgumentException("Contiguous vector batch length must equal actions.Length * Tag.Dimensions.");
        }

        if (actions.Length == 0)
        {
            return;
        }

        EnsureCapacity(_count + actions.Length);
        var startRow = _count;
        contiguousNormalizedVectors.CopyTo(_vectors.AsSpan(startRow * d, contiguousNormalizedVectors.Length));
        actions.CopyTo(_actions.AsSpan(startRow, actions.Length));
        outcomeScores.CopyTo(_outcomes.AsSpan(startRow, outcomeScores.Length));
        _count += actions.Length;

        var added = actions.Length;
        var wpr = _signWordsPerRow;
        if (added >= ParallelThresholdRows)
        {
            Parallel.For(0, added, idx =>
            {
                var row = startRow + idx;
                EncodeHadamardSignBits(
                    _vectors.AsSpan(row * d, d),
                    _signBits.AsSpan(row * wpr, wpr));
            });
        }
        else
        {
            for (var idx = 0; idx < added; idx++)
            {
                var row = startRow + idx;
                EncodeHadamardSignBits(
                    _vectors.AsSpan(row * d, d),
                    _signBits.AsSpan(row * wpr, wpr));
            }
        }
    }

    public void Clear() => _count = 0;

    public SimdSlabHit[] ScoreTopK(ReadOnlySpan<float> queryVector, int topK, VectorTag? queryTag = null)
    {
        if (queryTag is not null)
        {
            Tag.EnsureCompatible(queryTag);
        }

        if (queryVector.Length != Tag.Dimensions)
        {
            throw new ArgumentException(
                $"Query vector dimensionality mismatch: expected {Tag.Dimensions}, got {queryVector.Length}.",
                nameof(queryVector));
        }

        if (topK <= 0 || _count == 0)
        {
            return [];
        }

        var d = Tag.Dimensions;
        var k = Math.Min(topK, _count);
        var rentedQuery = ArrayPool<float>.Shared.Rent(d);
        try
        {
            var normQuerySpan = rentedQuery.AsSpan(0, d);
            queryVector.CopyTo(normQuerySpan);
            NormalizeInPlace(normQuerySpan);

            if (_count >= CoarseIndexThresholdRows && d >= 128 && k <= 32)
            {
                return ScoreTopKCoarseThenExact(rentedQuery, d, k);
            }

            if (_count >= ParallelThresholdRows && k <= 32)
            {
                return ScoreTopKParallelExact(rentedQuery, d, k);
            }

            var scores = ArrayPool<float>.Shared.Rent(_count);
            try
            {
                ComputeAllDots(normQuerySpan, scores);
                return SelectTopKFromScores(scores, k);
            }
            finally
            {
                ArrayPool<float>.Shared.Return(scores);
            }
        }
        finally
        {
            ArrayPool<float>.Shared.Return(rentedQuery);
        }
    }

    /// <summary>
    /// Computes the weighted outcome score over all rows whose cosine similarity meets <paramref name="minSimilarity"/>.
    /// </summary>
    public (double WeightedScore, float MaxSimilarity, int MatchedCount) ScoreWeightedOutcome(
        ReadOnlySpan<float> queryVector,
        float minSimilarity = 0.2f,
        VectorTag? queryTag = null)
    {
        if (queryTag is not null)
        {
            Tag.EnsureCompatible(queryTag);
        }

        if (queryVector.Length != Tag.Dimensions)
        {
            throw new ArgumentException(
                $"Query vector dimensionality mismatch: expected {Tag.Dimensions}, got {queryVector.Length}.",
                nameof(queryVector));
        }

        if (_count == 0)
        {
            return (0.0, 0f, 0);
        }

        var d = Tag.Dimensions;
        var rentedQuery = ArrayPool<float>.Shared.Rent(d);
        try
        {
            var normQuery = rentedQuery.AsSpan(0, d);
            queryVector.CopyTo(normQuery);
            NormalizeInPlace(normQuery);

            var weightedSum = 0.0;
            var weightSum = 0.0;
            var maxSim = 0f;
            var matched = 0;

            var slab = _vectors;
            for (var i = 0; i < _count; i++)
            {
                var sim = Dot(normQuery, slab.AsSpan(i * d, d));
                if (sim > maxSim)
                {
                    maxSim = sim;
                }

                if (sim >= minSimilarity)
                {
                    var w = (double)sim * sim;
                    weightedSum += _outcomes[i] * w;
                    weightSum += w;
                    matched++;
                }
            }

            return weightSum > 0.0 ? (weightedSum / weightSum, maxSim, matched) : (0.0, maxSim, 0);
        }
        finally
        {
            ArrayPool<float>.Shared.Return(rentedQuery);
        }
    }

    private SimdSlabHit[] ScoreTopKCoarseThenExact(float[] queryArr, int d, int k)
    {
        var n = _count;
        var wpr = _signWordsPerRow;
        Span<ulong> qBitsSpan = stackalloc ulong[wpr];
        EncodeHadamardSignBits(queryArr.AsSpan(0, d), qBitsSpan);

        var candCount = Math.Min(n, Math.Max(32, k * 6));
        var candIdxArr = ArrayPool<int>.Shared.Rent(candCount);
        var candHamArr = ArrayPool<int>.Shared.Rent(candCount);
        var candIdx = candIdxArr.AsSpan(0, candCount);
        var candScore = candHamArr.AsSpan(0, candCount);
        candIdx.Fill(-1);
        candScore.Fill(int.MinValue);

        try
        {
            ref var bBase = ref MemoryMarshal.GetArrayDataReference(_signBits);
            var minAccept = int.MinValue;

            if (wpr == 4)
            {
                var q0 = qBitsSpan[0];
                var q1 = qBitsSpan[1];
                var q2 = qBitsSpan[2];
                var q3 = qBitsSpan[3];

                for (var i = 0; i < n; i++)
                {
                    ref var r = ref Unsafe.Add(ref bBase, i * 4);
                    var hamming = BitOperations.PopCount(q0 ^ r)
                        + BitOperations.PopCount(q1 ^ Unsafe.Add(ref r, 1))
                        + BitOperations.PopCount(q2 ^ Unsafe.Add(ref r, 2))
                        + BitOperations.PopCount(q3 ^ Unsafe.Add(ref r, 3));

                    var neg = -hamming;
                    if (neg > minAccept)
                    {
                        InsertTopKInt(candIdx, candScore, candCount, i, neg);
                        minAccept = candScore[candCount - 1];
                    }
                }
            }
            else
            {
                ref var qBase = ref MemoryMarshal.GetReference(qBitsSpan);
                for (var i = 0; i < n; i++)
                {
                    ref var r = ref Unsafe.Add(ref bBase, i * wpr);
                    var hamming = 0;
                    for (var j = 0; j < wpr; j++)
                    {
                        hamming += BitOperations.PopCount(Unsafe.Add(ref qBase, j) ^ Unsafe.Add(ref r, j));
                    }

                    var neg = -hamming;
                    if (neg > minAccept)
                    {
                        InsertTopKInt(candIdx, candScore, candCount, i, neg);
                        minAccept = candScore[candCount - 1];
                    }
                }
            }

            // Exact float32 SIMD re-ranking across top coarse candidates
            var topIdx = new int[k];
            var topScr = new float[k];
            Array.Fill(topIdx, -1);
            Array.Fill(topScr, float.NegativeInfinity);

            var qSpan = queryArr.AsSpan(0, d);
            var slab = _vectors;
            for (var c = 0; c < candCount; c++)
            {
                var idx = candIdx[c];
                if (idx < 0)
                {
                    break;
                }

                var exactDot = Dot(qSpan, slab.AsSpan(idx * d, d));
                InsertTopK(topIdx, topScr, k, idx, exactDot);
            }

            var valid = 0;
            while (valid < k && topIdx[valid] >= 0)
            {
                valid++;
            }

            var hits = new SimdSlabHit[valid];
            for (var i = 0; i < valid; i++)
            {
                var idx = topIdx[i];
                hits[i] = new SimdSlabHit(idx, _actions[idx], _outcomes[idx], topScr[i]);
            }

            return hits;
        }
        finally
        {
            ArrayPool<int>.Shared.Return(candIdxArr);
            ArrayPool<int>.Shared.Return(candHamArr);
        }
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

    private static void EncodeHadamardSignBits(ReadOnlySpan<float> vec, Span<ulong> dstWords)
    {
        dstWords.Clear();
        var len = vec.Length;
        var rented = len <= 2048 ? null : ArrayPool<float>.Shared.Rent(len);
        Span<float> work = rented is null ? stackalloc float[len] : rented.AsSpan(0, len);
        try
        {
            vec.CopyTo(work);

            // Multi-stride Walsh-Hadamard butterfly mixing across full vector length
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

            // Fold remaining dimensions into dstWords.Length * 64 bits (max 512 bits = 1 cache line)
            var bitCapacity = dstWords.Length * 64;
            if (len > bitCapacity)
            {
                for (var i = bitCapacity; i < len; i++)
                {
                    work[i % bitCapacity] += work[i];
                }
            }

            var effectiveLen = Math.Min(len, bitCapacity);
            var wCount = dstWords.Length;
            var idx = 0;
            for (var w = 0; w < wCount; w++)
            {
                var word = 0UL;
                var bitLimit = Math.Min(64, effectiveLen - idx);
                for (var b = 0; b < bitLimit; b++)
                {
                    if (work[idx + b] >= 0f)
                    {
                        word |= 1UL << b;
                    }
                }

                dstWords[w] = word;
                idx += 64;
            }
        }
        finally
        {
            if (rented is not null)
            {
                ArrayPool<float>.Shared.Return(rented);
            }
        }
    }

    private SimdSlabHit[] ScoreTopKParallelExact(float[] queryArr, int d, int k)
    {
        var n = _count;
        var workers = Math.Min(Environment.ProcessorCount, Math.Max(1, n / 1024));
        var chunk = (n + workers - 1) / workers;
        var workerIndices = new int[workers * k];
        var workerScores = new float[workers * k];
        Array.Fill(workerIndices, -1);
        Array.Fill(workerScores, float.NegativeInfinity);

        var slab = _vectors;
        Parallel.For(0, workers, w =>
        {
            var start = w * chunk;
            var end = Math.Min(n, start + chunk);
            if (start >= end)
            {
                return;
            }

            var localIdx = workerIndices.AsSpan(w * k, k);
            var localScr = workerScores.AsSpan(w * k, k);
            var qSpan = queryArr.AsSpan(0, d);
            ref var qRef = ref MemoryMarshal.GetReference(qSpan);
            ref var slabBase = ref MemoryMarshal.GetArrayDataReference(slab);

            var i = start;
            var limit4 = end - 3;
            for (; i < limit4; i += 4)
            {
                Dot4(
                    ref qRef,
                    ref Unsafe.Add(ref slabBase, i * d),
                    ref Unsafe.Add(ref slabBase, (i + 1) * d),
                    ref Unsafe.Add(ref slabBase, (i + 2) * d),
                    ref Unsafe.Add(ref slabBase, (i + 3) * d),
                    d,
                    out var s0,
                    out var s1,
                    out var s2,
                    out var s3);

                InsertTopK(localIdx, localScr, k, i, s0);
                InsertTopK(localIdx, localScr, k, i + 1, s1);
                InsertTopK(localIdx, localScr, k, i + 2, s2);
                InsertTopK(localIdx, localScr, k, i + 3, s3);
            }

            for (; i < end; i++)
            {
                var s = Dot(qSpan, MemoryMarshal.CreateReadOnlySpan(ref Unsafe.Add(ref slabBase, i * d), d));
                InsertTopK(localIdx, localScr, k, i, s);
            }
        });

        var finalIdx = new int[k];
        var finalScr = new float[k];
        Array.Fill(finalIdx, -1);
        Array.Fill(finalScr, float.NegativeInfinity);

        var totalSlots = workers * k;
        for (var i = 0; i < totalSlots; i++)
        {
            var idx = workerIndices[i];
            if (idx >= 0)
            {
                InsertTopK(finalIdx, finalScr, k, idx, workerScores[i]);
            }
        }

        var valid = 0;
        while (valid < k && finalIdx[valid] >= 0)
        {
            valid++;
        }

        var hits = new SimdSlabHit[valid];
        for (var i = 0; i < valid; i++)
        {
            var idx = finalIdx[i];
            hits[i] = new SimdSlabHit(idx, _actions[idx], _outcomes[idx], finalScr[i]);
        }

        return hits;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void InsertTopK(Span<int> topIndices, Span<float> topScores, int k, int idx, float score)
    {
        if (score <= topScores[k - 1])
        {
            return;
        }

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

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Dot4(
        ref float qRef,
        ref float r0,
        ref float r1,
        ref float r2,
        ref float r3,
        int len,
        out float s0,
        out float s1,
        out float s2,
        out float s3)
    {
        var i = 0;
        if (Vector512.IsHardwareAccelerated && len >= Vector512<float>.Count)
        {
            var a0 = Vector512<float>.Zero;
            var a1 = Vector512<float>.Zero;
            var a2 = Vector512<float>.Zero;
            var a3 = Vector512<float>.Zero;
            var step = Vector512<float>.Count;
            for (; i <= len - step; i += step)
            {
                var q = Vector512.LoadUnsafe(ref qRef, (nuint)i);
                a0 += q * Vector512.LoadUnsafe(ref r0, (nuint)i);
                a1 += q * Vector512.LoadUnsafe(ref r1, (nuint)i);
                a2 += q * Vector512.LoadUnsafe(ref r2, (nuint)i);
                a3 += q * Vector512.LoadUnsafe(ref r3, (nuint)i);
            }

            s0 = Vector512.Sum(a0);
            s1 = Vector512.Sum(a1);
            s2 = Vector512.Sum(a2);
            s3 = Vector512.Sum(a3);
        }
        else if (Vector256.IsHardwareAccelerated && len >= Vector256<float>.Count)
        {
            var a0 = Vector256<float>.Zero;
            var a1 = Vector256<float>.Zero;
            var a2 = Vector256<float>.Zero;
            var a3 = Vector256<float>.Zero;
            var step = Vector256<float>.Count;
            for (; i <= len - step; i += step)
            {
                var q = Vector256.LoadUnsafe(ref qRef, (nuint)i);
                a0 += q * Vector256.LoadUnsafe(ref r0, (nuint)i);
                a1 += q * Vector256.LoadUnsafe(ref r1, (nuint)i);
                a2 += q * Vector256.LoadUnsafe(ref r2, (nuint)i);
                a3 += q * Vector256.LoadUnsafe(ref r3, (nuint)i);
            }

            s0 = Vector256.Sum(a0);
            s1 = Vector256.Sum(a1);
            s2 = Vector256.Sum(a2);
            s3 = Vector256.Sum(a3);
        }
        else if (Vector.IsHardwareAccelerated && len >= Vector<float>.Count)
        {
            var a0 = Vector<float>.Zero;
            var a1 = Vector<float>.Zero;
            var a2 = Vector<float>.Zero;
            var a3 = Vector<float>.Zero;
            var step = Vector<float>.Count;
            for (; i <= len - step; i += step)
            {
                var q = Vector.LoadUnsafe(ref qRef, (nuint)i);
                a0 += q * Vector.LoadUnsafe(ref r0, (nuint)i);
                a1 += q * Vector.LoadUnsafe(ref r1, (nuint)i);
                a2 += q * Vector.LoadUnsafe(ref r2, (nuint)i);
                a3 += q * Vector.LoadUnsafe(ref r3, (nuint)i);
            }

            s0 = Vector.Sum(a0);
            s1 = Vector.Sum(a1);
            s2 = Vector.Sum(a2);
            s3 = Vector.Sum(a3);
        }
        else
        {
            s0 = 0f;
            s1 = 0f;
            s2 = 0f;
            s3 = 0f;
        }

        for (; i < len; i++)
        {
            var q = Unsafe.Add(ref qRef, i);
            s0 += q * Unsafe.Add(ref r0, i);
            s1 += q * Unsafe.Add(ref r1, i);
            s2 += q * Unsafe.Add(ref r2, i);
            s3 += q * Unsafe.Add(ref r3, i);
        }
    }

    private void ComputeAllDots(ReadOnlySpan<float> normalizedQuery, float[] destinationScores)
    {
        var n = _count;
        var d = Tag.Dimensions;
        var slab = _vectors;

        if (n < ParallelThresholdRows)
        {
            for (var i = 0; i < n; i++)
            {
                destinationScores[i] = Dot(normalizedQuery, slab.AsSpan(i * d, d));
            }

            return;
        }

        var queryCopy = normalizedQuery.ToArray();
        var chunkSize = Math.Max(256, (n + Environment.ProcessorCount - 1) / Environment.ProcessorCount);
        Parallel.ForEach(Partitioner.Create(0, n, chunkSize), range =>
        {
            var qSpan = queryCopy.AsSpan();
            var localSlab = slab;
            var localScores = destinationScores;
            for (var i = range.Item1; i < range.Item2; i++)
            {
                localScores[i] = Dot(qSpan, localSlab.AsSpan(i * d, d));
            }
        });
    }

    private SimdSlabHit[] SelectTopKFromScores(float[] scores, int k)
    {
        var n = _count;
        if (k == 1)
        {
            var bestIdx = 0;
            var bestScore = scores[0];
            for (var i = 1; i < n; i++)
            {
                if (scores[i] > bestScore)
                {
                    bestScore = scores[i];
                    bestIdx = i;
                }
            }

            return [new SimdSlabHit(bestIdx, _actions[bestIdx], _outcomes[bestIdx], bestScore)];
        }

        var topIndices = new int[k];
        var topScores = new float[k];
        Array.Fill(topIndices, -1);
        Array.Fill(topScores, float.NegativeInfinity);

        for (var i = 0; i < n; i++)
        {
            var s = scores[i];
            if (s <= topScores[k - 1])
            {
                continue;
            }

            var pos = k - 1;
            while (pos > 0 && s > topScores[pos - 1])
            {
                topScores[pos] = topScores[pos - 1];
                topIndices[pos] = topIndices[pos - 1];
                pos--;
            }

            topScores[pos] = s;
            topIndices[pos] = i;
        }

        var valid = 0;
        while (valid < k && topIndices[valid] >= 0)
        {
            valid++;
        }

        var hits = new SimdSlabHit[valid];
        for (var i = 0; i < valid; i++)
        {
            var idx = topIndices[i];
            hits[i] = new SimdSlabHit(idx, _actions[idx], _outcomes[idx], topScores[i]);
        }

        return hits;
    }

    private void EnsureCapacity(int requiredRows)
    {
        if (requiredRows <= _actions.Length)
        {
            return;
        }

        var nextCap = Math.Max(requiredRows, _actions.Length * 2);
        Array.Resize(ref _vectors, nextCap * Tag.Dimensions);
        Array.Resize(ref _signBits, nextCap * _signWordsPerRow);
        Array.Resize(ref _actions, nextCap);
        Array.Resize(ref _outcomes, nextCap);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Dot(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        var len = Math.Min(a.Length, b.Length);
        if (len == 0)
        {
            return 0f;
        }

        ref var aRef = ref MemoryMarshal.GetReference(a);
        ref var bRef = ref MemoryMarshal.GetReference(b);
        var i = 0;
        var sum = 0f;

        if (Vector512.IsHardwareAccelerated && len >= Vector512<float>.Count)
        {
            var acc0 = Vector512<float>.Zero;
            var acc1 = Vector512<float>.Zero;
            var step2 = Vector512<float>.Count * 2;
            for (; i <= len - step2; i += step2)
            {
                acc0 += Vector512.LoadUnsafe(ref aRef, (nuint)i) * Vector512.LoadUnsafe(ref bRef, (nuint)i);
                acc1 += Vector512.LoadUnsafe(ref aRef, (nuint)(i + Vector512<float>.Count))
                      * Vector512.LoadUnsafe(ref bRef, (nuint)(i + Vector512<float>.Count));
            }

            acc0 += acc1;
            for (; i <= len - Vector512<float>.Count; i += Vector512<float>.Count)
            {
                acc0 += Vector512.LoadUnsafe(ref aRef, (nuint)i) * Vector512.LoadUnsafe(ref bRef, (nuint)i);
            }

            sum = Vector512.Sum(acc0);
        }
        else if (Vector256.IsHardwareAccelerated && len >= Vector256<float>.Count)
        {
            var acc0 = Vector256<float>.Zero;
            var acc1 = Vector256<float>.Zero;
            var acc2 = Vector256<float>.Zero;
            var acc3 = Vector256<float>.Zero;
            var step4 = Vector256<float>.Count * 4;
            for (; i <= len - step4; i += step4)
            {
                acc0 += Vector256.LoadUnsafe(ref aRef, (nuint)i) * Vector256.LoadUnsafe(ref bRef, (nuint)i);
                acc1 += Vector256.LoadUnsafe(ref aRef, (nuint)(i + Vector256<float>.Count))
                      * Vector256.LoadUnsafe(ref bRef, (nuint)(i + Vector256<float>.Count));
                acc2 += Vector256.LoadUnsafe(ref aRef, (nuint)(i + (Vector256<float>.Count * 2)))
                      * Vector256.LoadUnsafe(ref bRef, (nuint)(i + (Vector256<float>.Count * 2)));
                acc3 += Vector256.LoadUnsafe(ref aRef, (nuint)(i + (Vector256<float>.Count * 3)))
                      * Vector256.LoadUnsafe(ref bRef, (nuint)(i + (Vector256<float>.Count * 3)));
            }

            var acc = (acc0 + acc1) + (acc2 + acc3);
            for (; i <= len - Vector256<float>.Count; i += Vector256<float>.Count)
            {
                acc += Vector256.LoadUnsafe(ref aRef, (nuint)i) * Vector256.LoadUnsafe(ref bRef, (nuint)i);
            }

            sum = Vector256.Sum(acc);
        }
        else if (Vector.IsHardwareAccelerated && len >= Vector<float>.Count)
        {
            var acc = Vector<float>.Zero;
            for (; i <= len - Vector<float>.Count; i += Vector<float>.Count)
            {
                acc += Vector.LoadUnsafe(ref aRef, (nuint)i) * Vector.LoadUnsafe(ref bRef, (nuint)i);
            }

            sum = Vector.Sum(acc);
        }

        for (; i < len; i++)
        {
            sum += Unsafe.Add(ref aRef, i) * Unsafe.Add(ref bRef, i);
        }

        return sum;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float CosineSimilarity(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        var len = Math.Min(a.Length, b.Length);
        if (len == 0)
        {
            return 0f;
        }

        var dot = Dot(a[..len], b[..len]);
        var normA = Dot(a[..len], a[..len]);
        var normB = Dot(b[..len], b[..len]);
        var denom = MathF.Sqrt(normA * normB);
        return denom <= 1e-12f ? 0f : Math.Clamp(dot / denom, -1f, 1f);
    }

    public static void NormalizeInPlace(Span<float> vector)
    {
        if (vector.IsEmpty)
        {
            return;
        }

        var normSq = Dot(vector, vector);
        if (normSq <= 1e-12f)
        {
            return;
        }

        var inv = 1f / MathF.Sqrt(normSq);
        var i = 0;
        if (Vector256.IsHardwareAccelerated && vector.Length >= Vector256<float>.Count)
        {
            var scale = Vector256.Create(inv);
            ref var vRef = ref MemoryMarshal.GetReference(vector);
            for (; i <= vector.Length - Vector256<float>.Count; i += Vector256<float>.Count)
            {
                var vec = Vector256.LoadUnsafe(ref vRef, (nuint)i) * scale;
                vec.StoreUnsafe(ref vRef, (nuint)i);
            }
        }
        else if (Vector.IsHardwareAccelerated && vector.Length >= Vector<float>.Count)
        {
            var scale = new Vector<float>(inv);
            ref var vRef = ref MemoryMarshal.GetReference(vector);
            for (; i <= vector.Length - Vector<float>.Count; i += Vector<float>.Count)
            {
                var vec = Vector.LoadUnsafe(ref vRef, (nuint)i) * scale;
                vec.StoreUnsafe(ref vRef, (nuint)i);
            }
        }

        for (; i < vector.Length; i++)
        {
            vector[i] *= inv;
        }
    }
}
