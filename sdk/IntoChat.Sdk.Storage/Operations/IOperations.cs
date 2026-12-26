namespace IntoChat.Sdk.Storage.Operations;

public interface IOperations
{
    Task<IOperation> Start(OperationPlan plan, CancellationToken ct);

    Task Cancel(OperationId id, CancellationToken ct);
}

public interface IOperationsQuery
{
    Task<OperationView?> Read(OperationId id, CancellationToken ct);
}

public interface IOperation
{
    OperationId Id { get; }

    CancellationToken Cancellation { get; }

    ValueTask Report(double fraction);

    ValueTask Complete(OperationResult result);
}
