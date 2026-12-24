using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace IntoChat.Modules.Devices.Link;

internal sealed class ChatSynapseHandler(DeviceCapabilityReporter capabilities, ILogger logger, TimeProvider clock)
    : RemoteSynapseHandler<DeviceChatJob, DeviceChunk, DeviceChunk>(logger, clock)
{
    private static readonly ActivitySource Telemetry = new("IntoChat.Modules.Devices");

    public override string Capability => RemoteSynapseCapabilities.Chat;
    protected override JsonTypeInfo<DeviceChatJob> RequestJson => DeviceWireJson.Default.DeviceChatJob;
    protected override JsonTypeInfo<DeviceChunk> ResultJson => DeviceWireJson.Default.DeviceChunk;
    protected override JsonTypeInfo<DeviceChunk> ChunkJson => DeviceWireJson.Default.DeviceChunk;
    protected override string JobId(DeviceChatJob request) => request.JobId;
    protected override string? Refusal(DeviceChatJob request) => capabilities.TryGetAdvertisedModel(request.Model, out _) ? null : "not-ready";

    protected override async Task<DeviceChunk> RunAsync(DeviceChatJob request, CancellationToken ct)
    {
        var text = new StringBuilder();
        await foreach (var chunk in RunStreamingAsync(request, ct).ConfigureAwait(false))
        {
            text.Append(chunk.Delta);
            if (chunk.Done) { return chunk with { Delta = text.Length == 0 ? null : text.ToString() }; }
        }

        return new DeviceChunk(text.Length == 0 ? null : text.ToString(), Done: true);
    }

    protected override async IAsyncEnumerable<DeviceChunk> RunStreamingAsync(DeviceChatJob job, [EnumeratorCancellation] CancellationToken ct)
    {
        using var activity = StartJobActivity(job);
        if (!capabilities.TryGetAdvertisedModel(job.Model, out var target))
        {
            yield return Failure(job, "not-ready");
            yield break;
        }

        var messages = BuildMessages(job);
        var chatOptions = new ChatOptions { ModelId = target.Card.Id.Value, Temperature = job.Temperature, MaxOutputTokens = job.MaxOutputTokens, Tools = null, ToolMode = ChatToolMode.None };
        var stats = new ChatStreamStats();
        using var client = target.Runtime.Chat(target.Card.Id);
        await using var updates = client.GetStreamingResponseAsync(messages, chatOptions, ct).GetAsyncEnumerator(ct);
        while (true)
        {
            var update = await TryNextChatUpdateAsync(updates, job, activity, stats, ct).ConfigureAwait(false);
            if (update is null) { break; }
            AccumulateUsage(update, stats);
            if (!string.IsNullOrEmpty(update.Text)) { yield return new DeviceChunk(update.Text); }
        }

        Logger.LogInformation("Completed device job {JobId} on model {Model} (input_tokens={InputTokens}, output_tokens={OutputTokens}).",
            job.JobId, job.Model, stats.InputTokens ?? 0, stats.OutputTokens ?? 0);
        yield return new DeviceChunk(null, Done: true, Error: stats.Failure, InputTokens: stats.InputTokens, OutputTokens: stats.OutputTokens);
    }

    private sealed class ChatStreamStats
    {
        public int? InputTokens;
        public int? OutputTokens;
        public string? Failure;
    }

    private async Task<ChatResponseUpdate?> TryNextChatUpdateAsync(
        IAsyncEnumerator<ChatResponseUpdate> updates,
        DeviceChatJob job,
        Activity? activity,
        ChatStreamStats stats,
        CancellationToken ct)
    {
        try { return await updates.MoveNextAsync().ConfigureAwait(false) ? updates.Current : null; }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception error) when (error is HttpRequestException or IOException or InvalidOperationException or TimeoutException or System.Text.Json.JsonException or System.ClientModel.ClientResultException)
        {
            Logger.LogWarning("Device job {JobId} on model {Model} failed with {ErrorType}.", job.JobId, job.Model, error.GetType().Name);
            activity?.SetStatus(ActivityStatusCode.Error, error.GetType().Name);
            stats.Failure = error.Message;
            return null;
        }
    }

    private static List<ChatMessage> BuildMessages(DeviceChatJob job)
    {
        var messages = new List<ChatMessage>(job.Messages.Length);
        foreach (var msg in job.Messages)
        {
            var role = msg.Role.ToLowerInvariant() switch { "system" => ChatRole.System, "assistant" => ChatRole.Assistant, _ => ChatRole.User };
            messages.Add(new ChatMessage(role, msg.Text));
        }

        return messages;
    }

    private static void AccumulateUsage(ChatResponseUpdate update, ChatStreamStats stats)
    {
        foreach (var usage in update.Contents.OfType<UsageContent>())
        {
            if (usage.Details.InputTokenCount is { } input) { stats.InputTokens = (stats.InputTokens ?? 0) + (int)Math.Min(input, int.MaxValue); }
            if (usage.Details.OutputTokenCount is { } output) { stats.OutputTokens = (stats.OutputTokens ?? 0) + (int)Math.Min(output, int.MaxValue); }
        }
    }

    protected override DeviceChunk Failure(DeviceChatJob request, string error) => new(Delta: null, Done: true, Error: error);
    protected override DeviceChunk Terminal(DeviceChunk result, string? error) => result with { Done = true, Error = error ?? result.Error };
    protected override bool IsDone(DeviceChunk chunk) => chunk.Done;
    protected override DeviceChunk? ResultOf(DeviceChunk chunk) => chunk.Done ? chunk : null;
    protected override string? ErrorOf(DeviceChunk chunk) => chunk.Error;
    protected override DeviceChunk Unterminated(DeviceChatJob request, string? lastError) => new(Delta: null, Done: true, Error: lastError);

    private static Activity? StartJobActivity(DeviceChatJob job)
    {
        Activity? activity;
        if (!string.IsNullOrWhiteSpace(job.TraceParent) && ActivityContext.TryParse(job.TraceParent, traceState: null, isRemote: true, out var parentContext))
        {
            activity = Telemetry.StartActivity("devices.worker.job", ActivityKind.Consumer, parentContext);
            if (activity is null)
            {
                activity = new Activity("devices.worker.job");
                activity.SetParentId(parentContext.TraceId, parentContext.SpanId, parentContext.TraceFlags);
                activity.Start();
            }
        }
        else { activity = Telemetry.StartActivity("devices.worker.job", ActivityKind.Consumer); }

        activity?.SetTag("job.id", job.JobId);
        activity?.SetTag("gen_ai.request.model", job.Model);
        return activity;
    }
}
