using System.Threading.Channels;
using Microsoft.Extensions.AI;

namespace IntoChat.OS.Modules.AI.Agents;

internal sealed class TurnEventPump
{
    private readonly Channel<(AgentTurnEvent Event, TaskCompletionSource? Ack)> _channel =
        Channel.CreateUnbounded<(AgentTurnEvent, TaskCompletionSource?)>(new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = false,
        });

    public ChannelReader<(AgentTurnEvent Event, TaskCompletionSource? Ack)> Reader => _channel.Reader;

    public void TryEmit(AgentTurnEvent ev) => _channel.Writer.TryWrite((ev, null));

    public Task EmitAsync(AgentTurnEvent ev, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        _channel.Writer.TryWrite((ev, null));
        return Task.CompletedTask;
    }

    public async Task EmitAndAwaitConsumedAsync(AgentTurnEvent ev, CancellationToken ct)
    {
        var ack = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await _channel.Writer.WriteAsync((ev, ack), ct);
        await ack.Task.WaitAsync(ct);
    }

    public void Complete() => _channel.Writer.TryComplete();
}

internal sealed class UnavailableToolFunction(string name) : AIFunction
{
    public override string Name => name;
    public override string Description => "Placeholder for an unavailable tool call.";

    protected override ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken)
        => ValueTask.FromResult<object?>(null);
}
