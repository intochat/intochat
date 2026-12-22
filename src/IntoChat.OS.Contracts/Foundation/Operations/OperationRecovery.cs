namespace DigitalBrain.Operations;

public interface IOperationReconciliation
{
    Task Reconcile(OperationId id, CancellationToken ct = default);
}

public static class OperationRecovery
{
    public static Task Reconcile(this IOperations operations, OperationId id, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(operations);
        ct.ThrowIfCancellationRequested();
        return operations is IOperationReconciliation reconciler ? reconciler.Reconcile(id, ct) : Task.CompletedTask;
    }
}
