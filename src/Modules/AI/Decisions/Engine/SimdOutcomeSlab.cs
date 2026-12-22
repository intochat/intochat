using System.Buffers;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;

namespace IntoChat.OS.Contracts.Decisions;

public readonly record struct SimdSlabHit(int Index, string Action, double OutcomeScore, float Similarity);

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
        if (tag.Dimensions <= 0) { throw new ArgumentOutOfRangeException(nameof(tag), "VectorTag.Dimensions must be positive."); }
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
        => (uint)index < (uint)_count ? _vectors.AsSpan(index * Tag.Dimensions, Tag.Dimensions) : throw new ArgumentOutOfRangeException(nameof(index));

    public string GetAction(int index)
        => (uint)index < (uint)_count ? _actions[index] : throw new ArgumentOutOfRangeException(nameof(index));

    public double GetOutcomeScore(int index)
        => (uint)index < (uint)_count ? _outcomes[index] : throw new ArgumentOutOfRangeException(nameof(index));

    public void Add(ReadOnlySpan<float> vector, string action, double outcomeScore, VectorTag? vectorTag = null)
    {
        ValidateVectorInput(vector, vectorTag, nameof(vector));
        ArgumentException.ThrowIfNullOrWhiteSpace(action);
        EnsureCapacity(_count + 1);
        var dest = _vectors.AsSpan(_count * Tag.Dimensions, Tag.Dimensions);
        vector.CopyTo(dest);
        VectorKernels.NormalizeInPlace(dest);
        SimdCoarseIndex.EncodeHadamardSignBits(dest, _signBits.AsSpan(_count * _signWordsPerRow, _signWordsPerRow));
        _actions[_count] = action;
        _outcomes[_count] = outcomeScore;
        _count++;
    }

    public void AddPreNormalizedBatch(
        ReadOnlySpan<float> contiguousNormalizedVectors, ReadOnlySpan<string> actions, ReadOnlySpan<double> outcomeScores, VectorTag? batchTag = null)
    {
        if (batchTag is not null) { Tag.EnsureCompatible(batchTag); }
        var d = Tag.Dimensions;
        if (actions.Length != outcomeScores.Length || contiguousNormalizedVectors.Length != actions.Length * d)
        {
            throw new ArgumentException("Contiguous vector batch length must equal actions.Length * Tag.Dimensions.");
        }
        if (actions.Length == 0) { return; }
        EnsureCapacity(_count + actions.Length);
        var startRow = _count;
        contiguousNormalizedVectors.CopyTo(_vectors.AsSpan(startRow * d, contiguousNormalizedVectors.Length));
        actions.CopyTo(_actions.AsSpan(startRow, actions.Length));
        outcomeScores.CopyTo(_outcomes.AsSpan(startRow, outcomeScores.Length));
        _count += actions.Length;
        EncodeBatchSignBits(startRow, actions.Length, d);
    }

    private void EncodeBatchSignBits(int startRow, int added, int d)
    {
        var wpr = _signWordsPerRow;
        if (added >= ParallelThresholdRows)
        {
            Parallel.For(0, added, idx =>
            {
                var row = startRow + idx;
                SimdCoarseIndex.EncodeHadamardSignBits(_vectors.AsSpan(row * d, d), _signBits.AsSpan(row * wpr, wpr));
            });
            return;
        }
        for (var idx = 0; idx < added; idx++)
        {
            var row = startRow + idx;
            SimdCoarseIndex.EncodeHadamardSignBits(_vectors.AsSpan(row * d, d), _signBits.AsSpan(row * wpr, wpr));
        }
    }

    public void Clear() => _count = 0;

    public SimdSlabHit[] ScoreTopK(ReadOnlySpan<float> queryVector, int topK, VectorTag? queryTag = null)
    {
        ValidateVectorInput(queryVector, queryTag, nameof(queryVector));
        if (topK <= 0 || _count == 0) { return []; }
        var d = Tag.Dimensions;
        var k = Math.Min(topK, _count);
        var rentedQuery = ArrayPool<float>.Shared.Rent(d);
        try
        {
            var normQuery = rentedQuery.AsSpan(0, d);
            queryVector.CopyTo(normQuery);
            VectorKernels.NormalizeInPlace(normQuery);
            if (_count >= CoarseIndexThresholdRows && d >= 128 && k <= 32)
            {
                return SimdCoarseIndex.ScoreTopKCoarseThenExact(rentedQuery, d, k, _count, _signWordsPerRow, _signBits, _vectors, _actions, _outcomes);
            }
            if (_count >= ParallelThresholdRows && k <= 32)
            {
                return SimdCoarseIndex.ScoreTopKParallelExact(rentedQuery, d, k, _count, _vectors, _actions, _outcomes);
            }
            return ScoreSequentialTopK(normQuery, k);
        }
        finally { ArrayPool<float>.Shared.Return(rentedQuery); }
    }

    private SimdSlabHit[] ScoreSequentialTopK(ReadOnlySpan<float> normQuery, int k)
    {
        var scores = ArrayPool<float>.Shared.Rent(_count);
        try
        {
            ComputeAllDots(normQuery, scores);
            return SimdCoarseIndex.SelectTopKFromScores(scores, _count, k, _actions, _outcomes);
        }
        finally { ArrayPool<float>.Shared.Return(scores); }
    }

    public (double WeightedScore, float MaxSimilarity, int MatchedCount) ScoreWeightedOutcome(
        ReadOnlySpan<float> queryVector, float minSimilarity = 0.2f, VectorTag? queryTag = null)
    {
        ValidateVectorInput(queryVector, queryTag, nameof(queryVector));
        if (_count == 0) { return (0.0, 0f, 0); }
        var d = Tag.Dimensions;
        var rentedQuery = ArrayPool<float>.Shared.Rent(d);
        try
        {
            var normQuery = rentedQuery.AsSpan(0, d);
            queryVector.CopyTo(normQuery);
            VectorKernels.NormalizeInPlace(normQuery);
            return AccumulateWeightedOutcome(normQuery, d, minSimilarity);
        }
        finally { ArrayPool<float>.Shared.Return(rentedQuery); }
    }

    private (double WeightedScore, float MaxSimilarity, int MatchedCount) AccumulateWeightedOutcome(
        ReadOnlySpan<float> normQuery, int d, float minSimilarity)
    {
        double weightedSum = 0.0, weightSum = 0.0;
        var maxSim = 0f;
        var matched = 0;
        for (var i = 0; i < _count; i++)
        {
            var sim = VectorKernels.Dot(normQuery, _vectors.AsSpan(i * d, d));
            if (sim > maxSim) { maxSim = sim; }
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

    private void ValidateVectorInput(ReadOnlySpan<float> vector, VectorTag? tag, string paramName)
    {
        if (tag is not null) { Tag.EnsureCompatible(tag); }
        if (vector.Length != Tag.Dimensions)
        {
            throw new ArgumentException($"Vector dimensionality mismatch: expected {Tag.Dimensions}, got {vector.Length}.", paramName);
        }
    }

    private void ComputeAllDots(ReadOnlySpan<float> normalizedQuery, float[] destinationScores)
    {
        var n = _count;
        var d = Tag.Dimensions;
        var slab = _vectors;
        if (n < ParallelThresholdRows)
        {
            for (var i = 0; i < n; i++) { destinationScores[i] = VectorKernels.Dot(normalizedQuery, slab.AsSpan(i * d, d)); }
            return;
        }
        var queryCopy = normalizedQuery.ToArray();
        var chunkSize = Math.Max(256, (n + Environment.ProcessorCount - 1) / Environment.ProcessorCount);
        Parallel.ForEach(Partitioner.Create(0, n, chunkSize), range =>
        {
            for (var i = range.Item1; i < range.Item2; i++) { destinationScores[i] = VectorKernels.Dot(queryCopy, slab.AsSpan(i * d, d)); }
        });
    }

    private void EnsureCapacity(int requiredRows)
    {
        if (requiredRows <= _actions.Length) { return; }
        var nextCap = Math.Max(requiredRows, _actions.Length * 2);
        Array.Resize(ref _vectors, nextCap * Tag.Dimensions);
        Array.Resize(ref _signBits, nextCap * _signWordsPerRow);
        Array.Resize(ref _actions, nextCap);
        Array.Resize(ref _outcomes, nextCap);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Dot(ReadOnlySpan<float> a, ReadOnlySpan<float> b) => VectorKernels.Dot(a, b);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float CosineSimilarity(ReadOnlySpan<float> a, ReadOnlySpan<float> b) => VectorKernels.CosineSimilarity(a, b);

    public static void NormalizeInPlace(Span<float> vector) => VectorKernels.NormalizeInPlace(vector);
}
