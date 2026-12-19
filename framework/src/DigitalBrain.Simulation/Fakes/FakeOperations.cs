using System.Collections.Concurrent;
using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Confirmation;
using DigitalBrain.Operations;

namespace DigitalBrain.Testing;

public sealed class FakeOperations : IOperations, IOperationsQuery
{
    private readonly ConcurrentDictionary<OperationId, FakeOperation> _operations = new();
    private readonly StorageWriteRunner? _runner;
    private readonly Func<Signal, Task>? _publish;
    private readonly IConfirmations? _confirmations;
    private int _next;

    public FakeOperations()
    {
    }

    public FakeOperations(StorageWriteRunner runner, Func<Signal, Task> publish, IConfirmations? confirmations = null)
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(publish);
        _runner = runner;
        _publish = publish;
        _confirmations = confirmations;
    }

    public IReadOnlyDictionary<OperationId, FakeOperation> All => _operations;

    public async Task<IOperation> Start(OperationPlan plan, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var write = plan as WritePlan;
        var operation = new FakeOperation(new OperationId($"op-{Interlocked.Increment(ref _next)}"), plan, _publish, write is not null && _runner is not null)
        {
            Started = DateTimeOffset.UtcNow,
            TraceId = TestCause.Stamp().TraceId,
        };
        _operations[operation.Id] = operation;
        if (write is not null && _publish is not null)
        {
            await _publish(new OperationStarted(operation.Id, plan.GetType().Name, "test")).ConfigureAwait(false);
        }
        if (write is not null && _runner is not null)
        {
            await ExecuteWriteAsync(write, operation, ct).ConfigureAwait(false);
        }
        return operation;
    }

    public Task Cancel(OperationId id, CancellationToken ct)
        => _operations.TryGetValue(id, out var operation) ? operation.Cancel() : throw new KeyNotFoundException($"No operation {id}.");

    public Task<OperationView?> Read(OperationId id, CancellationToken ct)
        => Task.FromResult(_operations.TryGetValue(id, out var operation) ? operation.View() : null);

    private async Task ExecuteWriteAsync(WritePlan write, FakeOperation operation, CancellationToken ct)
    {
        if (_confirmations is not null && !write.DryRun)
        {
            var refusal = await ConfirmWriteAsync(write, ct).ConfigureAwait(false);
            if (refusal is not null)
            {
                await operation.Complete(refusal).ConfigureAwait(false);
                return;
            }
        }
        await operation.Complete(await _runner!.Run(write, operation).ConfigureAwait(false)).ConfigureAwait(false);
    }

    private async Task<OperationResult.Failed?> ConfirmWriteAsync(WritePlan write, CancellationToken ct)
    {
        var question = await _runner!.Confirmation(write, ct).ConfigureAwait(false);
        if (!ConfirmationRules.Asks(_confirmations!.Policy, question)) { return null; }
        var answer = await _confirmations.Confirm(question, ct).ConfigureAwait(false);
        if (answer.Approved) { return null; }
        var code = answer.Outcome == ConfirmationOutcome.Expired ? "expired" : "declined";
        var reason = answer.Reason == ConfirmationDenyReason.SelfApproval ? "Only a person can approve this."
            : answer.Outcome == ConfirmationOutcome.Expired ? "The confirmation expired."
            : "The confirmation was denied.";
        return new OperationResult.Failed(code, reason);
    }
}

public sealed class FakeOperation : IOperation, IDisposable
{
    private readonly CancellationTokenSource _cancellation = new();
    private readonly List<double> _progress = [];
    private readonly TaskCompletionSource<OperationResult> _done = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Func<Signal, Task>? _publish;
    private readonly bool _driven;

    internal FakeOperation(OperationId id, OperationPlan plan, Func<Signal, Task>? publish = null, bool driven = false)
    {
        Id = id;
        Plan = plan;
        _publish = publish;
        _driven = driven;
    }

    public OperationId Id { get; }

    public OperationPlan Plan { get; }

    public IReadOnlyList<double> Progress => _progress;

    public OperationResult? Result { get; private set; }

    internal DateTimeOffset Started { get; init; }

    internal string? TraceId { get; init; }

    public Task<OperationResult> Completion => _done.Task;

    public CancellationToken Cancellation => _cancellation.Token;

    internal OperationView View()
        => new(Id, Plan.GetType().Name, "test", Result is OperationResult.Succeeded ? 1d : _progress.Count == 0 ? 0d : _progress[^1], Result, Started, TraceId);

    public async ValueTask Report(double fraction)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(fraction, 0d);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(fraction, 1d);
        if (Result is not null || _cancellation.IsCancellationRequested) { return; }
        _progress.Add(fraction);
        if (_publish is not null) { await _publish(new OperationProgress(Id, fraction)).ConfigureAwait(false); }
    }

    public async ValueTask Complete(OperationResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (Result is not null) { return; }
        Result = result;
        if (_publish is not null) { await _publish(new OperationDone(Id, result)).ConfigureAwait(false); }
        _done.TrySetResult(result);
    }

    internal async Task Cancel()
    {
        await _cancellation.CancelAsync().ConfigureAwait(false);
        if (!_driven) { await Complete(new OperationResult.Cancelled()).ConfigureAwait(false); }
    }

    public void Dispose() => _cancellation.Dispose();
}
