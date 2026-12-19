using System.Runtime.CompilerServices;
using DigitalBrain.Capabilities.Compute;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI.Metering;

internal sealed partial class MeteringChatClient(
    IChatClient innerClient,
    ICostMeter meter,
    Funding funding,
    string model,
    ILogger? logger = null) : DelegatingChatClient(innerClient)
{
    private readonly ILogger _logger = logger ?? NullLogger<MeteringChatClient>.Instance;

    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var response = await base.GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
        await RecordAsync(response.Usage, response.ResponseId, response.ModelId, options?.ModelId, cancellationToken).ConfigureAwait(false);
        return response;
    }

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        UsageDetails? usage = null;
        string? responseId = null;
        string? reportedModel = options?.ModelId;
        try
        {
            await foreach (var update in base.GetStreamingResponseAsync(messages, options, cancellationToken).ConfigureAwait(false))
            {
                if (update.ModelId is { Length: > 0 } updateModel) { reportedModel = updateModel; }
                if (update.ResponseId is { Length: > 0 } updateId) { responseId = updateId; }
                foreach (var content in update.Contents)
                {
                    if (content is UsageContent { Details: { } details }) { (usage ??= new()).Add(details); }
                }
                yield return update;
            }
        }
        finally
        {
            await RecordAsync(usage, responseId, reportedModel, options?.ModelId, CancellationToken.None).ConfigureAwait(false);
        }
    }

    private async Task RecordAsync(UsageDetails? usage, string? responseId, string? responseModel, string? optionModel, CancellationToken cancellationToken)
    {
        if (usage is null) { return; }
        var id = responseId is { Length: > 0 } responseIdText ? responseIdText : Guid.NewGuid().ToString("N");
        var item = responseModel ?? optionModel ?? model;
        (string Class, long? Tokens)[] classes =
        [
            ("input", usage.InputTokenCount),
            ("cached", usage.CachedInputTokenCount),
            ("reasoning", usage.ReasoningTokenCount),
            ("output", usage.OutputTokenCount),
        ];
        try
        {
            await Task.WhenAll(classes
                .Where(static entry => entry.Tokens is not null)
                .Select(entry => RecordAsync($"{item}:{entry.Class}", entry.Tokens!.Value, $"{id}:{entry.Class}", cancellationToken)))
                .ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            WarnModelCallMeteringFailed(_logger, exception);
        }
    }

    private Task RecordAsync(string item, long tokens, string costId, CancellationToken cancellationToken)
        => meter.RecordAsync(CostKind.Model, item, tokens / 1_000_000m, "mtok", funding, costId, cancellationToken).AsTask();

    [LoggerMessage(Level = LogLevel.Warning, Message = "Model call metering failed.")]
    private static partial void WarnModelCallMeteringFailed(ILogger logger, Exception exception);
}
