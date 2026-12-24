namespace IntoChat.Graph;

internal static class ResonanceArena
{
    public static void NormalizeInPlace(Span<float> vector)
    {
        var sumSq = 0d;
        for (var i = 0; i < vector.Length; i++)
        {
            sumSq += (double)vector[i] * vector[i];
        }

        if (sumSq <= 1e-12)
        {
            return;
        }

        var inv = (float)(1d / Math.Sqrt(sumSq));
        for (var i = 0; i < vector.Length; i++)
        {
            vector[i] *= inv;
        }
    }
}
