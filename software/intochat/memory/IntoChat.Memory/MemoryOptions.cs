using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;

namespace IntoChat.Memory;

public sealed class MemoryOptions
{
    [Range(1, 64)]
    public int DefaultSearchLimit { get; set; } = 8;

    [Range(100, 32_000)]
    public int MaxTurnSummaryLength { get; set; } = 1_200;

    public string? StorageDirectory { get; set; }

    public bool RequireVerbatimGrounding { get; set; }

    public string? QdrantEndpoint { get; set; }

    public string? EmbeddingEndpoint { get; set; }

    public string EmbeddingModel { get; set; } = "text-embedding-3-small";
}

[OptionsValidator]
public sealed partial class MemoryOptionsValidator : IValidateOptions<MemoryOptions>;
