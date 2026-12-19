using IntoChat.OS.Modules.AI.Memory;

namespace IntoChat.OS.Tests.Unit.Memory;

public sealed class MemoryBatchChunkBudgetFacts
{
    private static readonly MemoryBatchChunkPolicy Policy = MemoryBatchChunkPolicy.Default;

    [Fact]
    public void Default_limits_match_writer_budget_contract()
    {
        Assert.Equal(64, MemoryBatchChunkPolicy.DefaultMaxItemsPerChunk);
        Assert.Equal(750_000, MemoryBatchChunkPolicy.DefaultMaxChunkBytes);
        Assert.Equal(MemoryBatchChunkPolicy.DefaultMaxItemsPerChunk, Policy.MaxItemsPerChunk);
        Assert.Equal(MemoryBatchChunkPolicy.DefaultMaxChunkBytes, Policy.MaxChunkBytes);
        Assert.Equal(MemoryBatchChunkPolicy.DefaultMaxChunkChars, Policy.MaxChunkChars);
    }

    [Fact]
    public void ChunkText_empty_input_yields_no_chunks_and_no_dropped_characters()
    {
        var chunks = Policy.ChunkText(string.Empty);

        Assert.Empty(chunks);
        Assert.Equal(string.Empty, string.Concat(chunks));
    }

    [Fact]
    public void ChunkText_whitespace_input_is_preserved()
    {
        var policy = new MemoryBatchChunkPolicy(maxItemsPerChunk: 4, maxChunkBytes: 1000, maxChunkChars: 3);
        const string text = " \t ";

        var chunks = policy.ChunkText(text);

        Assert.Equal(text, string.Concat(chunks));
        Assert.All(chunks, static chunk => Assert.InRange(chunk.Length, 1, 3));
    }

    [Fact]
    public void ChunkText_exactly_at_max_chunk_chars_yields_a_single_chunk()
    {
        var policy = new MemoryBatchChunkPolicy(maxItemsPerChunk: 8, maxChunkBytes: 4096, maxChunkChars: 8);
        var text = new string('x', policy.MaxChunkChars);

        var chunks = policy.ChunkText(text);

        Assert.Single(chunks);
        Assert.Equal(policy.MaxChunkChars, chunks[0].Length);
    }

    [Fact]
    public void ChunkText_one_over_max_chunk_chars_yields_two_chunks()
    {
        var policy = new MemoryBatchChunkPolicy(maxItemsPerChunk: 8, maxChunkBytes: 4096, maxChunkChars: 8);
        var text = new string('x', policy.MaxChunkChars + 1);

        var chunks = policy.ChunkText(text);

        Assert.Equal(2, chunks.Length);
        Assert.Equal(policy.MaxChunkChars, chunks[0].Length);
        Assert.Equal(1, chunks[1].Length);
    }

    [Fact]
    public void ChunkText_multi_chunk_is_order_preserving_and_loses_no_characters()
    {
        var policy = new MemoryBatchChunkPolicy(maxItemsPerChunk: 4, maxChunkBytes: 4096, maxChunkChars: 4);
        const string text = "abcdefghijklmnopqrstuvwxyz";

        var chunks = policy.ChunkText(text);

        Assert.Equal(7, chunks.Length);
        Assert.Equal(text, string.Concat(chunks));
        Assert.All(chunks, static chunk => Assert.InRange(chunk.Length, 1, 4));
    }

    [Fact]
    public void ChunkText_is_deterministic_across_repeated_calls()
    {
        var policy = new MemoryBatchChunkPolicy(maxItemsPerChunk: 4, maxChunkBytes: 4096, maxChunkChars: 5);
        const string text = "The quick brown fox jumps over the lazy dog";

        var first = policy.ChunkText(text);
        var second = policy.ChunkText(text);

        Assert.Equal(first, second);
    }

    [Fact]
    public void ShouldFlush_never_fires_for_an_empty_chunk_even_when_oversize()
    {
        Assert.False(Policy.ShouldFlush(0, 0, Policy.MaxChunkBytes * 2));
    }

    [Fact]
    public void ShouldFlush_fires_exactly_at_the_item_cap()
    {
        Assert.False(Policy.ShouldFlush(Policy.MaxItemsPerChunk - 1, 0, 1));
        Assert.True(Policy.ShouldFlush(Policy.MaxItemsPerChunk, 0, 1));
    }

    [Fact]
    public void ShouldFlush_fires_only_when_the_byte_budget_is_exceeded()
    {
        Assert.False(Policy.ShouldFlush(1, Policy.MaxChunkBytes - 1, 1));
        Assert.True(Policy.ShouldFlush(1, Policy.MaxChunkBytes, 1));
    }

    [Fact]
    public void FitsSingleArgumentBudget_is_inclusive_at_the_byte_limit()
    {
        Assert.True(Policy.FitsSingleArgumentBudget(Policy.MaxChunkBytes - 1, 1));
        Assert.True(Policy.FitsSingleArgumentBudget(Policy.MaxChunkBytes, 0));
        Assert.False(Policy.FitsSingleArgumentBudget(Policy.MaxChunkBytes, 1));
    }

    [Fact]
    public void PartitionByBudget_empty_input_yields_no_chunks()
    {
        Assert.Empty(Policy.PartitionByBudget([]));
    }

    [Fact]
    public void PartitionByBudget_exact_byte_boundary_stays_a_single_chunk()
    {
        var per = Policy.MaxChunkBytes / 3;
        int[][] chunks = Policy.PartitionByBudget([per, per, per]);

        Assert.Single(chunks);
        Assert.Equal([0, 1, 2], chunks[0]);
    }

    [Fact]
    public void PartitionByBudget_exhaustion_starts_a_second_chunk()
    {
        int[][] chunks = Policy.PartitionByBudget([Policy.MaxChunkBytes, 1]);

        Assert.Equal(2, chunks.Length);
        Assert.Equal([0], chunks[0]);
        Assert.Equal([1], chunks[1]);
    }

    [Fact]
    public void PartitionByBudget_oversize_single_item_is_its_own_chunk()
    {
        int[][] chunks = Policy.PartitionByBudget([Policy.MaxChunkBytes * 2]);

        Assert.Single(chunks);
        Assert.Equal([0], chunks[0]);
    }

    [Fact]
    public void PartitionByBudget_respects_the_item_count_cap()
    {
        var policy = new MemoryBatchChunkPolicy(maxItemsPerChunk: 4, maxChunkBytes: int.MaxValue, maxChunkChars: 8);

        int[][] chunks = policy.PartitionByBudget([1, 1, 1, 1, 1]);

        Assert.Equal(2, chunks.Length);
        Assert.Equal([0, 1, 2, 3], chunks[0]);
        Assert.Equal([4], chunks[1]);
    }

    [Fact]
    public void PartitionByBudget_is_deterministic_across_repeated_calls()
    {
        int[] sizes = [10, 200_000, 600_000, 5, 5];

        var first = Policy.PartitionByBudget(sizes);
        var second = Policy.PartitionByBudget(sizes);

        Assert.Equal(first.Length, second.Length);
        for (var i = 0; i < first.Length; i++)
        {
            Assert.Equal(first[i], second[i]);
        }
    }
}
