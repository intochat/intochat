using IntoChat.Contracts;
using IntoChat.Access;

namespace IntoChat.Modules.Apps.Approvals;

[NeuronAlias("approvals"), DefaultNeuronType("approvals")]
[Internal]
public interface IApprovals
{
    static DigitalBrain.NeuronId Key(string brain) => new(new DigitalBrain.BrainId(brain), "approvals", "approvals/index");

    [IntoChat.Contracts.ReadOnlyCall]
    Task<IReadOnlyList<Approval>> Pending(CancellationToken ct = default);
}
