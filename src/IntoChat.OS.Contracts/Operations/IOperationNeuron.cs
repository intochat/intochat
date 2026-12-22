using IntoChat.OS.Contracts;

namespace IntoChat.OS.Operations;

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

    [ReadOnlyCall]
    Task<OperationState?> Get();
}
