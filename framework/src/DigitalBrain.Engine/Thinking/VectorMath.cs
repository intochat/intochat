using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace DigitalBrain.Engine.Thinking;

public static class VectorMath
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Dot(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        var len = Math.Min(a.Length, b.Length);
        if (len == 0) { return 0f; }
        ref var aRef = ref MemoryMarshal.GetReference(a);
        ref var bRef = ref MemoryMarshal.GetReference(b);
        var i = 0;
        var sum = Vector256.IsHardwareAccelerated && len >= Vector256<float>.Count
            ? Dot256(ref aRef, ref bRef, len, ref i)
            : Vector.IsHardwareAccelerated && len >= Vector<float>.Count
                ? DotVector(ref aRef, ref bRef, len, ref i)
                : 0f;
        for (; i < len; i++) { sum += Unsafe.Add(ref aRef, i) * Unsafe.Add(ref bRef, i); }
        return sum;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float Dot256(ref float aRef, ref float bRef, int len, ref int i)
    {
        var acc0 = Vector256<float>.Zero;
        var acc1 = Vector256<float>.Zero;
        var step = Vector256<float>.Count;
        for (; i <= len - (step * 2); i += step * 2)
        {
            acc0 += Vector256.LoadUnsafe(ref aRef, (nuint)i) * Vector256.LoadUnsafe(ref bRef, (nuint)i);
            acc1 += Vector256.LoadUnsafe(ref aRef, (nuint)(i + step)) * Vector256.LoadUnsafe(ref bRef, (nuint)(i + step));
        }
        acc0 += acc1;
        for (; i <= len - step; i += step)
        {
            acc0 += Vector256.LoadUnsafe(ref aRef, (nuint)i) * Vector256.LoadUnsafe(ref bRef, (nuint)i);
        }
        return Vector256.Sum(acc0);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float DotVector(ref float aRef, ref float bRef, int len, ref int i)
    {
        var acc = Vector<float>.Zero;
        var step = Vector<float>.Count;
        for (; i <= len - step; i += step)
        {
            acc += Vector.LoadUnsafe(ref aRef, (nuint)i) * Vector.LoadUnsafe(ref bRef, (nuint)i);
        }
        return Vector.Sum(acc);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float CosineSimilarity(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        var len = Math.Min(a.Length, b.Length);
        if (len == 0) { return 0f; }
        var dot = Dot(a[..len], b[..len]);
        var denom = MathF.Sqrt(Dot(a[..len], a[..len]) * Dot(b[..len], b[..len]));
        return denom <= 1e-12f ? 0f : Math.Clamp(dot / denom, -1f, 1f);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float L2Distance(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        var len = Math.Min(a.Length, b.Length);
        if (len == 0) { return 0f; }
        ref var aRef = ref MemoryMarshal.GetReference(a);
        ref var bRef = ref MemoryMarshal.GetReference(b);
        var i = 0;
        var sumSq = Vector256.IsHardwareAccelerated && len >= Vector256<float>.Count
            ? L2Sq256(ref aRef, ref bRef, len, ref i)
            : Vector.IsHardwareAccelerated && len >= Vector<float>.Count
                ? L2SqVector(ref aRef, ref bRef, len, ref i)
                : 0f;
        for (; i < len; i++)
        {
            var d = Unsafe.Add(ref aRef, i) - Unsafe.Add(ref bRef, i);
            sumSq += d * d;
        }
        return MathF.Sqrt(MathF.Max(0f, sumSq));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float L2Sq256(ref float aRef, ref float bRef, int len, ref int i)
    {
        var acc = Vector256<float>.Zero;
        var step = Vector256<float>.Count;
        for (; i <= len - step; i += step)
        {
            var diff = Vector256.LoadUnsafe(ref aRef, (nuint)i) - Vector256.LoadUnsafe(ref bRef, (nuint)i);
            acc += diff * diff;
        }
        return Vector256.Sum(acc);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float L2SqVector(ref float aRef, ref float bRef, int len, ref int i)
    {
        var acc = Vector<float>.Zero;
        var step = Vector<float>.Count;
        for (; i <= len - step; i += step)
        {
            var diff = Vector.LoadUnsafe(ref aRef, (nuint)i) - Vector.LoadUnsafe(ref bRef, (nuint)i);
            acc += diff * diff;
        }
        return Vector.Sum(acc);
    }

    public static void NormalizeInPlace(Span<float> vector)
    {
        if (vector.IsEmpty) { return; }
        var normSq = Dot(vector, vector);
        if (normSq <= 1e-12f) { return; }
        var inv = 1f / MathF.Sqrt(normSq);
        var i = 0;
        if (Vector256.IsHardwareAccelerated && vector.Length >= Vector256<float>.Count)
        {
            var scale = Vector256.Create(inv);
            ref var vRef = ref MemoryMarshal.GetReference(vector);
            for (; i <= vector.Length - Vector256<float>.Count; i += Vector256<float>.Count)
            {
                (Vector256.LoadUnsafe(ref vRef, (nuint)i) * scale).StoreUnsafe(ref vRef, (nuint)i);
            }
        }
        else if (Vector.IsHardwareAccelerated && vector.Length >= Vector<float>.Count)
        {
            var scale = new Vector<float>(inv);
            ref var vRef = ref MemoryMarshal.GetReference(vector);
            for (; i <= vector.Length - Vector<float>.Count; i += Vector<float>.Count)
            {
                (Vector.LoadUnsafe(ref vRef, (nuint)i) * scale).StoreUnsafe(ref vRef, (nuint)i);
            }
        }
        for (; i < vector.Length; i++) { vector[i] *= inv; }
    }
}
