using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;

namespace IntoChat.Software.Perception.Contracts;

public sealed class PerceptionOptions
{
    public string? ModelDirectory { get; set; }

    [Range(32, 768)]
    public int DefaultEmbeddingDimensions { get; set; } = 256;

    public string PreferredSttModel { get; set; } = "moonshine-tiny";

    public string PreferredTtsModel { get; set; } = "kokoro-82m";

    public float VadSpeechThreshold { get; set; } = 0.018f;

    [Range(60, 3000)]
    public int VadEndSilenceMs { get; set; } = 280;

    [Range(1, 32)]
    public int IntraOpNumThreads { get; set; } = 2;

    public Uri? PersonaPlexEndpoint { get; set; }
}

internal sealed class PerceptionOptionsValidator : IValidateOptions<PerceptionOptions>
{
    public ValidateOptionsResult Validate(string? name, PerceptionOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.DefaultEmbeddingDimensions is < 32 or > 768)
        {
            return ValidateOptionsResult.Fail("DefaultEmbeddingDimensions must be between 32 and 768.");
        }

        if (options.IntraOpNumThreads is < 1 or > 32)
        {
            return ValidateOptionsResult.Fail("IntraOpNumThreads must be between 1 and 32.");
        }

        if (options.VadEndSilenceMs is < 60 or > 3000)
        {
            return ValidateOptionsResult.Fail("VadEndSilenceMs must be between 60 and 3000.");
        }

        return ValidateOptionsResult.Success;
    }
}
