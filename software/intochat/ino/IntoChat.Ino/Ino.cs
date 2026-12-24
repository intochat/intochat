using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Orleans;
using Orleans.Concurrency;
using Orleans.Runtime;

namespace IntoChat.Ino;

[GenerateSerializer, Immutable]
public sealed record InoTurnChunk(
    [property: Id(0)] string TurnId,
    [property: Id(1)] string TextDelta) : Signal;

[GenerateSerializer, Immutable]
public sealed record InoTurnCompleted(
    [property: Id(0)] string TurnId,
    [property: Id(1)] string FullText) : Signal;

[GenerateSerializer, Immutable]
public sealed record InoApprovalRequested(
    [property: Id(0)] string TurnId,
    [property: Id(1)] string ApprovalId,
    [property: Id(2)] string ToolName,
    [property: Id(3)] string Summary) : Signal;

[GenerateSerializer]
public sealed class InoState
{
    [Id(0)]
    public string? ModelId { get; set; }

    [Id(1)]
    public string? PersonaInstructions { get; set; }

    [Id(2)]
    public int TurnCount { get; set; }
}

public interface IIno : INeuron
{
    [ResponseTimeout("00:15:00")]
    IAsyncEnumerable<Signal> RunTurn(string prompt, CancellationToken ct = default);

    [AlwaysInterleave]
    Task ResolveApproval(string approvalId, bool approved, CancellationToken ct = default);

    [AlwaysInterleave]
    Task CancelTurn(CancellationToken ct = default);
}

[GrainType("ino")]
public sealed class Ino(
    [PersistentState("state", BrainStorage.Store)] IPersistentState<InoState> state,
    [PersistentState("synapses", BrainStorage.Store)] IPersistentState<SynapseTable> synapses,
    IChatClient? chatClient = null) : Neuron<InoState>(state, synapses), IIno
{
    private readonly ConcurrentDictionary<string, TaskCompletionSource<bool>> _pendingApprovals = new(StringComparer.Ordinal);
    private CancellationTokenSource? _activeTurnCts;

    public async IAsyncEnumerable<Signal> RunTurn(
        string prompt,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        _activeTurnCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var turnCt = _activeTurnCts.Token;
        var turnId = Guid.NewGuid().ToString("N");

        var client = chatClient ?? Services.GetService<IChatClient>()
            ?? throw new InvalidOperationException("No IChatClient is configured for Ino.");

        AIAgent harness = client.AsHarnessAgent(new HarnessAgentOptions
        {
            Name = $"ino-{Id.Key}",
            HarnessInstructions = "Operate inside IntoChat DigitalBrain using verified tools, workspace custody, and confined sandboxes.",
            ChatOptions = new ChatOptions
            {
                Instructions = State.PersonaInstructions ?? "You are Ino, IntoChat's cognitive assistant.",
            },
            MaxContextWindowTokens = 128_000,
            MaxOutputTokens = 16_384,
        });

        var full = new StringBuilder();
        await foreach (var update in harness.RunStreamingAsync(prompt, cancellationToken: turnCt))
        {
            if (!string.IsNullOrEmpty(update.Text))
            {
                full.Append(update.Text);
                var chunk = new InoTurnChunk(turnId, update.Text);
                await Emit(chunk, turnCt);
                yield return chunk;
            }
        }

        var done = new InoTurnCompleted(turnId, full.ToString());
        await Save(new InoState
        {
            ModelId = State.ModelId,
            PersonaInstructions = State.PersonaInstructions,
            TurnCount = State.TurnCount + 1,
        }, done);
        yield return done;
    }

    public Task ResolveApproval(string approvalId, bool approved, CancellationToken ct = default)
    {
        if (_pendingApprovals.TryRemove(approvalId, out var tcs))
        {
            tcs.TrySetResult(approved);
        }

        return Task.CompletedTask;
    }

    public Task CancelTurn(CancellationToken ct = default)
    {
        _activeTurnCts?.Cancel();
        return Task.CompletedTask;
    }
}
