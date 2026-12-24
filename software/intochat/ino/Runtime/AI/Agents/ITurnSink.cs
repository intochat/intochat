using System.Text;
using IntoChat.Chat;
using IntoChat.Modules.AI.Conversations;
using IntoChat.Modules.AI.Resonance;
using IntoChat.Modules.AI.Resonance.Application;

namespace IntoChat.Modules.AI.Agents;

internal interface ITurnSink
{
    ValueTask EmitAsync(AgentTurnEvent ev, CancellationToken ct);
}

internal sealed class BufferedTurnSink(string? initialModel = null) : ITurnSink
{
    private readonly StringBuilder _text = new();
    private readonly List<string> _tools = [];

    public string? SelectedModel { get; private set; } = initialModel;
    public AgentTurnEvent.TurnFailed? Failure { get; private set; }
    public string Answer => _text.ToString().Trim();
    public string[] ToolsCalled => [.. _tools];

    public ValueTask EmitAsync(AgentTurnEvent ev, CancellationToken ct)
    {
        switch (ev)
        {
            case AgentTurnEvent.ModelSelected s when !string.IsNullOrWhiteSpace(s.Model.Model):
                SelectedModel = s.Model.Model;
                break;
            case AgentTurnEvent.ToolCompleted completed:
                _tools.Add(completed.Name);
                break;
            case AgentTurnEvent.TextChunk chunk:
                _text.Append(chunk.Content);
                break;
            case AgentTurnEvent.TurnFailed failed:
                Failure = failed;
                break;
        }

        return ValueTask.CompletedTask;
    }
}

internal sealed class ConversationTurnSink(
    IServiceProvider? services,
    NeuronId threadNeuronId,
    string threadId,
    string replyId,
    ResonanceContextProvider provider,
    string? initialModelId) : ITurnSink
{
    private readonly List<string> _completedTools = [];
    private readonly StringBuilder _deltaBuffer = new();
    private string? _actualModelId = initialModelId;
    private string? _failureError;
    private GiTurnReceipt? _giReceipt;
    private bool _cancelledByStop;

    public async ValueTask EmitAsync(AgentTurnEvent ev, CancellationToken ct)
    {
        switch (ev)
        {
            case AgentTurnEvent.ModelSelected selected when !string.IsNullOrWhiteSpace(selected.Model.Model):
                _actualModelId = selected.Model.Model;
                break;
            case AgentTurnEvent.TextChunk { Content.Length: > 0 } chunk:
                _deltaBuffer.Append(chunk.Content);
                if (_deltaBuffer.Length >= 48 || chunk.Content.IndexOfAny([' ', '\n', '.', '!', '?']) >= 0)
                {
                    await FlushDeltaAsync(ct).ConfigureAwait(false);
                }
                break;
            default:
                await FlushDeltaAsync(ct).ConfigureAwait(false);
                await HandleNonTextEventAsync(ev, ct).ConfigureAwait(false);
                break;
        }
    }

    public async Task<TurnDispatchResult> CompleteAsync(CancellationToken ct)
    {
        await FlushDeltaAsync(ct).ConfigureAwait(false);
        var receipt = _giReceipt ?? provider.CurrentReceipt;
        var modelId = receipt is { UsedSystemOneFastPath: true } && !string.IsNullOrWhiteSpace(provider.FastPathModelId)
            ? provider.FastPathModelId
            : _actualModelId;
        return new TurnDispatchResult(
            _completedTools.Count == 1 ? _completedTools[0] : null,
            modelId,
            _failureError,
            receipt,
            _cancelledByStop);
    }

    private async Task FlushDeltaAsync(CancellationToken ct)
    {
        if (_deltaBuffer.Length == 0) { return; }
        var batch = _deltaBuffer.ToString();
        _deltaBuffer.Clear();
        await ChatRuntimeDispatcher.DispatchAsThreadHostAsync(services, threadNeuronId, new StreamChatDelta(threadId, replyId, batch), ct).ConfigureAwait(false);
    }

    private async Task HandleNonTextEventAsync(AgentTurnEvent ev, CancellationToken ct)
    {
        switch (ev)
        {
            case AgentTurnEvent.ToolStarted ts:
                await ChatRuntimeDispatcher.DispatchAsThreadHostAsync(services, threadNeuronId, new RecordToolCallInternal(replyId, ts.CallId, ts.Name, ts.Arguments), ct).ConfigureAwait(false);
                break;
            case AgentTurnEvent.ToolCompleted tc:
                _completedTools.Add(tc.Name);
                await ChatRuntimeDispatcher.DispatchAsThreadHostAsync(services, threadNeuronId, new RecordToolResultInternal(replyId, tc.CallId, tc.Name, tc.Result, Ok: true), ct).ConfigureAwait(false);
                break;
            case AgentTurnEvent.ToolFailed tf:
                await ChatRuntimeDispatcher.DispatchAsThreadHostAsync(services, threadNeuronId, new RecordToolResultInternal(replyId, tf.CallId, tf.Name, tf.Message, Ok: false), ct).ConfigureAwait(false);
                break;
            case AgentTurnEvent.Completed completed:
                _giReceipt ??= completed.GiReceipt;
                break;
            case AgentTurnEvent.TurnFailed { Cancelled: true }:
            case AgentTurnEvent.TurnFailed when AgentTurnHelpers.IsCallerStopMessage(((AgentTurnEvent.TurnFailed)ev).Message):
                _cancelledByStop = true;
                break;
            case AgentTurnEvent.TurnFailed failed:
                _failureError = AgentTurnHelpers.SanitizeTurnError(failed.Message);
                break;
        }
    }
}
