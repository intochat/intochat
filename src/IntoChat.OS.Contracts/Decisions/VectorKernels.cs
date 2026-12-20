using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace IntoChat.OS.Contracts.Decisions;

internal static class VectorKernels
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
    public static void Dot4(
        ref float qRef, ref float r0, ref float r1, ref float r2, ref float r3, int len,
        out float s0, out float s1, out float s2, out float s3)
    {
        var i = 0;
        if (Vector256.IsHardwareAccelerated && len >= Vector256<float>.Count)
        {
            Dot4Vector256(ref qRef, ref r0, ref r1, ref r2, ref r3, len, ref i, out s0, out s1, out s2, out s3);
        }
        else if (Vector.IsHardwareAccelerated && len >= Vector<float>.Count)
        {
            Dot4Vector(ref qRef, ref r0, ref r1, ref r2, ref r3, len, ref i, out s0, out s1, out s2, out s3);
        }
        else
        {
            s0 = s1 = s2 = s3 = 0f;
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

    private static void Dot4Vector256(
        ref float qRef, ref float r0, ref float r1, ref float r2, ref float r3, int len, ref int i,
        out float s0, out float s1, out float s2, out float s3)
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

    private static void Dot4Vector(
        ref float qRef, ref float r0, ref float r1, ref float r2, ref float r3, int len, ref int i,
        out float s0, out float s1, out float s2, out float s3)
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

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float CosineSimilarity(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        var len = Math.Min(a.Length, b.Length);
        if (len == 0) { return 0f; }
        var dot = Dot(a[..len], b[..len]);
        var denom = MathF.Sqrt(Dot(a[..len], a[..len]) * Dot(b[..len], b[..len]));
        return denom <= 1e-12f ? 0f : Math.Clamp(dot / denom, -1f, 1f);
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
