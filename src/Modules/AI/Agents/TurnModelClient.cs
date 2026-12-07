using System.Diagnostics;
using System.Runtime.CompilerServices;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Devices;
using Microsoft.Extensions.AI;

namespace IntoChat.OS.Modules.AI.Agents;

internal sealed class TurnModelClient(
    IChatClient inner,
    ModelCatalog catalog,
    TurnPlan plan,
    ModelSelection? selection,
    InferenceOptions? settings,
    ResolvedModel resolved,
    List<AIFunction> allTools,
    List<AITool> activeTools,
    List<AITool> additionalTools,
    HashSet<string> seenCallIds,
    TurnEventPump pump,
    Activity? turn,
    IReadOnlyList<string>? openApps = null) : IChatClient
{
    private IChatClient _inner = inner;
    private ResolvedModel _resolved = resolved;
    private int _step;
    private bool _firstTokenRecorded;
    private long _modelStart = Stopwatch.GetTimestamp();

    public int ModelCalls => _step;

    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var step = _step++;
        if (step == 0) { _modelStart = Stopwatch.GetTimestamp(); }

        string? deviceFallbackReason = null;
        ChatResponse response = null!;
        try
        {
            response = await _inner.GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
        }
        catch (DeviceUnavailableException unavailable) when (_resolved.Provider == AiProvider.Device && step == 0)
        {
            deviceFallbackReason = unavailable.Message;
        }

        if (deviceFallbackReason is not null)
        {
            options = await SwitchToCloudFallbackAsync(options, deviceFallbackReason, cancellationToken).ConfigureAwait(false);
            response = await _inner.GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (response.Messages.Count == 0)
        {
            throw new InvalidOperationException("The provider returned no messages.");
        }

        if (!string.IsNullOrEmpty(response.Text))
        {
            if (!_firstTokenRecorded)
            {
                _firstTokenRecorded = true;
                AgentTelemetry.FirstToken(turn ?? Activity.Current, Stopwatch.GetElapsedTime(_modelStart));
            }
            await pump.EmitAsync(new AgentTurnEvent.TextChunk(response.Text), cancellationToken).ConfigureAwait(false);
        }

        ValidateAndPrepareCalls(response.Messages.SelectMany(static m => m.Contents).OfType<FunctionCallContent>());
        return response;
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var step = _step++;
        if (step == 0) { _modelStart = Stopwatch.GetTimestamp(); }

        var updates = new List<ChatResponseUpdate>();
        var receivedFirstDelta = false;
        string? deviceFallbackReason = null;

        await using (var enumerator = _inner.GetStreamingResponseAsync(messages, options, cancellationToken).GetAsyncEnumerator(cancellationToken))
        {
            while (true)
            {
                ChatResponseUpdate update;
                try
                {
                    if (!await enumerator.MoveNextAsync().ConfigureAwait(false)) { break; }
                    update = enumerator.Current;
                }
                catch (DeviceUnavailableException unavailable) when (_resolved.Provider == AiProvider.Device && step == 0 && !receivedFirstDelta)
                {
                    deviceFallbackReason = unavailable.Message;
                    break;
                }

                updates.Add(update);
                if (!string.IsNullOrEmpty(update.Text))
                {
                    receivedFirstDelta = true;
                    if (!_firstTokenRecorded)
                    {
                        _firstTokenRecorded = true;
                        AgentTelemetry.FirstToken(turn ?? Activity.Current, Stopwatch.GetElapsedTime(_modelStart));
                    }
                    await pump.EmitAsync(new AgentTurnEvent.TextChunk(update.Text), cancellationToken).ConfigureAwait(false);
                }
                else if (update.Contents.Any(static c => c is not UsageContent))
                {
                    receivedFirstDelta = true;
                }
            }
        }

        if (deviceFallbackReason is not null)
        {
            options = await SwitchToCloudFallbackAsync(options, deviceFallbackReason, cancellationToken).ConfigureAwait(false);
            updates.Clear();
            await foreach (var update in _inner.GetStreamingResponseAsync(messages, options, cancellationToken).ConfigureAwait(false))
            {
                updates.Add(update);
                if (!string.IsNullOrEmpty(update.Text))
                {
                    if (!_firstTokenRecorded)
                    {
                        _firstTokenRecorded = true;
                        AgentTelemetry.FirstToken(turn ?? Activity.Current, Stopwatch.GetElapsedTime(_modelStart));
                    }
                    await pump.EmitAsync(new AgentTurnEvent.TextChunk(update.Text), cancellationToken).ConfigureAwait(false);
                }
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        var snapshot = updates.ToChatResponse();
        if (snapshot.Messages.Count == 0)
        {
            throw new InvalidOperationException("The provider returned no messages.");
        }

        ValidateAndPrepareCalls(snapshot.Messages.SelectMany(static m => m.Contents).OfType<FunctionCallContent>());
        foreach (var update in updates)
        {
            yield return update;
        }
    }

    public object? GetService(Type serviceType, object? serviceKey = null)
        => _inner.GetService(serviceType, serviceKey);

    public void Dispose() => _inner.Dispose();

    private async Task<ChatOptions> SwitchToCloudFallbackAsync(
        ChatOptions? currentOptions,
        string reason,
        CancellationToken ct)
    {
        _inner.Dispose();
        _resolved = await catalog.ResolveCloudFallbackAsync(
            plan.ScopeId, ModelRole.Chat, selection, allTools.Count > 0, _resolved.Model, reason, ct).ConfigureAwait(false);
        var (rebuilt, descriptor, _) = AgentTurnLoop.BuildTurnOptions(catalog, plan, selection, settings, _resolved, activeTools, openApps);
        if (currentOptions is not null)
        {
            currentOptions.ModelId = rebuilt.ModelId;
            currentOptions.Temperature = rebuilt.Temperature;
            currentOptions.TopP = rebuilt.TopP;
            currentOptions.MaxOutputTokens = rebuilt.MaxOutputTokens;
            currentOptions.Reasoning = rebuilt.Reasoning;
            currentOptions.ResponseFormat = rebuilt.ResponseFormat;
            currentOptions.AdditionalProperties = rebuilt.AdditionalProperties;
            currentOptions.Instructions = rebuilt.Instructions;
            currentOptions.Tools = rebuilt.Tools;
            currentOptions.ToolMode = rebuilt.ToolMode;
            rebuilt = currentOptions;
        }

        await pump.EmitAndAwaitConsumedAsync(new AgentTurnEvent.ModelSelected(_resolved, descriptor), ct).ConfigureAwait(false);
        _inner = await catalog.CreateClient(plan.ScopeId, _resolved, ct).ConfigureAwait(false);
        return rebuilt;
    }

    private void ValidateAndPrepareCalls(IEnumerable<FunctionCallContent> functionCalls)
    {
        foreach (var call in functionCalls)
        {
            if (string.IsNullOrWhiteSpace(call.CallId) || !seenCallIds.Add(call.CallId))
            {
                throw new InvalidOperationException("The model reused or omitted a tool call identity.");
            }

            if (!additionalTools.OfType<AIFunction>().Any(t => string.Equals(t.Name, call.Name, StringComparison.Ordinal)))
            {
                additionalTools.Add(new UnavailableToolFunction(call.Name));
            }
        }
    }
}
