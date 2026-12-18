using IntoChat.OS.Host.Storage;

namespace IntoChat.OS.Modules.AI.Memory;

internal static class VectorRankFusion
{
    internal const double DenseWeight = SlabBrainVectorStore.DenseWeight;

    internal const double LexicalWeight = SlabBrainVectorStore.LexicalWeight;

    internal const double MinHybridScore = SlabBrainVectorStore.MinHybridScore;

    internal const int RrfK = SlabBrainVectorStore.RrfK;

    internal static IReadOnlyList<(T Item, double Score)> Fuse<T>(
        IReadOnlyList<(T Item, double Dense, double Lexical)> candidates)
        => SlabBrainVectorStore.FuseByReciprocalRank(candidates);
}
