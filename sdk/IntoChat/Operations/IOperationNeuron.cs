using IntoChat.Contracts;

namespace IntoChat.Operations;

[NeuronAlias("runtime.operation")]
public interface IOperationNeuron
{
    const string NeuronType = "runtime.operation";

    Task<OperationState> Begin(OperationState initial);

    Task Prepared(OperationApproval? approval);

    Task<bool> Progress(double fraction);

    Task<OperationState> Complete(OperationResult result);

    Task<bool> RequestCancel();

    Task Reconcile();

    [Orleans.Concurrency.ReadOnly]
    Task<OperationState?> Get();
}
