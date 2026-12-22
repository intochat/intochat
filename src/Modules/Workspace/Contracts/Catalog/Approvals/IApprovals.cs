using IntoChat.OS.Contracts;
using IntoChat.OS.Access;

namespace IntoChat.OS.Modules.Apps.Approvals;

[NeuronAlias("approvals"), DefaultNeuronType("approvals")]
[Internal]
public interface IApprovals
{
    static DigitalBrain.NeuronId Key(string brain) => new(new DigitalBrain.BrainId(brain), "approvals", "approvals/index");

    [IntoChat.OS.Contracts.ReadOnlyCall]
    Task<IReadOnlyList<Approval>> Pending(CancellationToken ct = default);
}
