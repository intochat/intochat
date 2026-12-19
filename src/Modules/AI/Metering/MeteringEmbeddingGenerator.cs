using DigitalBrain.Capabilities.Compute;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI.Metering;

internal sealed partial class MeteringEmbeddingGenerator(
    IEmbeddingGenerator<string, Embedding<float>> innerGenerator,
    ICostMeter meter,
    Funding funding,
    string model,
    ILogger? logger = null) : DelegatingEmbeddingGenerator<string, Embedding<float>>(innerGenerator)
{
    private readonly ILogger _logger = logger ?? NullLogger<MeteringEmbeddingGenerator>.Instance;

    public override async Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
        IEnumerable<string> values,
        EmbeddingGenerationOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var embeddings = await base.GenerateAsync(values, options, cancellationToken).ConfigureAwait(false);
        if (embeddings.Usage?.InputTokenCount is { } input)
        {
            var id = Guid.NewGuid().ToString("N");
            try
            {
                await meter.RecordAsync(CostKind.Model, $"{model}:input", input / 1_000_000m, "mtok", funding, $"{id}:input", cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                WarnEmbeddingCallMeteringFailed(_logger, exception);
            }
        }
        return embeddings;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Embedding call metering failed.")]
    private static partial void WarnEmbeddingCallMeteringFailed(ILogger logger, Exception exception);
}
