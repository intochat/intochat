using IntoChat.Software.Calls.Contracts;
using IntoChat.Sdk.Memory;
using Microsoft.Extensions.Logging;

namespace IntoChat.Software.Calls.Application;

internal sealed partial class CallMemoryIndexer(INeuronProxies brains, ILogger<CallMemoryIndexer> logger)
{
    public async Task IndexAsync(
        BrainId brain,
        string ownerAccount,
        CallRecordDto record,
        CancellationToken ct)
    {
        _ = ownerAccount;
        if (record.Transcript.Length == 0) { return; }

        try
        {
            var memory = brains.Get<IBrainMemory>(
                new NeuronId(brain, IBrainMemory.NeuronType, IBrainMemory.DefaultKey));
            var title = string.IsNullOrWhiteSpace(record.Summary) ? $"Call · {record.ConversationId}" : record.Summary!;
            var body = string.Join("\n", record.Transcript.Select(static l => $"{l.Speaker}: {l.Text}"));
            await memory.RememberFactOrRule(title, body, kind: "episode", scope: "owner", importance: 6, ct: ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogIndexFailed(logger, ex, brain.Value, record.CallId);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Call episode memory indexing failed for brain {BrainId}, call {CallId}.")]
    private static partial void LogIndexFailed(ILogger logger, Exception error, string brainId, string callId);
}
