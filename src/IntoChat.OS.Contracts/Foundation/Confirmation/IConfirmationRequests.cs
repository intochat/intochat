using DigitalBrain.Contracts;

namespace DigitalBrain.Confirmation;

[NeuronAlias("runtime.confirmations")]
public interface IConfirmationRequests
{
    static NeuronId Of(BrainId brain) => new(brain, "runtime.confirmations", IConfirmations.ConfirmationsNeuronKey);

    Task<ConfirmationResult?> Request(ConfirmationPlan plan);

    Task<ConfirmationResult?> Outcome(string planId);

    Task Withdraw(string planId);
}
