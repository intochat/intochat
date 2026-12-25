using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;

namespace IntoChat.Knowledge;

public sealed class KnowledgeOptions
{
    [Range(1, 16)]
    public int MaxWaveHops { get; set; } = 3;

    [Range(64, 1_000_000)]
    public int MaxKnotsPerBrain { get; set; } = 65_536;

    [Range(1, 3_600)]
    public int IdleSleepDelaySeconds { get; set; } = 15;

    public bool AutoMountManifestKnowledge { get; set; } = true;

    public string? CsrStoreDirectory { get; set; }

    public string? DecisionGateStoreDirectory { get; set; }
}

[OptionsValidator]
public sealed partial class KnowledgeOptionsValidator : IValidateOptions<KnowledgeOptions>;
