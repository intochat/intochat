using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;

namespace IntoChat.Assistant;

public sealed class AssistantOptions
{
    public Uri? CloudComputeEndpoint { get; set; }
    public Uri? OllamaEndpoint { get; set; }

    [Range(1, 1024)]
    public int MaxConcurrentRequests { get; set; } = 32;

    [Range(1, 3600)]
    public int MaxExecutionSeconds { get; set; } = 120;

    [Range(1, 1_000_000)]
    public int MaxOutputTokens { get; set; } = 8192;

    public bool EnableSensitiveTelemetry { get; set; }
    public bool EnableSystemOneFastPath { get; set; } = true;

    [Range(0.0, 1.0)]
    public double SystemOneConfidenceThreshold { get; set; } = 0.85;

    [Range(1, 64)]
    public int MaxWokenZettels { get; set; } = 8;
}

[OptionsValidator]
public sealed partial class AssistantOptionsValidator : IValidateOptions<AssistantOptions>;
