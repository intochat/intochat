using DigitalBrain.Contracts;
using DigitalBrain.Neurons;

namespace DigitalBrain.Operations;

[NeuronAlias("runtime.operation")]
public interface IOperationNeuron
{
    Task<OperationState> Begin(OperationState initial);

    Task Prepared(OperationApproval? approval);

    Task<bool> Progress(double fraction);

    Task<OperationState> Complete(OperationResult result);

    Task<bool> RequestCancel();

    Task Reconcile();

    [ReadOnlyCall]
    Task<OperationState?> Get();
}
