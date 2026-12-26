using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;

namespace IntoChat.Software.Memory.Contracts;

public sealed class MemoryOptions
{
    [Range(1, 64)]
    public int DefaultSearchLimit { get; set; } = 8;

    [Range(100, 32_000)]
    public int MaxTurnSummaryLength { get; set; } = 1_200;

    public string? StorageDirectory { get; set; }

    public bool RequireVerbatimGrounding { get; set; } = true;
}

[OptionsValidator]
internal sealed partial class MemoryOptionsValidator : IValidateOptions<MemoryOptions>;
