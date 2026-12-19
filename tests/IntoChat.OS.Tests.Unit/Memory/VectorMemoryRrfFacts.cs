using IntoChat.OS.Modules.AI.Memory;

namespace IntoChat.OS.Tests.Unit.Memory;

public sealed class VectorMemoryRrfFacts
{
    [Fact]
    public void Fuse_WithEmptyCandidateSet_ReturnsEmpty()
    {
        var result = ReciprocalRankFusion.Fuse(Array.Empty<(string Id, double Dense, double Lexical)>());

        Assert.Empty(result);
    }

    [Fact]
    public void Fuse_WithDenseOnlyCandidates_RanksByDenseSignal()
    {
        var candidates = new (string Id, double Dense, double Lexical)[]
        {
            ("b", 0.40, 0.0),
            ("a", 0.95, 0.0),
        };

        var result = ReciprocalRankFusion.Fuse(candidates);

        Assert.Equal(2, result.Count);
        var a = result.Single(x => x.Item == "a");
        var b = result.Single(x => x.Item == "b");
        Assert.True(a.Score > b.Score, "Higher dense signal must score higher.");
    }

    [Fact]
    public void Fuse_WithLexicalOnlyCandidates_RanksByLexicalSignal()
    {
        var candidates = new (string Id, double Dense, double Lexical)[]
        {
            ("weak", 0.0, 0.30),
            ("strong", 0.0, 0.90),
        };

        var result = ReciprocalRankFusion.Fuse(candidates);

        Assert.Equal(2, result.Count);
        var strong = result.Single(x => x.Item == "strong");
        var weak = result.Single(x => x.Item == "weak");
        Assert.True(strong.Score > weak.Score, "Higher lexical signal must score higher.");
    }

    [Fact]
    public void Fuse_WithOverlappingCandidates_CombinesDenseAndLexicalSignals()
    {
        var candidates = new (string Id, double Dense, double Lexical)[]
        {
            ("shared", 0.90, 0.80),
            ("dense-only", 0.60, 0.0),
            ("lexical-only", 0.0, 0.70),
        };

        var result = ReciprocalRankFusion.Fuse(candidates);

        Assert.Equal(3, result.Count);
        var shared = result.Single(x => x.Item == "shared");
        var denseOnly = result.Single(x => x.Item == "dense-only");
        var lexicalOnly = result.Single(x => x.Item == "lexical-only");
        Assert.True(shared.Score > denseOnly.Score);
        Assert.True(shared.Score > lexicalOnly.Score);
    }

    [Fact]
    public void Fuse_HonorsAuthoritativeHybridWeights()
    {
        Assert.Equal(0.65, ReciprocalRankFusion.DenseWeight, precision: 12);
        Assert.Equal(0.35, ReciprocalRankFusion.LexicalWeight, precision: 12);
        Assert.Equal(1.0, ReciprocalRankFusion.DenseWeight + ReciprocalRankFusion.LexicalWeight, precision: 12);

        var candidates = new (string Id, double Dense, double Lexical)[]
        {
            ("dense-strong", 1.0, 0.0),
            ("lexical-strong", 0.0, 1.0),
        };

        var result = ReciprocalRankFusion.Fuse(candidates);

        var denseStrong = result.Single(x => x.Item == "dense-strong");
        var lexicalStrong = result.Single(x => x.Item == "lexical-strong");
        Assert.True(denseStrong.Score > lexicalStrong.Score, "DenseWeight=0.65 must dominate LexicalWeight=0.35.");
    }

    [Fact]
    public void Fuse_WithNaNOrZeroSignals_DropsUnscoredCandidates()
    {
        var candidates = new (string Id, double Dense, double Lexical)[]
        {
            ("nan-dense", double.NaN, 0.0),
            ("zero", 0.0, 0.0),
            ("valid", 0.5, 0.5),
        };

        var result = ReciprocalRankFusion.Fuse(candidates);

        Assert.Single(result);
        Assert.Equal("valid", result[0].Item);
    }

    [Fact]
    public void Fuse_WithTiedSignals_IsStableUnderCandidateReordering()
    {
        var forward = new (string Id, double Dense, double Lexical)[]
        {
            ("alpha", 0.50, 0.40),
            ("beta", 0.50, 0.40),
        };
        var reversed = new (string Id, double Dense, double Lexical)[]
        {
            ("beta", 0.50, 0.40),
            ("alpha", 0.50, 0.40),
        };

        var forwardResult = ReciprocalRankFusion.Fuse(forward);
        var reversedResult = ReciprocalRankFusion.Fuse(reversed);

        var forwardAlpha = forwardResult.Single(x => x.Item == "alpha").Score;
        var forwardBeta = forwardResult.Single(x => x.Item == "beta").Score;
        var reversedAlpha = reversedResult.Single(x => x.Item == "alpha").Score;
        var reversedBeta = reversedResult.Single(x => x.Item == "beta").Score;

        Assert.Equal(forwardAlpha, forwardBeta, precision: 12);
        Assert.Equal(forwardAlpha, reversedAlpha, precision: 12);
        Assert.Equal(forwardBeta, reversedBeta, precision: 12);
    }

    [Fact]
    public void Fuse_WithIdenticalInputs_ProducesDeterministicOutput()
    {
        var candidates = new (string Id, double Dense, double Lexical)[]
        {
            ("a", 0.90, 0.20),
            ("b", 0.70, 0.60),
            ("c", 0.30, 0.90),
        };

        var first = ReciprocalRankFusion.Fuse(candidates);
        var second = ReciprocalRankFusion.Fuse(candidates);

        Assert.Equal(first.Count, second.Count);
        for (var i = 0; i < first.Count; i++)
        {
            Assert.Equal(first[i].Item, second[i].Item);
            Assert.Equal(first[i].Score, second[i].Score, precision: 12);
        }
    }

    [Fact]
    public void LocalIndex_FuseByReciprocalRank_DelegatesToPurePolicy()
    {
        var candidates = new (string Id, double Dense, double Lexical)[]
        {
            ("a", 0.90, 0.10),
            ("b", 0.50, 0.70),
        };

        var viaPolicy = ReciprocalRankFusion.Fuse(candidates);
        var viaIndex = LocalHybridVectorMemoryIndex.FuseByReciprocalRank(candidates);

        Assert.Equal(viaPolicy.Count, viaIndex.Count);
        for (var i = 0; i < viaPolicy.Count; i++)
        {
            Assert.Equal(viaPolicy[i].Item, viaIndex[i].Item);
            Assert.Equal(viaPolicy[i].Score, viaIndex[i].Score, precision: 12);
        }
    }
}
